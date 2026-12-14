using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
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
internal sealed class InertiaLocalCache : IHostedService, IAsyncDisposable, IDisposable
{
    internal const string Event = "inertia:cache";
    private static readonly LiveChannel Channel = LiveChannel.Private("inertia.cache");

    private readonly ConcurrentDictionary<InertiaCacheKey, Entry> _entries = new();
    private readonly IInertiaLiveBackplane? _backplane;
    private readonly TimeProvider _time;
    // Readers stay lock-free. Publish an entry and account for it in the same critical section as invalidations.
    private readonly Lock _writes = new();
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

    /// <summary>The bytes charged against <see cref="MaxBytes"/>: each entry's value plus <see cref="Cost"/>'s overhead.</summary>
    public long Bytes => Volatile.Read(ref _bytes);

    // The dictionary node, the entry record, the key and its string, measured on x64: small values would otherwise let the cache hold
    // several times MaxBytes (50-byte values in 64 MiB took 310 MiB of heap).
    internal const int EntryOverhead = 160;

    /// <summary>What an entry is charged against <see cref="MaxBytes"/>.</summary>
    internal static long Cost(InertiaCacheKey key, int valueLength) => valueLength + EntryOverhead + 2L * key.Value.Length;

    private sealed record Entry(byte[] Value, long FreshUntil, long Until, string[] Tags);

    /// <summary>Read before a store read; pass to <see cref="Offer"/>.</summary>
    public long Generation => Volatile.Read(ref _generation);

    public byte[]? TryGet(InertiaCacheKey key, long now) =>
        _entries.TryGetValue(key, out var entry) && now < entry.FreshUntil && now < entry.Until ? entry.Value : null;

    /// <summary>Keeps a value just read from the store, when it is fresh and no invalidation came since <paramref name="generation"/>.</summary>
    public void Offer(InertiaCacheKey key, string[] tags, ReadOnlyMemory<byte> value, long generation, long now)
    {
        if (value.Length < 18 || value.Length > MaxBytes / 16 || generation != Generation) return;
        var freshUntil = BinaryPrimitives.ReadInt64LittleEndian(value.Span[2..]);
        if (now >= freshUntil) return;

        // A raw Redis hit can be a slice of a larger reply. Only copy slices that qualify for admission.
        var bytes = MemoryMarshal.TryGetArray(value, out var segment) && segment.Count == segment.Array!.Length
            ? segment.Array : value.ToArray();
        var entry = new Entry(bytes, freshUntil, now + (long)MaxAge.TotalMilliseconds, tags);
        lock (_writes)
        {
            if (generation != _generation) return;
            _entries.TryGetValue(key, out var old);
            _entries[key] = entry;
            _bytes += Cost(key, bytes.Length) - (old is null ? 0 : Cost(key, old.Value.Length));
            if (_bytes > MaxBytes) Trim();
        }
    }

    // Evict in dictionary order down to a little under the budget: a deep trim (to 90%) made the offer that ran it take far longer.
    private void Trim()
    {
        foreach (var pair in _entries)
        {
            if (_bytes <= MaxBytes - MaxBytes / 64) return;
            Remove(pair.Key);
        }
    }

    public void InvalidateKey(InertiaCacheKey key)
    {
        lock (_writes)
        {
            Interlocked.Increment(ref _generation);
            Remove(key);
        }
    }

    /// <summary>Drops this instance's copy without failing reads in flight (a fill or refresh of this instance stored the key).</summary>
    public void Drop(InertiaCacheKey key)
    {
        lock (_writes) Remove(key);
    }

    private void Remove(InertiaCacheKey key)
    {
        if (_entries.TryRemove(key, out var old)) _bytes -= Cost(key, old.Value.Length);
    }

    public void InvalidateTag(string tag)
    {
        lock (_writes) Interlocked.Increment(ref _generation);
        // Scan outside the write lock. Remove only the exact entry observed by this scan.
        foreach (var pair in _entries)
        {
            if (Array.IndexOf(pair.Value.Tags, tag) < 0) continue;
            lock (_writes)
            {
                if (_entries.TryGetValue(pair.Key, out var current) && ReferenceEquals(current, pair.Value)) Remove(pair.Key);
            }
        }
    }

    public void Clear()
    {
        lock (_writes)
        {
            Interlocked.Increment(ref _generation);
            _entries.Clear();
            _bytes = 0;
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
        if (LiveWire.TryRead(data.Span, out var message, out _, out _, out _, requiredEvent: Event))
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

    // A synchronous ServiceProvider.Dispose() throws for a singleton that is only IAsyncDisposable.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _subscription, null) is not { } subscription) return;
        if (subscription is IDisposable disposable) disposable.Dispose();
        else subscription.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    internal long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();
}

/// <summary>Settings for the in-process cache that <see cref="InertiaLocalCacheServiceCollectionExtensions.AddInertiaLocalCache"/> adds.</summary>
public sealed class InertiaLocalCacheOptions
{
    /// <summary>
    /// The most bytes kept in each process: each entry's value plus about 160 bytes and twice its key's length for the entry itself.
    /// Default 64 MiB; must be positive.
    /// </summary>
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
