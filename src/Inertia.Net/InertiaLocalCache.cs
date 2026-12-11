using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Inertia.Net;

/// <summary>
/// A per-instance copy of fresh entries read from a shared <see cref="IInertiaCacheStore"/>, kept in front of it.
/// Only reads fill it, and only while the entry is fresh, so a stale entry always goes to the store (its refresh, by any instance, is
/// seen). Removals and replacements made through <see cref="IInertiaCache"/> drop it here at once and, through the live backplane, on
/// every other instance; a backplane gap clears it. Without a backplane an entry lives at most <see cref="MaxAge"/>.
/// </summary>
internal sealed class InertiaLocalCache : IHostedService, IAsyncDisposable
{
    internal const string Event = "inertia:cache";
    private static readonly LiveChannel Channel = LiveChannel.Private("inertia.cache");

    private readonly ConcurrentDictionary<InertiaCacheKey, Entry> _entries = new();
    private readonly IInertiaLiveBackplane? _backplane;
    private readonly TimeProvider _time;
    private long _generation; // bumped by every invalidation: a read that started before one is not kept
    private long _bytes;
    private IAsyncDisposable? _subscription;

    public InertiaLocalCache(IServiceProvider services, TimeProvider time, long maxBytes, TimeSpan maxAge)
    {
        _backplane = services.GetService<IInertiaLiveBackplane>();
        _time = time;
        MaxBytes = maxBytes;
        MaxAge = maxAge;
    }

    public long MaxBytes { get; }

    public TimeSpan MaxAge { get; }

    public int Count => _entries.Count;

    public long Bytes => Volatile.Read(ref _bytes);

    private sealed record Entry(byte[] Value, long FreshUntil, long Until, string[] Tags);

    /// <summary>Read before a store read; pass to <see cref="Offer"/>.</summary>
    public long Generation => Volatile.Read(ref _generation);

    public byte[]? TryGet(InertiaCacheKey key, long now) =>
        _entries.TryGetValue(key, out var entry) && now < entry.FreshUntil && now < entry.Until ? entry.Value : null;

    /// <summary>Keeps a value just read from the store, when it is fresh and no invalidation came since <paramref name="generation"/>.</summary>
    public void Offer(InertiaCacheKey key, string[] tags, byte[]? value, long generation, long now)
    {
        if (value is not { Length: >= 18 } || value.Length > MaxBytes / 16) return;
        var freshUntil = BinaryPrimitives.ReadInt64LittleEndian(value.AsSpan(2));
        if (now >= freshUntil) return;
        var entry = new Entry(value, freshUntil, now + (long)MaxAge.TotalMilliseconds, tags);
        var replaced = _entries.TryGetValue(key, out var old);
        if (replaced ? !_entries.TryUpdate(key, entry, old!) : !_entries.TryAdd(key, entry)) return;
        // An invalidation that ran between the generation read and the add may have missed this entry: undo it.
        if (Volatile.Read(ref _generation) != generation)
        {
            _entries.TryRemove(new KeyValuePair<InertiaCacheKey, Entry>(key, entry));
            return;
        }

        if (Interlocked.Add(ref _bytes, value.Length - (replaced ? old!.Value.Length : 0)) > MaxBytes) Trim();
    }

    // shortcut: evicts in dictionary order, not LRU; upgrade to a clock or LRU list if hit rates under memory pressure matter.
    private void Trim()
    {
        foreach (var pair in _entries)
        {
            if (Volatile.Read(ref _bytes) <= MaxBytes * 9 / 10) return;
            if (_entries.TryRemove(pair)) Interlocked.Add(ref _bytes, -pair.Value.Value.Length);
        }
    }

    public void InvalidateKey(InertiaCacheKey key)
    {
        Interlocked.Increment(ref _generation);
        Drop(key);
    }

    /// <summary>Drops this instance's copy without failing reads in flight (a fill or refresh of this instance stored the key).</summary>
    public void Drop(InertiaCacheKey key)
    {
        if (_entries.TryRemove(key, out var old)) Interlocked.Add(ref _bytes, -old.Value.Length);
    }

    public void InvalidateTag(string tag)
    {
        Interlocked.Increment(ref _generation);
        foreach (var pair in _entries)
        {
            if (Array.IndexOf(pair.Value.Tags, tag) >= 0 && _entries.TryRemove(pair)) Interlocked.Add(ref _bytes, -pair.Value.Value.Length);
        }
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        foreach (var pair in _entries)
        {
            if (_entries.TryRemove(pair)) Interlocked.Add(ref _bytes, -pair.Value.Value.Length);
        }
    }

    /// <summary>Tells the other instances (after the store changed): <paramref name="key"/> or <paramref name="tag"/>.</summary>
    public async ValueTask PublishAsync(InertiaCacheKey? key, string? tag, CancellationToken cancellationToken)
    {
        if (_backplane is null) return;
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(128);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("__inertia");
            writer.WriteString("event", Event);
            writer.WriteEndObject();
            if (key is { } k)
            {
                writer.WriteNumber("kind", (int)k.Kind);
                writer.WriteString("key", k.Value);
            }
            else writer.WriteString("tag", tag);
            writer.WriteEndObject();
        }

        using var payload = JsonDocument.Parse(buffer.WrittenMemory);
        var message = new LiveMessage(new LiveEvent(Event, Channel), payload.RootElement, null);
        await _backplane.PublishAsync(Channel, LiveWire.Write(message), cancellationToken);
    }

    private ValueTask ReceiveAsync(ReadOnlyMemory<byte> data)
    {
        if (LiveWire.TryRead(data.Span, out var message, out _, out _) && message.Event == Event)
        {
            var payload = message.Payload;
            if (payload.TryGetProperty("key", out var key) && payload.TryGetProperty("kind", out var kind))
                InvalidateKey(new InertiaCacheKey((InertiaCacheEntryKind)kind.GetInt32(), key.GetString()!));
            else if (payload.TryGetProperty("tag", out var tag)) InvalidateTag(tag.GetString()!);
        }

        return ValueTask.CompletedTask;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_backplane is not null && _subscription is null)
            _subscription = await _backplane.SubscribeAsync(ReceiveAsync, Clear, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _subscription, null) is { } subscription) await subscription.DisposeAsync();
    }

    internal long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();
}

/// <summary>Settings for the in-process cache that <see cref="InertiaLocalCacheServiceCollectionExtensions.AddInertiaLocalCache"/> adds.</summary>
public sealed class InertiaLocalCacheOptions
{
    /// <summary>The most bytes of cached values kept in each process. Default 64 MiB; must be positive.</summary>
    public long MaxBytes { get; set; } = 64L << 20;

    /// <summary>
    /// The longest an entry is kept in a process. Default 1 minute; must be positive. With a live backplane, changes made through
    /// <see cref="IInertiaCache"/> reach other instances in milliseconds; this bounds how long an instance can serve an old value when
    /// such a message is lost, or when there is no backplane.
    /// </summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Registers the in-process cache in front of a shared cache store.</summary>
public static class InertiaLocalCacheServiceCollectionExtensions
{
    /// <summary>
    /// Keeps a per-process copy of fresh cached props and SSR renders read from a shared store (Redis, PostgreSQL or a custom
    /// <see cref="IInertiaCacheStore"/>), so a hit needs no round trip. Removals and replacements made through
    /// <see cref="IInertiaCache"/> are sent to the other instances over the registered live backplane; until one arrives (usually a few
    /// milliseconds), another instance can still serve the old value. Without a backplane an entry lives at most
    /// <see cref="InertiaLocalCacheOptions.MaxAge"/>. Off unless this is called.
    /// </summary>
    public static IServiceCollection AddInertiaLocalCache(this IServiceCollection services, Action<InertiaLocalCacheOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new InertiaLocalCacheOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxBytes, nameof(options.MaxBytes));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.MaxAge, TimeSpan.Zero, nameof(options.MaxAge));
        services.AddSingleton(sp => new InertiaLocalCache(sp, sp.GetService<TimeProvider>() ?? TimeProvider.System, options.MaxBytes, options.MaxAge));
        services.AddHostedService(sp => sp.GetRequiredService<InertiaLocalCache>());
        return services;
    }
}
