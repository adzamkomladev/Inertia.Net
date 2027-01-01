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

    /// <summary>
    /// Carried by the cached props whose loader reads <paramref name="table"/> (<c>TrackTables()</c> in Inertia.Net.EntityFrameworkCore). Remove it after a
    /// change Entity Framework Core does not see: <c>await cache.RemoveByTagAsync(InertiaCacheTags.Table("orders"))</c>.
    /// </summary>
    public static string Table(string table)
    {
        ArgumentException.ThrowIfNullOrEmpty(table);
        return "inertia:table:" + table.ToLowerInvariant();
    }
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
internal partial class PropCaching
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
internal readonly record struct CachedProp(ReadOnlyMemory<byte> Json, bool IsArray, ScrollMetadata? Scroll, bool IsStale, long Stamp = 0, long FreshUntil = long.MaxValue, PropSource Source = PropSource.Store);

internal enum PropSource : byte { Store, Memory, Local, Joined, Loader }

/// <summary>A cached SSR render.</summary>
internal readonly record struct CachedRender(ReadOnlyMemory<byte> Head, ReadOnlyMemory<byte> Body, bool IsStale, long Stamp = 0);

/// <summary>
/// The rendering side of the caches: keys, the store calls (a failing store is logged and counts as a miss) and the refreshes in flight,
/// so a stale entry is refreshed once per key and app instance however many requests read it meanwhile.
/// </summary>
internal sealed partial class InertiaCaching
{
    internal event Action? SsrCleared;

    internal void NotifySsrCleared() => SsrCleared?.Invoke();

    internal static readonly string[] SsrTags = [InertiaCacheTags.Ssr];
    private static readonly TimeSpan FailureLogInterval = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    // Created on first use: an app that caches nothing never compiles these instantiations over the InertiaCacheKey struct at startup.
    private ConcurrentDictionary<InertiaCacheKey, (long Claim, string[]? Tags)>? _refreshing;
    private ConcurrentDictionary<TaskCompletionSource, (InertiaCacheKey Key, string[] Tags)>? _storing; // stores that passed the stamp check
    private long _refreshClaims;
    private ConcurrentDictionary<InertiaCacheKey, (TaskCompletionSource<byte[]?> Completion, string[] Tags)>? _filling;
    private int _refreshCount;
    // Removals and replacements, counted per key and per tag in a fixed table: two names that share a slot only cost a spare reload.
    private readonly long[] _invalidations = new long[1024];
    private readonly int[] _mutating = new int[1024];
    private readonly long[] _written = new long[1024]; // per key slot: the write sequence number of its last completed store
    private long _writeSequence;
    private long _nextFailureLog;
    private int _suppressedFailures;

    private ConcurrentDictionary<InertiaCacheKey, (long Claim, string[]? Tags)> Refreshing => LazyInitializer.EnsureInitialized(ref _refreshing, static () => new());

    private ConcurrentDictionary<TaskCompletionSource, (InertiaCacheKey Key, string[] Tags)> Storing => LazyInitializer.EnsureInitialized(ref _storing, static () => new());

    private ConcurrentDictionary<InertiaCacheKey, (TaskCompletionSource<byte[]?> Completion, string[] Tags)> Filling => LazyInitializer.EnsureInitialized(ref _filling, static () => new());

    public InertiaCaching(IInertiaCacheStore store, TimeProvider timeProvider, ILogger<InertiaCaching> logger, InertiaLocalCache? local = null,
        Microsoft.Extensions.Options.IOptions<InertiaOptions>? options = null, InertiaMetrics? metrics = null, DeferredStores? deferred = null)
    {
        Store = store;
        Local = local;
        if (local is not null) local.Invalidated += InvalidateClaims;
        if (store is not MemoryInertiaCacheStore && options?.Value.SharePendingCacheReads == true) _reads = new(metrics);
        _storeMetrics = store is MemoryInertiaCacheStore ? null : metrics;
        Deferred = store is MemoryInertiaCacheStore ? null : deferred;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public IInertiaCacheStore Store { get; }
    private readonly InertiaMetrics? _storeMetrics;

    /// <summary>Takes the writes a page need not wait for; null for the memory store, whose writes end at once.</summary>
    public DeferredStores? Deferred { get; }

    /// <summary>The per-instance copy in front of a shared store, or null.</summary>
    public InertiaLocalCache? Local { get; }

    // A read through the local copy, when there is one.
    private async ValueTask<ReadOnlyMemory<byte>?> ReadAsync(InertiaCacheKey key, string[] tags, CancellationToken cancellationToken, PropCaching? settings = null)
    {
        var local = settings?.AllowLocal == false ? null : Local;
        var generation = Local?.Generation ?? 0;
        ReadOnlyMemory<byte>? value;
        if (settings is PropCaching.Recipe { MaxBytes: { } limit } && Store is ILimitedPropReads { Enabled: true } limited)
        {
            // A smaller reader's miss must never be shared with another recipe for the same key.
            value = (await limited.ReadLimitedAsync([key], [limit], cancellationToken)).Values[0];
        }
        else if (_reads is not null) return await SharedReadAsync(key, tags, generation, local, settings, cancellationToken);
        else if (key.Kind == InertiaCacheEntryKind.Prop && Fenced is { } fenced)
        {
            var read = await fenced.GetFencedAsync([key], cancellationToken);
            value = read.Values[0];
            if (value is null && read.Fence is { } fence) RecordMiss(key, fence);
        }
        else value = await Store.GetAsync(key, cancellationToken) is { } bytes ? bytes : (ReadOnlyMemory<byte>?)null;
        if (value is not { } found) return null;
        if (local is not null && settings?.Accepts(found.Length) != false) local.Offer(key, tags, found, generation, Now());
        return value;
    }

    /// <summary>A cached prop's read did not complete at once: the store is not local, so renders plan their reads (see <c>PropsWriter</c>).</summary>
    public volatile bool SawPendingRead;

    /// <summary>
    /// The key of a render: <c>2.</c> and the SHA-256, in hex, of the mount and the page JSON. Mounts can use different renderers, so
    /// identical page JSON on two mounts must not share HTML. The <c>3.</c> namespace also binds the deployment and exact request.
    /// </summary>
    internal static InertiaCacheKey SsrKey(string? mount, ReadOnlySpan<byte> pageJson, string? revision = null, Microsoft.AspNetCore.Http.HttpRequest? request = null)
    {
        // One hash object per thread: GetHashAndReset leaves it ready for the next key.
        var sha = t_sha ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendIdentity(sha, mount);
        if (revision is not null)
        {
            AppendIdentity(sha, revision);
            AppendIdentity(sha, request?.Scheme);
            AppendIdentity(sha, request?.Host.Value);
            AppendIdentity(sha, request?.PathBase.Value ?? "");
            AppendIdentity(sha, request?.Path.Value ?? "");
            AppendIdentity(sha, request?.QueryString.Value ?? "");
        }
        sha.AppendData(pageJson);
        Span<byte> hash = stackalloc byte[1 + SHA256.HashSizeInBytes];
        hash[0] = revision is null ? (byte)'2' : (byte)'3';
        sha.GetHashAndReset(hash[1..]);
        return new(InertiaCacheEntryKind.Ssr, string.Create(2 + 2 * SHA256.HashSizeInBytes, hash, static (chars, bytes) =>
        {
            chars[0] = (char)bytes[0];
            chars[1] = '.';
            Convert.TryToHexString(bytes[1..], chars[2..], out _);
        }));
    }

    [ThreadStatic]
    private static IncrementalHash? t_sha;

    /// <summary>Canonical ordinal set, with the implied kind tag always last.</summary>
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

        if (all.Length == 1 || (all.Length == 2 && all[0] != tag)) return all;
        Array.Sort(all, 0, all.Length - 1, StringComparer.Ordinal);
        var count = 0;
        foreach (var item in all)
        {
            if (item != tag && (count == 0 || all[count - 1] != item)) all[count++] = item;
        }
        all[count++] = tag;
        return count == all.Length ? all : all[..count];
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
            var local = caching.AllowLocal ? Local?.TryGet(key, Now()) : null;
            ReadOnlyMemory<byte>? value;
            if (local is not null) value = local;
            else if (Store is MemoryInertiaCacheStore memory && Local is null)
            {
                var immediate = memory.Get(key);
                value = immediate is null ? null : immediate.AsMemory();
            }
            else if (BackingOff())
            {
                metrics?.RecordPropLookup("error", started, mount);
                return null;
            }
            else
            {
                value = await ReadAsync(key, caching.Tags, cancellationToken, caching);
                StoreHealthy();
            }
            cancellationToken.ThrowIfCancellationRequested();
            CachedProp? hit = value is { } bytes && caching.Accepts(bytes.Length) && CacheEntry.TryReadProp(bytes, Now(), out var prop)
                ? prop with { Stamp = stamp, Source = local is not null ? PropSource.Local : Store is MemoryInertiaCacheStore ? PropSource.Memory : PropSource.Store } : null;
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
            if (!prop.Caching!.AllowLocal || layer.TryGet(prop.Caching.StoreKey, now) is null) return null;
        }

        var started = metrics.PropLookupDurationEnabled ? Stopwatch.GetTimestamp() : 0;
        var hits = new CachedProp?[props.Count];
        for (var i = 0; i < props.Count; i++)
        {
            var caching = props[i].Caching!;
            var stamp = InvalidationStamp(caching.StoreKey, caching.Tags); // before the read, as GetPropAsync takes it
            // An entry dropped since the check above is a miss, as if it had been dropped before.
            if (layer.TryGet(caching.StoreKey, now) is { } value && caching.Accepts(value.Length) && CacheEntry.TryReadProp(value, now, out var prop))
                hits[i] = prop with { Stamp = stamp, Source = PropSource.Local };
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
        ulong bypassLocal = 0;
        var bounded = false;
        for (var i = 0; i < count; i++)
        {
            var caching = props[i].Caching!;
            var slot = Array.IndexOf(keys, caching.StoreKey, 0, distinct);
            if (slot < 0) keys[slot = distinct++] = caching.StoreKey;
            slots[i] = slot;
            if (!caching.AllowLocal) bypassLocal |= 1UL << slot;
            bounded |= caching is PropCaching.Recipe { MaxBytes: not null };
            stamps[i] = InvalidationStamp(caching.StoreKey, caching.Tags);
        }

        var hits = new CachedProp?[count];
        var started = metrics.PropLookupDurationEnabled ? Stopwatch.GetTimestamp() : 0;
        var values = new ReadOnlyMemory<byte>?[distinct];
        var generation = Local?.Generation ?? 0;
        var missing = distinct;
        ulong localSlots = 0;
        if (Local is { } layer)
        {
            var now = Now();
            for (var k = 0; k < distinct; k++)
            {
                if ((bypassLocal & (1UL << k)) == 0 && layer.TryGet(keys[k], now) is { } copy)
                {
                    values[k] = copy;
                    localSlots |= 1UL << k;
                    missing--;
                }
            }
        }

        ulong failed = 0;
        if (missing > 0 && BackingOff()) failed = ~localSlots;
        else if (missing > 0)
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

            try
            {
                ReadOnlyMemory<byte>?[] answers;
                if (bounded && Store is ILimitedPropReads { Enabled: true } limited)
                {
                    // Decode once up to the largest limit per key. Each consumer still enforces its own limit below.
                    var limits = new int[rest.Length];
                    for (var i = 0; i < count; i++)
                    {
                        var index = positions is null ? slots[i] : Array.IndexOf(positions, slots[i]);
                        if (index >= 0) limits[index] = Math.Max(limits[index], (props[i].Caching as PropCaching.Recipe)?.MaxBytes ?? int.MaxValue);
                    }
                    answers = (await limited.ReadLimitedAsync(rest, limits, cancellationToken)).Values;
                }
                else if (_reads is not null)
                {
                    var ids = new ReadKey[rest.Length];
                    for (var r = 0; r < rest.Length; r++)
                    {
                        var index = Array.IndexOf(slots, positions?[r] ?? r);
                        ids[r] = ReadIdentity(rest[r], stamps[index], generation);
                    }
                    var results = await _reads.ReadAsync(Store, ids, cancellationToken, Fenced);
                    answers = new ReadOnlyMemory<byte>?[results.Length];
                    for (var r = 0; r < results.Length; r++)
                    {
                        if (results[r].Failure is { } error)
                        {
                            failed |= 1UL << (positions?[r] ?? r);
                            LogStoreFailure(error, "read", rest[r]);
                        }
                        else if ((answers[r] = results[r].Value) is null && results[r].Fence is { } fence) RecordMiss(rest[r], fence);
                    }
                }
                else if (Fenced is { } fenced)
                {
                    var fencedRead = await fenced.GetFencedAsync(rest, cancellationToken);
                    answers = fencedRead.Values;
                    if (fencedRead.Fence is { } fence)
                    {
                        for (var r = 0; r < rest.Length; r++)
                            if (answers[r] is null) RecordMiss(rest[r], fence);
                    }
                }
                else if (rest.Length == 1)
                {
                    var one = await Store.GetAsync(rest[0], cancellationToken);
                    answers = [one is null ? (ReadOnlyMemory<byte>?)null : one];
                }
                else answers = await store.GetManyAsync(rest, cancellationToken);
                if (failed == 0) StoreHealthy();
                var read = new bool[distinct]; // Only store hits are eligible for the local layer.
                for (var r = 0; r < rest.Length; r++)
                {
                    if (answers[r] is not { } answer) continue;
                    var k = positions?[r] ?? r;
                    values[k] = answer;
                    read[k] = true;
                }

                Offer(read);
            }
            catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
            {
                failed = ~localSlots;
                LogStoreFailure(ex, "read", rest[0]);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var at = Now();
        // Re-probe the current generation: even without an invalidation, MaxAge can elapse during the store read.
        if (missing > 0 && localSlots != 0)
        {
            for (var k = 0; k < distinct; k++)
            {
                if ((localSlots & (1UL << k)) != 0)
                    values[k] = Local!.TryGet(keys[k], at) is { } current ? current : null;
            }
        }
        for (var i = 0; i < count; i++)
        {
            if ((failed & (1UL << slots[i])) != 0)
            {
                if (FirstOf(props, i, keys[slots[i]])) metrics.RecordPropLookup("error", started, mount);
                continue;
            }
            if (values[slots[i]] is { } value && props[i].Caching!.Accepts(value.Length) && CacheEntry.TryReadProp(value, at, out var prop))
                hits[i] = prop with { Stamp = stamps[i], Source = (localSlots & (1UL << slots[i])) != 0 ? PropSource.Local : PropSource.Store };
            if (FirstOf(props, i, props[i].Caching!.StoreKey))
                metrics.RecordPropLookup(hits[i] is { } cached ? cached.IsStale ? "stale" : "fresh" : "miss", started, mount);
        }
        return hits;

        void Offer(bool[] read)
        {
            if (Local is not { } layer) return;
            var now = Now();
            for (var i = 0; i < count; i++)
            {
                var slot = slots[i];
                if (!read[slot] || (bypassLocal & (1UL << slot)) != 0) continue;
                var caching = props[i].Caching!;
                if (!caching.Accepts(values[slot]!.Value.Length)) continue;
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

    internal bool SupportsCombinedReads => _reads is null && Store is ICombinedCacheReads
        && Store is not ICacheCoordinationValidator { SupportsCoordination: false };

    internal async ValueTask<(CachedRender? Render, InertiaCacheObservation? Observation)> ReadRenderAsync(
        InertiaCacheKey key, bool refresh, CancellationToken token)
    {
        var stamp = InvalidationStamp(key, SsrTags);
        var generation = Local?.Generation ?? 0;
        if (!refresh && Local?.TryGet(key, Now()) is { } hit && CacheEntry.TryReadRender(hit, Now(), out var cached))
            return (cached with { Stamp = stamp }, null);
        if (BackingOff()) return (null, FailedObservation);
        try
        {
            var (entry, observation) = await ((ICombinedCacheReads)Store).ReadRenderAsync(key, refresh, token);
            token.ThrowIfCancellationRequested();
            StoreHealthy();
            // A refresh needs the exact version that produced its value. Initialize a missing fence and
            // repeat the read in the original order; observing after a stale read could replace newer bytes.
            if (refresh && observation is null)
            {
                var before = await ObserveAsync(key, token);
                return (await GetRenderAsync(key, token), before);
            }
            if (entry is not { } bytes || !CacheEntry.TryReadRender(bytes, Now(), out var render)) return (null, observation);
            Local?.Offer(key, SsrTags, bytes, generation, Now());
            return (render with { Stamp = stamp }, observation);
        }
        catch (Exception ex) when (!IsCancellation(ex, token))
        {
            LogStoreFailure(ex, "read-render", key);
            return (null, FailedObservation);
        }
    }

    public async ValueTask<CachedRender?> GetRenderAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        var stamp = InvalidationStamp(key, SsrTags);
        var value = await GetAsync(key, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return value is { } bytes && CacheEntry.TryReadRender(bytes, Now(), out var render) ? render with { Stamp = stamp } : null;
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
        Interlocked.Increment(ref _mutating[Slot(key)]);
        InvalidateClaims(key, null);
        return StoresUnderWayAsync(key, null);
    }

    /// <summary>As <see cref="BeginMutationAsync(InertiaCacheKey)"/>, for every entry that is loaded with <paramref name="tag"/>.</summary>
    public ValueTask BeginMutationAsync(string tag)
    {
        Interlocked.Increment(ref _mutating[Slot(tag, 0)]);
        InvalidateClaims(null, tag);
        return StoresUnderWayAsync(default, tag);
    }

    internal void EndMutation(InertiaCacheKey key)
    {
        if (Local is not null) Local.InvalidateKey(key);
        else InvalidateClaims(key, null);
        Interlocked.Decrement(ref _mutating[Slot(key)]);
    }

    internal void EndMutation(string tag)
    {
        if (Local is not null) Local.InvalidateTag(tag);
        else InvalidateClaims(null, tag);
        Interlocked.Decrement(ref _mutating[Slot(tag, 0)]);
    }

    private bool Mutating(InertiaCacheKey key, string[] tags)
    {
        if (Volatile.Read(ref _mutating[Slot(key)]) != 0) return true;
        foreach (var tag in tags)
            if (Volatile.Read(ref _mutating[Slot(tag, 0)]) != 0) return true;
        return false;
    }

    private void InvalidateClaims(InertiaCacheKey? key, string? tag)
    {
        if (key is { } single)
        {
            Interlocked.Increment(ref _invalidations[Slot(single)]);
            _filling?.TryRemove(single, out _);
            if (_refreshing?.TryRemove(single, out _) == true) Interlocked.Decrement(ref _refreshCount);
            return;
        }

        if (tag is null)
        {
            Interlocked.Increment(ref _invalidations[Slot(InertiaCacheTags.Props, 0)]);
            Interlocked.Increment(ref _invalidations[Slot(InertiaCacheTags.Ssr, 0)]);
        }
        else Interlocked.Increment(ref _invalidations[Slot(tag, 0)]);
        if (_filling is { } fills)
            foreach (var fill in fills)
                if (tag is null || Array.IndexOf(fill.Value.Tags, tag) >= 0) fills.TryRemove(fill);
        if (_refreshing is { } refreshes)
            foreach (var refresh in refreshes)
                if (tag is null || (refresh.Value.Tags is { } tags ? Array.IndexOf(tags, tag) >= 0 :
                    (refresh.Key.Kind == InertiaCacheEntryKind.Ssr) == (tag == InertiaCacheTags.Ssr)))
                    EndRefresh(refresh.Key, refresh.Value.Claim);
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
    public async ValueTask<bool> SetAsync(InertiaCacheKey key, byte[] value, TimeSpan expiration, string[] tags, CancellationToken cancellationToken, long? stamp = null, bool ifAbsent = false,
        InertiaCacheLease? lease = null, InertiaCacheObservation? observed = null)
    {
        // Registered before the stamp check: a mutation that increments the stamp afterwards waits for this store (see BeginMutationAsync).
        var storing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Storing.TryAdd(storing, (key, tags));
        var outcome = "rejected";
        _storeMetrics?.Store(key.Kind, "store", "attempt");
        try
        {
            if (Mutating(key, tags) || (stamp is { } before && before != InvalidationStamp(key, tags)) || cancellationToken.IsCancellationRequested) return false;
            if (observed == FailedObservation) return false;
            if (Store is not MemoryInertiaCacheStore && BackingOff())
            {
                // As if the store had failed again, without waiting for it to.
                outcome = "error";
                return lease is null && observed is null && Current();
            }
            if (lease is not null || observed is not null)
            {
                if (ifAbsent && observed?.Version is not null) return false;
                var published = await Coordinated.TryPublishAsync(key, value, new(expiration, tags), observed, lease, cancellationToken);
                StoreHealthy();
                if (!published) return false;
            }
            else if (ifAbsent)
            {
                var added = await ((IInertiaAddStore)Store).AddAsync(key, value, new InertiaCacheEntryOptions(expiration, tags), cancellationToken);
                StoreHealthy();
                if (!added) return false;
            }
            else
            {
                await Store.SetAsync(key, value, new InertiaCacheEntryOptions(expiration, tags), cancellationToken);
                StoreHealthy();
            }
            outcome = lease is not null || observed is not null || ifAbsent ? "admitted" : "unconfirmed";
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "store", key);
            outcome = "error";
            if (lease is not null || observed is not null) return false;
        }
        finally
        {
            Local?.Drop(key); // this instance wrote it: the next read takes the stored value
            MarkWritten(key); // before a fill's claim ends: whoever claims the key next reads it
            Storing.TryRemove(storing, out _);
            storing.SetResult();
            _storeMetrics?.Store(key.Kind, "store", outcome, value.Length);
        }

        return Current();

        bool Current() => stamp is not { } loaded || loaded == InvalidationStamp(key, tags);
    }

    /// <summary>Whether a refresh of the entry is in flight.</summary>
    public bool IsRefreshing(InertiaCacheKey key) => Volatile.Read(ref _refreshCount) != 0 && Refreshing.ContainsKey(key);

    /// <summary>Claims the refresh of a stale entry; false while another request's refresh of it is in flight.</summary>
    public bool TryBeginRefresh(InertiaCacheKey key, out long claim, string[]? tags = null)
    {
        claim = Interlocked.Increment(ref _refreshClaims);
        if (!Refreshing.TryAdd(key, (claim, tags)))
        {
            return false;
        }

        Interlocked.Increment(ref _refreshCount);
        return true;
    }

    /// <summary>Releases a refresh claim; a refresh that timed out and was replaced by a newer one leaves the newer claim alone.</summary>
    public void EndRefresh(InertiaCacheKey key, long claim)
    {
        if (Refreshing.TryGetValue(key, out var current) && current.Claim == claim &&
            Refreshing.TryRemove(new KeyValuePair<InertiaCacheKey, (long, string[]?)>(key, current)))
        {
            Interlocked.Decrement(ref _refreshCount);
        }
    }

    public void LogRefreshFailure(Exception exception, string what) => LogRefreshFailed(_logger, exception, what);

    private long Now() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private async ValueTask<ReadOnlyMemory<byte>?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        try
        {
            if (Store is MemoryInertiaCacheStore memory && Local is null)
            {
                var immediate = memory.Get(key);
                return immediate is null ? null : immediate.AsMemory();
            }
            if (Local?.TryGet(key, Now()) is { } hit) return hit;
            if (BackingOff()) return null;
            var value = await ReadAsync(key, SsrTags, cancellationToken);
            StoreHealthy();
            return value;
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
        StoreFailed();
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
/// The cache stores a render started without waiting for them, so the stores of a page's cached props run together. The render hands
/// them to <see cref="DeferredStores"/> when it ends, or awaits them all. Pooled with its props writer.
/// </summary>
#pragma warning disable CA1001 // DrainAsync disposes or hands over the token source at the end of every render.
internal sealed class PendingStores
#pragma warning restore CA1001
{
    private readonly List<Task<bool>> _tasks = []; // whether the store was cancelled
    private long _bytes;
    private DeferredStores? _deferred;
    private CancellationTokenSource? _cancellation;
    private CancellationTokenRegistration _aborted;

    /// <summary><see cref="InertiaCaching.WriteSequence"/> when the render began, before any of its lookups.</summary>
    public long WriteSequence { get; private set; }

    private readonly Dictionary<InertiaCacheKey, CachedProp> _written = [];

    // Only the writer touches this dictionary. A sibling may have settled this key after a planned
    // miss, even when its pending write was refused, failed or lost to another instance.
    public bool TryGetSettled(InertiaCacheKey key, out CachedProp value)
    {
        if (!_written.TryGetValue(key, out value)) return false;
        // A sibling's loader did the work. Count this use as shared, not a second invocation.
        value = value with { Source = PropSource.Joined };
        return true;
    }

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

    /// <summary>
    /// Starts a render: its first <see cref="InertiaCaching.WriteSequence"/> and no values written yet. Its stores may outlive it when
    /// <paramref name="deferred"/> is set.
    /// </summary>
    public void Begin(long writeSequence, DeferredStores? deferred)
    {
        WriteSequence = writeSequence;
        _deferred = deferred;
        _written.Clear();
    }

    /// <summary>Ends a render: drops the values it wrote, so a pooled writer holds no cached payloads while idle.</summary>
    public void End()
    {
        _written.Clear();
        _deferred = null;
    }

    /// <summary>The token for a store: the render's own, or one that follows it only until the stores are handed over.</summary>
    public CancellationToken Token(CancellationToken cancellationToken)
    {
        if (_deferred is null) return cancellationToken;
        lock (_tasks)
        {
            if (_cancellation is null)
            {
                _cancellation = new();
                _aborted = CancelWith(_cancellation, cancellationToken);
            }

            return _cancellation.Token;
        }
    }

    private static CancellationTokenRegistration CancelWith(CancellationTokenSource cancellation, CancellationToken cancellationToken) =>
        cancellationToken.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), cancellation);

    public void Add(Task<bool> store, int bytes)
    {
        lock (_tasks)
        {
            _tasks.Add(store);
            _bytes += bytes;
        }
    }

    /// <summary>
    /// Hands the stores over, or awaits every store added so far, including those added while waiting, and returns whether one was
    /// cancelled: a render whose request is gone must not end as if it succeeded. The stores never fail.
    /// </summary>
    public async ValueTask<bool> DrainAsync()
    {
        var cancelled = false;
        while (true)
        {
            Task<bool>[] stores;
            long bytes;
            lock (_tasks)
            {
                if (_tasks.Count == 0) break;
                stores = [.. _tasks];
                bytes = _bytes;
                _tasks.Clear();
                _bytes = 0;
            }

            if (_deferred is { } deferred && _cancellation is { } cancellation)
            {
                var aborted = _aborted.Token;
                await _aborted.DisposeAsync(); // after this the request can no longer cancel them
                if (!cancellation.IsCancellationRequested && deferred.TryAdd(stores, bytes, cancellation))
                {
                    _cancellation = null;
                    continue;
                }

                _aborted = CancelWith(cancellation, aborted);
            }

            foreach (var store in await Task.WhenAll(stores)) cancelled |= store;
        }

        await _aborted.DisposeAsync();
        _cancellation?.Dispose();
        _cancellation = null;
        return cancelled;
    }
}

/// <summary>
/// All stores preserve these bytes: kind/version, flags, fresh-until and expiry (Unix ms, little-endian), then optional length-prefixed
/// scroll metadata and prop JSON, or length-prefixed head and render body. Versioned props imply the props tag alone or end
/// in a SHA-256 of the canonical tags. Legacy props remain readable but never local. Keep the kind byte stable: PostgreSQL
/// 1.13.8 fills replace a live row if its first byte differs. A negative metadata length makes old readers miss safely.
/// </summary>
internal static class CacheEntry
{
    private const byte PropKind = 1, RenderKind = 2;
    private const byte IsArrayFlag = 1, HasScrollFlag = 2, HasTagsFlag = 4, VersionedFlag = 8;
    private const int HeaderSize = 18, LengthSize = 4;

    // For a validated entry, including one written by another instance.
    internal static long FreshUntil(ReadOnlySpan<byte> entry) => BinaryPrimitives.ReadInt64LittleEndian(entry[2..]);

    // Length-prefixed UTF-16 code units preserve ordinal identity even for tags containing delimiters or unpaired surrogates.
    internal static void HashComponents(string[] tags, Span<byte> hash)
    {
        var length = 0;
        foreach (var tag in tags) length = checked(length + LengthSize + 2 * tag.Length);
        Span<byte> data = length <= 512 ? stackalloc byte[length] : new byte[length];
        var rest = data;
        foreach (var tag in tags)
        {
            BinaryPrimitives.WriteInt32LittleEndian(rest, tag.Length);
            rest = rest[LengthSize..];
            foreach (var c in tag)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(rest, c);
                rest = rest[2..];
            }
        }
        SHA256.HashData(data, hash);
    }

    internal static bool MatchesTags(InertiaCacheEntryKind kind, ReadOnlySpan<byte> entry, string[] tags)
    {
        if (entry.Length <= HeaderSize) return false;
        if (kind == InertiaCacheEntryKind.Ssr) return entry[0] == RenderKind && tags is [InertiaCacheTags.Ssr];
        if (entry[0] != PropKind || (entry[1] & ~(IsArrayFlag | HasTagsFlag)) != (VersionedFlag | HasScrollFlag)
            || entry.Length <= HeaderSize + LengthSize || BinaryPrimitives.ReadInt32LittleEndian(entry[HeaderSize..]) >= 0) return false;
        if ((entry[1] & HasTagsFlag) == 0) return tags is [InertiaCacheTags.Props];
        if (tags.Length < 2 || entry.Length <= HeaderSize + SHA256.HashSizeInBytes) return false;
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        HashComponents(tags, hash);
        return entry[^hash.Length..].SequenceEqual(hash);
    }

    /// <summary>Reserves the header and writes the scroll metadata of a prop entry, whose length it returns; the value's JSON goes next.</summary>
    public static int BeginProp(PooledBufferWriter buffer, ScrollMetadata? scroll)
    {
        buffer.GetSpan(HeaderSize + LengthSize);
        buffer.Advance(HeaderSize + LengthSize);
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
    public static byte[] EndProp(PooledBufferWriter buffer, ScrollMetadata? scroll, int scrollLength, long freshUntil, long expiresAt, string[] tags, out CachedProp prop)
    {
        var jsonEnd = buffer.WrittenMemory.Length;
        if (tags.Length > 1)
        {
            HashComponents(tags, buffer.GetSpan(SHA256.HashSizeInBytes));
            buffer.Advance(SHA256.HashSizeInBytes);
        }
        var entry = buffer.WrittenMemory.ToArray();
        // Complement zero too: even an entry without scroll data must be a miss to legacy readers.
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(HeaderSize), ~scrollLength);
        var jsonStart = HeaderSize + LengthSize + scrollLength;

        var isArray = jsonEnd > jsonStart && entry[jsonStart] == (byte)'[';
        var flags = VersionedFlag | HasScrollFlag | (isArray ? IsArrayFlag : 0) | (tags.Length > 1 ? HasTagsFlag : 0);
        WriteHeader(entry, PropKind, (byte)flags, freshUntil, expiresAt);
        prop = new CachedProp(entry.AsMemory(jsonStart, jsonEnd - jsonStart), isArray, scroll, IsStale: false, Source: PropSource.Loader);
        return entry;
    }

    public static bool TryReadProp(ReadOnlyMemory<byte> entry, long now, out CachedProp prop)
    {
        prop = default;
        if (!TryReadHeader(entry.Span, PropKind, now, out var flags, out var stale))
        {
            return false;
        }

        var versioned = (flags & VersionedFlag) != 0;
        if (versioned && (flags & HasScrollFlag) == 0) return false;
        if ((flags & HasTagsFlag) != 0)
        {
            if (!versioned || entry.Length <= HeaderSize + SHA256.HashSizeInBytes) return false;
            entry = entry[..^SHA256.HashSizeInBytes];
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
            if (versioned) length = ~length;
            if (length < 0 || length > entry.Length - HeaderSize - LengthSize ||
                (!(versioned && length == 0) && !TryReadScroll(entry.Span.Slice(HeaderSize + LengthSize, length), out scroll)))
            {
                return false;
            }

            jsonStart += LengthSize + length;
        }

        if (entry.Length == jsonStart)
        {
            return false;
        }

        prop = new CachedProp(entry[jsonStart..], (flags & IsArrayFlag) != 0, scroll, stale, FreshUntil: FreshUntil(entry.Span));
        return true;
    }

    internal static int RenderSize(int head, int body) => checked(HeaderSize + LengthSize + head + body);

    public static byte[] CreateRender(ReadOnlySpan<byte> head, ReadOnlySpan<byte> body, long freshUntil, long expiresAt, out CachedRender render)
    {
        var entry = new byte[RenderSize(head.Length, body.Length)];
        WriteHeader(entry, RenderKind, 0, freshUntil, expiresAt);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(HeaderSize), head.Length);
        head.CopyTo(entry.AsSpan(HeaderSize + LengthSize));
        body.CopyTo(entry.AsSpan(HeaderSize + LengthSize + head.Length));
        render = new CachedRender(entry.AsMemory(HeaderSize + LengthSize, head.Length), entry.AsMemory(HeaderSize + LengthSize + head.Length), IsStale: false);
        return entry;
    }

    public static bool TryReadRender(ReadOnlyMemory<byte> entry, long now, out CachedRender render)
    {
        render = default;
        if (!TryReadHeader(entry.Span, RenderKind, now, out _, out var stale) || entry.Length < HeaderSize + LengthSize)
        {
            return false;
        }

        var headLength = BinaryPrimitives.ReadInt32LittleEndian(entry.Span[HeaderSize..]);
        if (headLength < 0 || headLength > entry.Length - HeaderSize - LengthSize)
        {
            return false;
        }

        var bodyStart = HeaderSize + LengthSize + headLength;
        render = new CachedRender(entry.Slice(HeaderSize + LengthSize, headLength), entry[bodyStart..], stale);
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
            caching.EndMutation(storeKey);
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
            caching.EndMutation(tag);
        }

        if (tag == InertiaCacheTags.Ssr) caching.NotifySsrCleared();
        if (caching.Local is { } local) await local.PublishAsync(null, tag, cancellationToken);
    }

    public ValueTask ClearPropsAsync(CancellationToken cancellationToken = default) =>
        RemoveByTagAsync(InertiaCacheTags.Props, cancellationToken);

    public ValueTask ClearSsrAsync(CancellationToken cancellationToken = default) =>
        RemoveByTagAsync(InertiaCacheTags.Ssr, cancellationToken);

    public ValueTask SetPropAsync<T>(string key, T value, TimeSpan duration, TimeSpan? staleFor = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
        SetPropAsync(PropCaching.Create(key, duration, staleFor, tags), value, cancellationToken);

    internal async ValueTask SetPropAsync<T>(PropCaching settings, T value, CancellationToken cancellationToken)
    {
        var entry = pages.CreateCacheEntry(typeof(T), value, (value as IProvidesScrollMetadata)?.GetScrollMetadata(), settings, settings.Key, out _);
        if (!settings.Accepts(entry.Length)) throw new ArgumentException("The serialized prop exceeds the recipe's maximum entry size.", nameof(value));
        // A mutation like a removal: an older fill or refresh completing later must not overwrite this value or share its own.
        await caching.BeginMutationAsync(settings.StoreKey);
        try
        {
            await caching.Store.SetAsync(settings.StoreKey, entry, new InertiaCacheEntryOptions(settings.Expiration, settings.Tags), cancellationToken);
        }
        finally
        {
            caching.EndMutation(settings.StoreKey);
            caching.MarkWritten(settings.StoreKey); // a render that missed it meanwhile reads again before loading
        }

        if (caching.Local is { } local) await local.PublishAsync(settings.StoreKey, null, cancellationToken);
    }
}
