using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>
/// The store behind cached props (<see cref="InertiaProp.Cache(string, TimeSpan)"/>) and the SSR response cache. The default keeps props
/// in the app's <c>IMemoryCache</c> and renders in a private cache bounded by <see cref="SsrCacheOptions.MaxBytes"/>, per app instance.
/// Register your own singleton (before or after <c>AddInertia()</c>) to keep the entries elsewhere, such as a cache every instance shares.
/// </summary>
/// <remarks>
/// Values are bytes written by Inertia.Net that carry their own fresh and stale times, so a store only keeps each one for
/// <see cref="InertiaCacheEntryOptions.Expiration"/>. A key's <see cref="InertiaCacheKey.ToString"/> is its flat form for stores keyed by
/// strings (<c>inertia:prop:{key}</c>, <c>inertia:ssr:{hash}</c>), and every entry carries <see cref="InertiaCacheTags.Props"/> or
/// <see cref="InertiaCacheTags.Ssr"/> next to its own tags. While a page renders, a store that throws is logged and counts as a miss;
/// <see cref="IInertiaCache"/> lets the exception through.
/// </remarks>
public interface IInertiaCacheStore
{
    /// <summary>The value stored under <paramref name="key"/>, or null.</summary>
    ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken);

    /// <summary>Stores <paramref name="value"/> under <paramref name="key"/>, replacing any value. Inertia.Net never changes the array afterwards.</summary>
    ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken);

    /// <summary>Removes the value stored under <paramref name="key"/>, if any.</summary>
    ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken);

    /// <summary>Removes every value stored with <paramref name="tag"/>.</summary>
    ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken);
}

// Optional for built-in stores. The planner limits each request to a small batch.
internal interface IInertiaBulkPropStore
{
    // The planner passes distinct keys. The result is aligned with them: null for a missing or expired entry.
    ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken);
}

// Optional for built-in stores: a fill's "store unless another instance wrote it meanwhile" in one call instead of a read and a write.
internal interface IInertiaAddStore
{
    // Stores the value unless the key holds an unexpired entry; false when it does.
    ValueTask<bool> AddAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken);
}

/// <summary>What a cache entry holds.</summary>
public enum InertiaCacheEntryKind
{
    /// <summary>A prop value cached with <see cref="InertiaProp.Cache(string, TimeSpan)"/>.</summary>
    Prop,

    /// <summary>A server-side render (<see cref="SsrCacheOptions"/>).</summary>
    Ssr,
}

/// <summary>
/// The key of a cache entry: its kind and, for a prop, the key given to <see cref="InertiaProp.Cache(string, TimeSpan)"/>, for a render the
/// SHA-256 of the page JSON in hex. Kept apart so a lookup builds no string; <see cref="ToString"/> gives the flat form.
/// </summary>
/// <param name="Kind">What the entry holds.</param>
/// <param name="Value">The key within its kind.</param>
public readonly record struct InertiaCacheKey(InertiaCacheEntryKind Kind, string Value)
{
    /// <summary><c>inertia:prop:{Value}</c> or <c>inertia:ssr:{Value}</c>.</summary>
    public override string ToString() => (Kind == InertiaCacheEntryKind.Ssr ? "inertia:ssr:" : "inertia:prop:") + Value;
}

/// <summary>How long an <see cref="IInertiaCacheStore"/> keeps a value, and the tags it can be removed by.</summary>
public readonly struct InertiaCacheEntryOptions
{
    private readonly IReadOnlyList<string>? _tags;

    /// <summary>Creates the options.</summary>
    public InertiaCacheEntryOptions(TimeSpan expiration, IReadOnlyList<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        Expiration = expiration;
        _tags = tags;
    }

    /// <summary>How long to keep the value from now: its fresh time plus its stale time.</summary>
    public TimeSpan Expiration { get; }

    /// <summary>The value's tags, including <see cref="InertiaCacheTags.Props"/> or <see cref="InertiaCacheTags.Ssr"/>.</summary>
    public IReadOnlyList<string> Tags => _tags ?? [];
}

/// <summary>The tags every cache entry carries, by kind.</summary>
public static class InertiaCacheTags
{
    /// <summary>Carried by every cached prop.</summary>
    public const string Props = "inertia:props";

    /// <summary>Carried by every cached SSR render.</summary>
    public const string Ssr = "inertia:ssr";
}

/// <summary>
/// Removes and replaces cached props and SSR renders, in the configured <see cref="IInertiaCacheStore"/>. Inject it where the data
/// changes, e.g. after a save: <c>await cache.RemoveByTagAsync($"orders:{userId}")</c>.
/// </summary>
public interface IInertiaCache
{
    /// <summary>Removes the prop value cached under <paramref name="key"/> (the key given to <see cref="InertiaProp.Cache(string, TimeSpan)"/>).</summary>
    ValueTask RemovePropAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Removes every cached prop that carries <paramref name="tag"/>.</summary>
    ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default);

    /// <summary>Removes every cached prop.</summary>
    ValueTask ClearPropsAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes every cached SSR render.</summary>
    ValueTask ClearSsrAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Caches <paramref name="value"/> under <paramref name="key"/> as if a loader had returned it, e.g. the new value right after a save.
    /// It is serialized like a prop of type <typeparamref name="T"/> (a scroll prop's paging metadata comes from
    /// <see cref="IProvidesScrollMetadata"/>).
    /// </summary>
    /// <param name="key">The prop's cache key.</param>
    /// <param name="value">The value.</param>
    /// <param name="duration">How long the value is fresh.</param>
    /// <param name="staleFor">How long after that it is still served while a refresh runs; see <see cref="InertiaProp.Cache(string, TimeSpan, TimeSpan?, IEnumerable{string}?)"/>.</param>
    /// <param name="tags">Tags to remove the value by.</param>
    /// <param name="cancellationToken">Cancels the store call.</param>
    ValueTask SetPropAsync<T>(string key, T value, TimeSpan duration, TimeSpan? staleFor = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// A prop's <see cref="InertiaProp.Cache(string, TimeSpan)"/> settings, as small as those of 1.4 unless the prop has a stale time or tags
/// (<see cref="Extended"/>): one object per cached prop of every render.
/// </summary>
internal class PropCaching
{
    private static readonly string[] DefaultTags = [InertiaCacheTags.Props];

    private protected PropCaching(string key, TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        Key = key;
        Duration = duration;
    }

    public string Key { get; }

    public TimeSpan Duration { get; }

    public virtual TimeSpan StaleFor => TimeSpan.Zero;

    /// <summary>The tags, ending with <see cref="InertiaCacheTags.Props"/>.</summary>
    public virtual string[] Tags => DefaultTags;

    public InertiaCacheKey StoreKey => new(InertiaCacheEntryKind.Prop, Key);

    /// <summary>How long the store keeps the value: <see cref="Duration"/> plus <see cref="StaleFor"/>.</summary>
    public TimeSpan Expiration => InertiaCaching.Expiration(Duration, StaleFor);

    public static PropCaching Create(string key, TimeSpan duration, TimeSpan? staleFor, IEnumerable<string>? tags) =>
        staleFor is null && tags is null ? new PropCaching(key, duration) : new Extended(key, duration, staleFor ?? TimeSpan.Zero, tags);

    private sealed class Extended : PropCaching
    {
        private readonly string[] _tags;

        public Extended(string key, TimeSpan duration, TimeSpan staleFor, IEnumerable<string>? tags)
            : base(key, duration)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(staleFor, TimeSpan.Zero, nameof(staleFor));
            StaleFor = staleFor;
            _tags = tags is null ? DefaultTags : InertiaCaching.WithTag(tags, InertiaCacheTags.Props);
        }

        public override TimeSpan StaleFor { get; }

        public override string[] Tags => _tags;
    }
}

/// <summary>
/// A response's <see cref="InertiaResult.WithSsrCache(TimeSpan)"/> settings; a null stale time or render-behind follows
/// <see cref="SsrCacheOptions"/>.
/// </summary>
internal sealed record SsrCaching(TimeSpan Duration, TimeSpan? StaleFor, bool? RenderBehind = null);

/// <summary>A cached prop as the walk writes it: its HTML-safe JSON, whether that is an array, a scroll prop's paging metadata.</summary>
internal readonly record struct CachedProp(ReadOnlyMemory<byte> Json, bool IsArray, ScrollMetadata? Scroll, bool IsStale, long Stamp = 0);

/// <summary>A cached SSR render.</summary>
internal readonly record struct CachedRender(ReadOnlyMemory<byte> Head, ReadOnlyMemory<byte> Body, bool IsStale, long Stamp = 0);

/// <summary>
/// The rendering side of the caches: keys, the store calls (a failing store is logged and counts as a miss) and the refreshes in flight,
/// so a stale entry is refreshed once per key and app instance however many requests read it meanwhile.
/// </summary>
internal sealed partial class InertiaCaching
{
    internal static readonly string[] SsrTags = [InertiaCacheTags.Ssr];
    private static readonly TimeSpan FailureLogInterval = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    // Created on first use: an app that caches nothing never compiles these instantiations over the InertiaCacheKey struct at startup.
    private ConcurrentDictionary<InertiaCacheKey, long>? _refreshing; // the claim id of each key's refresh
    private ConcurrentDictionary<TaskCompletionSource, (InertiaCacheKey Key, string[] Tags)>? _storing; // stores that passed the stamp check
    private long _refreshClaims;
    private ConcurrentDictionary<InertiaCacheKey, (TaskCompletionSource<byte[]?> Completion, string[] Tags)>? _filling;
    private int _refreshCount;
    // Removals and replacements, counted per key and per tag in a fixed table: two names that share a slot only cost a spare reload.
    private readonly long[] _invalidations = new long[1024];
    private readonly long[] _written = new long[1024]; // per key slot: the write sequence number of its last completed store
    private long _writeSequence;
    private long _nextFailureLog;
    private int _suppressedFailures;

    private ConcurrentDictionary<InertiaCacheKey, long> Refreshing => LazyInitializer.EnsureInitialized(ref _refreshing, static () => new());

    private ConcurrentDictionary<TaskCompletionSource, (InertiaCacheKey Key, string[] Tags)> Storing => LazyInitializer.EnsureInitialized(ref _storing, static () => new());

    private ConcurrentDictionary<InertiaCacheKey, (TaskCompletionSource<byte[]?> Completion, string[] Tags)> Filling => LazyInitializer.EnsureInitialized(ref _filling, static () => new());

    public InertiaCaching(IInertiaCacheStore store, TimeProvider timeProvider, ILogger<InertiaCaching> logger, InertiaLocalCache? local = null)
    {
        Store = store;
        Local = local;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public IInertiaCacheStore Store { get; }

    /// <summary>The per-instance copy in front of a shared store, or null.</summary>
    public InertiaLocalCache? Local { get; }

    // A read through the local copy, when there is one.
    private ValueTask<byte[]?> ReadAsync(InertiaCacheKey key, string[] tags, CancellationToken cancellationToken)
    {
        if (Local is not { } local) return Store.GetAsync(key, cancellationToken);
        var now = Now();
        if (local.TryGet(key, now) is { } hit) return new(hit);
        return ReadThroughAsync(local, key, tags, local.Generation, cancellationToken);
    }

    private async ValueTask<byte[]?> ReadThroughAsync(InertiaLocalCache local, InertiaCacheKey key, string[] tags, long generation, CancellationToken cancellationToken)
    {
        var value = await Store.GetAsync(key, cancellationToken);
        if (value is not null) local.Offer(key, tags, value, generation, Now());
        return value;
    }

    /// <summary>A cached prop's read did not complete at once: the store is not local, so renders plan their reads (see <c>PropsWriter</c>).</summary>
    public volatile bool SawPendingRead;

    /// <summary>
    /// The key of a render: <c>2.</c> and the SHA-256, in hex, of the mount and the page JSON. Mounts can use different renderers, so
    /// identical page JSON on two mounts must not share HTML. The <c>2.</c> keeps keys from before the mount was hashed (bare hex) out.
    /// </summary>
    internal static InertiaCacheKey SsrKey(string? mount, ReadOnlySpan<byte> pageJson)
    {
        // One hash object per thread: GetHashAndReset leaves it ready for the next key.
        var sha = t_sha ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // The mount's UTF-8 length (-1 for the default mount) prefixes its bytes, so no mount name and page JSON pair can collide.
        Span<byte> length = stackalloc byte[sizeof(int)];
        var mountLength = mount is null ? -1 : System.Text.Encoding.UTF8.GetByteCount(mount);
        BinaryPrimitives.WriteInt32LittleEndian(length, mountLength);
        sha.AppendData(length);
        if (mount is not null)
        {
            // Mount names are short: no array per cache hit.
            Span<byte> name = mountLength <= 256 ? stackalloc byte[mountLength] : new byte[mountLength];
            System.Text.Encoding.UTF8.GetBytes(mount, name);
            sha.AppendData(name);
        }
        sha.AppendData(pageJson);
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        sha.GetHashAndReset(hash);
        return new(InertiaCacheEntryKind.Ssr, string.Create(2 + 2 * SHA256.HashSizeInBytes, hash, static (chars, bytes) =>
        {
            chars[0] = '2';
            chars[1] = '.';
            Convert.TryToHexString(bytes, chars[2..], out _);
        }));
    }

    [ThreadStatic]
    private static IncrementalHash? t_sha;

    /// <summary>The tags followed by <paramref name="tag"/>, in one array.</summary>
    internal static string[] WithTag(IEnumerable<string> tags, string tag)
    {
        string[] all;
        if (tags is ICollection<string> collection)
        {
            all = new string[collection.Count + 1];
            collection.CopyTo(all, 0);
        }
        else
        {
            all = [.. tags, tag];
        }

        all[^1] = tag;
        for (var i = 0; i < all.Length - 1; i++)
        {
            ArgumentException.ThrowIfNullOrEmpty(all[i], nameof(tags));
        }

        return all;
    }

    /// <summary>How long a store keeps an entry: its fresh time plus its stale time.</summary>
    internal static TimeSpan Expiration(TimeSpan duration, TimeSpan staleFor) =>
        staleFor > TimeSpan.MaxValue - duration ? TimeSpan.MaxValue : duration + staleFor;

    /// <summary>The fresh-until and expires-at times, in Unix milliseconds, of an entry stored now.</summary>
    internal (long FreshUntil, long ExpiresAt) Times(TimeSpan duration, TimeSpan expiration)
    {
        var now = Now();
        return (Add(now, duration), Add(now, expiration));
    }

    private static long Add(long now, TimeSpan span) => span.TotalMilliseconds >= long.MaxValue - now ? long.MaxValue : now + (long)span.TotalMilliseconds;

    public async ValueTask<CachedProp?> GetPropAsync(PropCaching caching, CancellationToken cancellationToken,
        InertiaMetrics? metrics = null, string? mount = null)
    {
        var key = caching.StoreKey;
        var stamp = InvalidationStamp(key, caching.Tags);
        var started = metrics?.PropLookupDurationEnabled == true ? Stopwatch.GetTimestamp() : 0;
        try
        {
            var value = await ReadAsync(key, caching.Tags, cancellationToken);
            CachedProp? hit = value is not null && CacheEntry.TryReadProp(value, Now(), out var prop) ? prop with { Stamp = stamp } : null;
            metrics?.RecordPropLookup(hit is { } cached ? cached.IsStale ? "stale" : "fresh" : "miss", started, mount);
            return hit;
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            metrics?.RecordPropLookup("error", started, mount);
            LogStoreFailure(ex, "read", key);
            return null;
        }
    }

    /// <summary>
    /// The planned lookup of <paramref name="props"/> when the local layer holds every one of them: no store read, nothing to await.
    /// Null when any is missing there, for <see cref="GetPropsAsync"/>.
    /// </summary>
    internal CachedProp?[]? TryGetPropsLocally(List<InertiaProp> props, InertiaMetrics metrics, string? mount)
    {
        if (Local is not { } layer) return null;
        var now = Now();
        foreach (var prop in props)
        {
            if (layer.TryGet(prop.Caching!.StoreKey, now) is null) return null;
        }

        var started = metrics.PropLookupDurationEnabled ? Stopwatch.GetTimestamp() : 0;
        var hits = new CachedProp?[props.Count];
        for (var i = 0; i < props.Count; i++)
        {
            var caching = props[i].Caching!;
            var stamp = InvalidationStamp(caching.StoreKey, caching.Tags); // before the read, as GetPropAsync takes it
            // An entry dropped since the check above is a miss, as if it had been dropped before.
            if (layer.TryGet(caching.StoreKey, now) is { } value && CacheEntry.TryReadProp(value, now, out var prop))
                hits[i] = prop with { Stamp = stamp };
            if (FirstOf(props, i, caching.StoreKey))
                metrics.RecordPropLookup(hits[i] is { } cached ? cached.IsStale ? "stale" : "fresh" : "miss", started, mount);
        }

        return hits;
    }

    // Whether props[index] is the first with its key: a key is looked up, and its metric recorded, once.
    private static bool FirstOf(List<InertiaProp> props, int index, InertiaCacheKey key)
    {
        for (var j = 0; j < index; j++)
        {
            if (props[j].Caching!.StoreKey == key) return false;
        }

        return true;
    }

    internal async Task<CachedProp?[]> GetPropsAsync(IInertiaBulkPropStore store, List<InertiaProp> props,
        InertiaMetrics metrics, string? mount, CancellationToken cancellationToken)
    {
        // The distinct keys, and each prop's position among them. The planner sends at most 64 props, so a scan finds duplicates.
        var count = props.Count;
        var stamps = new long[count];
        var slots = new int[count];
        var keys = new InertiaCacheKey[count];
        var distinct = 0;
        for (var i = 0; i < count; i++)
        {
            var caching = props[i].Caching!;
            var slot = Array.IndexOf(keys, caching.StoreKey, 0, distinct);
            if (slot < 0) keys[slot = distinct++] = caching.StoreKey;
            slots[i] = slot;
            stamps[i] = InvalidationStamp(caching.StoreKey, caching.Tags);
        }

        var hits = new CachedProp?[count];
        var started = metrics.PropLookupDurationEnabled ? Stopwatch.GetTimestamp() : 0;
        var values = new ReadOnlyMemory<byte>?[distinct];
        var generation = Local?.Generation ?? 0;
        var missing = distinct;
        if (Local is { } layer)
        {
            var now = Now();
            for (var k = 0; k < distinct; k++)
            {
                if (layer.TryGet(keys[k], now) is { } copy)
                {
                    values[k] = copy;
                    missing--;
                }
            }
        }

        bool[]? read = null; // which keys the store answered: only those are offered to the local layer
        try
        {
            if (missing > 0)
            {
                // Only the keys the local layer did not have, by position.
                var rest = missing == distinct ? distinct == count ? keys : keys[..distinct] : new InertiaCacheKey[missing];
                var positions = missing == distinct ? null : new int[missing];
                if (positions is not null)
                {
                    for (int k = 0, r = 0; k < distinct; k++)
                    {
                        if (values[k] is not null) continue;
                        rest[r] = keys[k];
                        positions[r++] = k;
                    }
                }

                ReadOnlyMemory<byte>?[] answers;
                if (rest.Length == 1)
                {
                    var one = await Store.GetAsync(rest[0], cancellationToken);
                    answers = [one is null ? null : one];
                }
                else answers = await store.GetManyAsync(rest, cancellationToken);
                read = new bool[distinct];
                for (var r = 0; r < rest.Length; r++)
                {
                    if (answers[r] is not { } answer) continue;
                    var k = positions?[r] ?? r;
                    values[k] = answer;
                    read[k] = true;
                }

                Offer();
            }
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "read", props[0].Caching!.StoreKey);
            for (var k = 0; k < distinct; k++) metrics.RecordPropLookup("error", started, mount);
            return hits;
        }

        var at = Now();
        for (var i = 0; i < count; i++)
        {
            if (values[slots[i]] is { } value && CacheEntry.TryReadProp(value, at, out var prop))
                hits[i] = prop with { Stamp = stamps[i] };
            if (FirstOf(props, i, props[i].Caching!.StoreKey))
                metrics.RecordPropLookup(hits[i] is { } cached ? cached.IsStale ? "stale" : "fresh" : "miss", started, mount);
        }
        return hits;

        void Offer()
        {
            if (Local is not { } layer) return;
            var now = Now();
            for (var i = 0; i < count; i++)
            {
                var slot = slots[i];
                if (!read![slot]) continue;
                var caching = props[i].Caching!;
                if (distinct != count && !CanOffer(i, caching)) continue;
                layer.Offer(caching.StoreKey, caching.Tags, values[slot]!.Value, generation, now);
            }
        }

        // Only duplicate-key batches need this check. Admit once, and only with unambiguous invalidation tags.
        bool CanOffer(int index, PropCaching caching)
        {
            for (var j = 0; j < count; j++)
            {
                var other = props[j].Caching!;
                if (j == index || other.Key != caching.Key) continue;
                if (j < index || !other.Tags.AsSpan().SequenceEqual(caching.Tags)) return false;
            }
            return true;
        }
    }

    public async ValueTask<CachedRender?> GetRenderAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        var stamp = InvalidationStamp(key, SsrTags);
        var value = await GetAsync(key, cancellationToken);
        return value is not null && CacheEntry.TryReadRender(value, Now(), out var render) ? render with { Stamp = stamp } : null;
    }

    /// <summary>Claims a missing entry, or returns the current fill whose successful bytes are shared even if storage fails.</summary>
    public bool TryBeginFill(InertiaCacheKey key, string[] tags, out TaskCompletionSource<byte[]?> completion)
    {
        if (Filling.TryGetValue(key, out var fill))
        {
            completion = fill.Completion;
            return false;
        }

        var candidate = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        completion = Filling.GetOrAdd(key, (candidate, tags)).Completion;
        return ReferenceEquals(completion, candidate);
    }

    /// <summary>Releases this fill's claim (not a newer fill's of the same key) and ends its waiters with nothing, unless it published.</summary>
    public void EndFill(InertiaCacheKey key, TaskCompletionSource<byte[]?> completion)
    {
        if (Filling.TryGetValue(key, out var fill) && ReferenceEquals(fill.Completion, completion))
        {
            Filling.TryRemove(new KeyValuePair<InertiaCacheKey, (TaskCompletionSource<byte[]?>, string[])>(key, fill));
        }

        completion.TrySetResult(null);
    }

    /// <summary>The number of writes marked so far: read before a render's lookups, then passed to <see cref="WrittenSince"/>.</summary>
    public long WriteSequence => Volatile.Read(ref _writeSequence);

    /// <summary>
    /// Whether a store of <paramref name="key"/> by this app instance (a fill, a refresh, <see cref="IInertiaCache.SetPropAsync"/>)
    /// finished after <paramref name="sequence"/> was read (a key sharing its slot counts too). A miss looked up after that read is
    /// current at its claim unless this is true, as far as this instance knows: a store marked before had reached the store first.
    /// </summary>
    public bool WrittenSince(InertiaCacheKey key, long sequence) => Volatile.Read(ref _written[Slot(key)]) > sequence;

    /// <summary>Marks a write of <paramref name="key"/> that has reached the store (or failed). Slots only move forward.</summary>
    public void MarkWritten(InertiaCacheKey key)
    {
        var sequence = Interlocked.Increment(ref _writeSequence);
        ref var slot = ref _written[Slot(key)];
        long current;
        while ((current = Volatile.Read(ref slot)) < sequence && Interlocked.CompareExchange(ref slot, sequence, current) != current)
        {
        }
    }

    /// <summary>
    /// The removals and replacements made through <see cref="IInertiaCache"/> that reach an entry: those of its key and of each of its
    /// tags. A fill or refresh reads it before its loader runs and passes it to <see cref="SetAsync"/>, so a value loaded before such a
    /// mutation is neither stored nor shared after it. A mutation of another key or tag leaves it unchanged.
    /// </summary>
    public long InvalidationStamp(InertiaCacheKey key, string[] tags)
    {
        // The counts only grow, so the sum changes exactly when one of them does.
        var stamp = Volatile.Read(ref _invalidations[Slot(key)]);
        foreach (var tag in tags)
        {
            stamp += Volatile.Read(ref _invalidations[Slot(tag, 0)]);
        }

        return stamp;
    }

    private int Slot(InertiaCacheKey key) => Slot(key.Value, (uint)key.Kind + 1);

    // FNV-1a, not string.GetHashCode: that one changes with every process, so two names would share a slot in one run and not the next.
    private int Slot(string name, uint seed)
    {
        var hash = 2166136261 ^ seed;
        foreach (var character in name)
        {
            hash = (hash ^ character) * 16777619;
        }

        return (int)((hash ^ (hash >> 16)) % (uint)_invalidations.Length);
    }

    /// <summary>
    /// Begins a removal or replacement of one entry on this app instance. A fill of it that started before no longer takes new waiters
    /// (a later request loads afresh), a store of it that starts after is skipped, and it returns once the stores already under way
    /// have finished, so the mutation that follows lands after them and later readers see its result.
    /// </summary>
    public ValueTask BeginMutationAsync(InertiaCacheKey key)
    {
        Interlocked.Increment(ref _invalidations[Slot(key)]);
        Filling.TryRemove(key, out _);
        return StoresUnderWayAsync(key, null);
    }

    /// <summary>As <see cref="BeginMutationAsync(InertiaCacheKey)"/>, for every entry that is loaded with <paramref name="tag"/>.</summary>
    public ValueTask BeginMutationAsync(string tag)
    {
        Interlocked.Increment(ref _invalidations[Slot(tag, 0)]);
        foreach (var fill in Filling)
        {
            if (Array.IndexOf(fill.Value.Tags, tag) >= 0) Filling.TryRemove(fill);
        }

        return StoresUnderWayAsync(default, tag);
    }

    private async ValueTask StoresUnderWayAsync(InertiaCacheKey key, string? tag)
    {
        if (!Storing.IsEmpty)
        {
            await Task.WhenAll(Storing
                .Where(store => tag is null ? store.Value.Key == key : Array.IndexOf(store.Value.Tags, tag) >= 0)
                .Select(store => store.Key.Task));
        }
    }

    /// <summary>
    /// Stores an entry while rendering: a failing store is logged and the page is still written. With a <paramref name="stamp"/> from
    /// <see cref="InvalidationStamp"/>, a mutation of this key or of one of these tags since then skips the store; a cancelled token (a
    /// request gone, a refresh past its deadline) skips it too. Returns whether the value is still current, that is, no such mutation
    /// began since <paramref name="stamp"/>: only then may a fill share it with its waiters.
    /// </summary>
    public async ValueTask<bool> SetAsync(InertiaCacheKey key, byte[] value, TimeSpan expiration, string[] tags, CancellationToken cancellationToken, long? stamp = null, bool ifAbsent = false)
    {
        // Registered before the stamp check: a mutation that increments the stamp afterwards waits for this store (see BeginMutationAsync).
        var storing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Storing.TryAdd(storing, (key, tags));
        try
        {
            if ((stamp is { } before && before != InvalidationStamp(key, tags)) || cancellationToken.IsCancellationRequested) return Current();
            if (ifAbsent)
            {
                if (!await ((IInertiaAddStore)Store).AddAsync(key, value, new InertiaCacheEntryOptions(expiration, tags), cancellationToken)) return false;
            }
            else await Store.SetAsync(key, value, new InertiaCacheEntryOptions(expiration, tags), cancellationToken);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "store", key);
        }
        finally
        {
            Local?.Drop(key); // this instance wrote it: the next read takes the stored value
            MarkWritten(key); // before a fill's claim ends: whoever claims the key next reads it
            Storing.TryRemove(storing, out _);
            storing.SetResult();
        }

        return Current();

        bool Current() => stamp is not { } loaded || loaded == InvalidationStamp(key, tags);
    }

    /// <summary>Whether a refresh of the entry is in flight.</summary>
    public bool IsRefreshing(InertiaCacheKey key) => Volatile.Read(ref _refreshCount) != 0 && Refreshing.ContainsKey(key);

    /// <summary>Claims the refresh of a stale entry; false while another request's refresh of it is in flight.</summary>
    public bool TryBeginRefresh(InertiaCacheKey key, out long claim)
    {
        claim = Interlocked.Increment(ref _refreshClaims);
        if (!Refreshing.TryAdd(key, claim))
        {
            return false;
        }

        Interlocked.Increment(ref _refreshCount);
        return true;
    }

    /// <summary>Releases a refresh claim; a refresh that timed out and was replaced by a newer one leaves the newer claim alone.</summary>
    public void EndRefresh(InertiaCacheKey key, long claim)
    {
        if (Refreshing.TryRemove(new KeyValuePair<InertiaCacheKey, long>(key, claim)))
        {
            Interlocked.Decrement(ref _refreshCount);
        }
    }

    public void LogRefreshFailure(Exception exception, string what) => LogRefreshFailed(_logger, exception, what);

    private long Now() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAsync(key, SsrTags, cancellationToken);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "read", key);
            return null;
        }
    }

    private static bool IsCancellation(Exception ex, CancellationToken cancellationToken) =>
        ex is OperationCanceledException && cancellationToken.IsCancellationRequested;

    // At most one message per interval, so a store that is down does not log once per cached prop of every page.
    private void LogStoreFailure(Exception exception, string operation, InertiaCacheKey key)
    {
        var now = _timeProvider.GetTimestamp();
        var next = Volatile.Read(ref _nextFailureLog);
        var due = now + (long)(FailureLogInterval.TotalSeconds * _timeProvider.TimestampFrequency);
        if (now < next || Interlocked.CompareExchange(ref _nextFailureLog, due, next) != next)
        {
            Interlocked.Increment(ref _suppressedFailures);
            return;
        }

        LogStoreFailed(_logger, exception, operation, key.ToString(), Interlocked.Exchange(ref _suppressedFailures, 0));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Inertia cache store failed to {Operation} '{Key}'; rendering without the cache ({Suppressed} similar failures not logged since the last message)")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception, string operation, string key, int suppressed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the stale Inertia cache entry for {What} failed; the stale entry is kept until it expires")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception, string what);
}

/// <summary>
/// The bytes Inertia.Net keeps in an <see cref="IInertiaCacheStore"/>. A header of 18 bytes: the kind (and format version), flags, then the
/// fresh-until and expires-at times in Unix milliseconds (little-endian). A prop follows with its scroll metadata when it has some
/// (a 4-byte length and JSON) and its JSON; a render with its head length (4 bytes), head and body. Anything else reads as a miss, so a
/// shared store can outlive a format change.
/// </summary>
/// <summary>
/// The cache stores a render started without waiting for them, so the stores of a page's cached props run together. The render awaits
/// them all before it ends. Pooled with its props writer.
/// </summary>
internal sealed class PendingStores
{
    private readonly List<Task> _tasks = [];

    private bool _cancelled;

    /// <summary><see cref="InertiaCaching.WriteSequence"/> when the render began, before any of its lookups.</summary>
    public long WriteSequence { get; private set; }

    private readonly Dictionary<InertiaCacheKey, CachedProp> _written = [];

    /// <summary>
    /// The value this render wrote first for <paramref name="key"/>, or <paramref name="value"/> when it is the first: props sharing a key
    /// show one value even when one was loaded and another read after a write of another app instance. Called by the writer only.
    /// </summary>
    public CachedProp Settle(InertiaCacheKey key, CachedProp value)
    {
        ref var first = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_written, key, out var exists);
        if (!exists) first = value;
        return first;
    }

    /// <summary>Starts a render: its first <see cref="InertiaCaching.WriteSequence"/> and no values written yet.</summary>
    public void Begin(long writeSequence)
    {
        WriteSequence = writeSequence;
        _written.Clear();
    }

    /// <summary>Ends a render: drops the values it wrote, so a pooled writer holds no cached payloads while idle.</summary>
    public void End() => _written.Clear();

    /// <summary>A store was cancelled (the request is gone): the render that drains it must not end as if it succeeded.</summary>
    public void MarkCancelled() => Volatile.Write(ref _cancelled, true);

    public void Add(Task store)
    {
        lock (_tasks) _tasks.Add(store);
    }

    /// <summary>
    /// Awaits every store added so far, including those added while waiting, and returns whether one was cancelled. The stores never fail.
    /// </summary>
    public async ValueTask<bool> DrainAsync()
    {
        while (true)
        {
            Task[] stores;
            lock (_tasks)
            {
                if (_tasks.Count == 0)
                {
                    var cancelled = _cancelled;
                    _cancelled = false;
                    return cancelled;
                }

                stores = [.. _tasks];
                _tasks.Clear();
            }

            await Task.WhenAll(stores);
        }
    }
}

internal static class CacheEntry
{
    private const byte PropKind = 1, RenderKind = 2;
    private const byte IsArrayFlag = 1, HasScrollFlag = 2;
    private const int HeaderSize = 18, LengthSize = 4;

    /// <summary>Reserves the header and writes the scroll metadata of a prop entry, whose length it returns; the value's JSON goes next.</summary>
    public static int BeginProp(PooledBufferWriter buffer, ScrollMetadata? scroll)
    {
        buffer.GetSpan(HeaderSize + LengthSize);
        buffer.Advance(scroll is null ? HeaderSize : HeaderSize + LengthSize);
        if (scroll is null)
        {
            return 0;
        }

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("pageName", scroll.PageName);
            WritePage(writer, "previousPage", scroll.PreviousPage);
            WritePage(writer, "nextPage", scroll.NextPage);
            WritePage(writer, "currentPage", scroll.CurrentPage);
            writer.WriteEndObject();
        }

        return buffer.WrittenMemory.Length - HeaderSize - LengthSize;
    }

    /// <summary>The finished prop entry, and the prop as the walk writes it.</summary>
    public static byte[] EndProp(PooledBufferWriter buffer, ScrollMetadata? scroll, int scrollLength, long freshUntil, long expiresAt, out CachedProp prop)
    {
        var entry = buffer.WrittenMemory.ToArray();
        var jsonStart = HeaderSize;
        if (scroll is not null)
        {
            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(HeaderSize), scrollLength);
            jsonStart += LengthSize + scrollLength;
        }

        var isArray = entry.Length > jsonStart && entry[jsonStart] == (byte)'[';
        WriteHeader(entry, PropKind, (byte)((isArray ? IsArrayFlag : 0) | (scroll is null ? 0 : HasScrollFlag)), freshUntil, expiresAt);
        prop = new CachedProp(entry.AsMemory(jsonStart), isArray, scroll, IsStale: false);
        return entry;
    }

    public static bool TryReadProp(ReadOnlyMemory<byte> entry, long now, out CachedProp prop)
    {
        prop = default;
        if (!TryReadHeader(entry.Span, PropKind, now, out var flags, out var stale))
        {
            return false;
        }

        var jsonStart = HeaderSize;
        ScrollMetadata? scroll = null;
        if ((flags & HasScrollFlag) != 0)
        {
            if (entry.Length < HeaderSize + LengthSize)
            {
                return false;
            }

            var length = BinaryPrimitives.ReadInt32LittleEndian(entry.Span[HeaderSize..]);
            if (length < 0 || length > entry.Length - HeaderSize - LengthSize || !TryReadScroll(entry.Span.Slice(HeaderSize + LengthSize, length), out scroll))
            {
                return false;
            }

            jsonStart += LengthSize + length;
        }

        if (entry.Length == jsonStart)
        {
            return false;
        }

        prop = new CachedProp(entry[jsonStart..], (flags & IsArrayFlag) != 0, scroll, stale);
        return true;
    }

    public static byte[] CreateRender(ReadOnlySpan<byte> head, ReadOnlySpan<byte> body, long freshUntil, long expiresAt, out CachedRender render)
    {
        var entry = new byte[HeaderSize + LengthSize + head.Length + body.Length];
        WriteHeader(entry, RenderKind, 0, freshUntil, expiresAt);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(HeaderSize), head.Length);
        head.CopyTo(entry.AsSpan(HeaderSize + LengthSize));
        body.CopyTo(entry.AsSpan(HeaderSize + LengthSize + head.Length));
        render = new CachedRender(entry.AsMemory(HeaderSize + LengthSize, head.Length), entry.AsMemory(HeaderSize + LengthSize + head.Length), IsStale: false);
        return entry;
    }

    public static bool TryReadRender(byte[] entry, long now, out CachedRender render)
    {
        render = default;
        if (!TryReadHeader(entry.AsSpan(), RenderKind, now, out _, out var stale) || entry.Length < HeaderSize + LengthSize)
        {
            return false;
        }

        var headLength = BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(HeaderSize));
        if (headLength < 0 || headLength > entry.Length - HeaderSize - LengthSize)
        {
            return false;
        }

        var bodyStart = HeaderSize + LengthSize + headLength;
        render = new CachedRender(entry.AsMemory(HeaderSize + LengthSize, headLength), entry.AsMemory(bodyStart), stale);
        return true;
    }

    private static void WriteHeader(Span<byte> entry, byte kind, byte flags, long freshUntil, long expiresAt)
    {
        entry[0] = kind;
        entry[1] = flags;
        BinaryPrimitives.WriteInt64LittleEndian(entry[2..], freshUntil);
        BinaryPrimitives.WriteInt64LittleEndian(entry[10..], expiresAt);
    }

    // The entry's own expiry decides, whatever the store's clock does: an entry past it is a miss, one past its fresh time is stale.
    private static bool TryReadHeader(ReadOnlySpan<byte> entry, byte kind, long now, out byte flags, out bool stale)
    {
        flags = 0;
        stale = false;
        if (entry.Length < HeaderSize || entry[0] != kind)
        {
            return false;
        }

        var expiresAt = BinaryPrimitives.ReadInt64LittleEndian(entry[10..]);
        if (now >= expiresAt)
        {
            return false;
        }

        flags = entry[1];
        stale = now >= BinaryPrimitives.ReadInt64LittleEndian(entry[2..]);
        return true;
    }

    private static void WritePage(Utf8JsonWriter writer, string name, object? page)
    {
        switch (page)
        {
            case null:
                writer.WriteNull(name);
                break;
            case int number:
                writer.WriteNumber(name, number);
                break;
            case long number:
                writer.WriteNumber(name, number);
                break;
            case string text:
                writer.WriteString(name, text);
                break;
            default:
                throw new InvalidOperationException($"Scroll page values must be int, long, string or null, not '{page.GetType()}'.");
        }
    }

    private static bool TryReadScroll(ReadOnlySpan<byte> json, out ScrollMetadata? scroll)
    {
        scroll = null;
        string? pageName = null;
        object? previous = null, next = null, current = null;
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                object? value = reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Number => reader.TryGetInt32(out var number) ? number : reader.GetInt64(),
                    _ => null,
                };
                switch (name)
                {
                    case "pageName": pageName = value as string; break;
                    case "previousPage": previous = value; break;
                    case "nextPage": next = value; break;
                    case "currentPage": current = value; break;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        if (pageName is null)
        {
            return false;
        }

        scroll = new ScrollMetadata(pageName, previous, next, current);
        return true;
    }
}

/// <summary>The <see cref="IInertiaCache"/> service.</summary>
internal sealed class InertiaCache(InertiaCaching caching, InertiaPageWriter pages) : IInertiaCache
{
    public async ValueTask RemovePropAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var storeKey = new InertiaCacheKey(InertiaCacheEntryKind.Prop, key);
        await caching.BeginMutationAsync(storeKey);
        try
        {
            await caching.Store.RemoveAsync(storeKey, cancellationToken);
        }
        finally
        {
            // A local read can still fetch the old value until the shared store finishes the mutation.
            caching.Local?.InvalidateKey(storeKey);
        }

        if (caching.Local is { } local) await local.PublishAsync(storeKey, null, cancellationToken);
    }

    public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        await caching.BeginMutationAsync(tag);
        try
        {
            await caching.Store.RemoveByTagAsync(tag, cancellationToken);
        }
        finally
        {
            if (tag is InertiaCacheTags.Props or InertiaCacheTags.Ssr) caching.Local?.Clear();
            else caching.Local?.InvalidateTag(tag);
        }

        if (caching.Local is { } local) await local.PublishAsync(null, tag, cancellationToken);
    }

    public ValueTask ClearPropsAsync(CancellationToken cancellationToken = default) =>
        RemoveByTagAsync(InertiaCacheTags.Props, cancellationToken);

    public ValueTask ClearSsrAsync(CancellationToken cancellationToken = default) =>
        RemoveByTagAsync(InertiaCacheTags.Ssr, cancellationToken);

    public async ValueTask SetPropAsync<T>(string key, T value, TimeSpan duration, TimeSpan? staleFor = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
    {
        var settings = PropCaching.Create(key, duration, staleFor, tags);
        var entry = pages.CreateCacheEntry(typeof(T), value, (value as IProvidesScrollMetadata)?.GetScrollMetadata(), settings, key, out _);
        // A mutation like a removal: an older fill or refresh completing later must not overwrite this value or share its own.
        await caching.BeginMutationAsync(settings.StoreKey);
        try
        {
            await caching.Store.SetAsync(settings.StoreKey, entry, new InertiaCacheEntryOptions(settings.Expiration, settings.Tags), cancellationToken);
        }
        finally
        {
            caching.Local?.InvalidateKey(settings.StoreKey);
            caching.MarkWritten(settings.StoreKey); // a render that missed it meanwhile reads again before loading
        }

        if (caching.Local is { } local) await local.PublishAsync(settings.StoreKey, null, cancellationToken);
    }
}
