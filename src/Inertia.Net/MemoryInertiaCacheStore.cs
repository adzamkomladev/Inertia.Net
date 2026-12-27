using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// The default <see cref="IInertiaCacheStore"/>. Props go in the app's <see cref="IMemoryCache"/>, in a key space of their own and sized
/// by their bytes (so a cache with a <c>SizeLimit</c> accepts them), or in a private cache bounded by
/// <see cref="InertiaPropsOptions.CacheMaxBytes"/> when that is set; renders go in a private cache bounded by
/// <see cref="SsrCacheOptions.MaxBytes"/>, whose least recently used entries are evicted first. Tags are kept in an index next to the
/// entries, so removing a tag frees its entries at once; a hit never reads the index.
/// </summary>
internal sealed class MemoryInertiaCacheStore : IInertiaCacheStore, IDisposable
{
    // MemoryCache adds a relative expiration to its clock's time, which overflows past DateTimeOffset.MaxValue; longer means never.
    private static readonly TimeSpan MaxExpiration = TimeSpan.FromDays(365 * 1000);

    private readonly IMemoryCache _props;
    private readonly MemoryCache _renders;
    private readonly MemoryCache? _boundedProps;
    private readonly Capacity _propLimit, _renderLimit;
    internal bool PrivateProps => _boundedProps is not null;

    private readonly record struct Capacity(long Bytes, int? Entries, bool Overhead)
    {
        internal long Charge(InertiaCacheKey key, int length, IReadOnlyList<string> tags)
        {
            if (!Overhead) return length;
            // Estimate the entry, dictionary nodes and owned key. Plain entries have no tag index or eviction delegate.
            var cost = length + 320L + 2L * key.Value.Length;
            if (OnlyTag(tags, key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props)) return cost;
            cost += 160;
            foreach (var tag in tags) cost += 96 + 2L * tag.Length;
            return cost;
        }
    }

    private Capacity Limit(InertiaCacheKey key) => key.Kind == InertiaCacheEntryKind.Ssr ? _renderLimit : _propLimit;

    internal bool Fits(InertiaCacheKey key, int length, IReadOnlyList<string> tags)
    {
        var limit = Limit(key);
        return limit.Charge(key, length, tags) <= limit.Bytes;
    }
    private readonly PostEvictionDelegate _evicted;
    private readonly TimeProvider _time;
    private long _nextPrune; // under _lock
    private readonly Lock _lock = new();

    // tag -> key -> the value stored with the tag. The value tells an entry from a later one under the same key.
    private readonly Dictionary<string, Dictionary<InertiaCacheKey, object>> _tags = new(StringComparer.Ordinal);
    private readonly InertiaMetrics? _metrics;

    // Used for retention metrics and probation in count-capped private caches. An estimate of zero means no metrics.
    private sealed class Observed(byte[] bytes, long estimate)
    {
        internal readonly byte[] Bytes = bytes;
        internal readonly long Estimate = estimate;
        internal volatile bool Reused;
        internal bool Admitted;
    }

    public MemoryInertiaCacheStore(IMemoryCache memoryCache, IOptions<InertiaOptions> options, TimeProvider timeProvider, InertiaMetrics? metrics = null)
    {
        _metrics = metrics;
        _time = timeProvider;
        var render = options.Value.Ssr.Cache;
        var reserved = render.AdmitOnRepeat is null ? 0 : RenderAdmission.Bytes(render.MaxBytes);
        _renderLimit = new(render.MaxBytes - reserved, render.MaxEntries, render.AccountForOverhead);
        _renders = new MemoryCache(new MemoryCacheOptions { SizeLimit = _renderLimit.Bytes, Clock = new CacheClock(timeProvider) });
        _propLimit = new(long.MaxValue, null, false);
        if (options.Value.Props.CacheMaxBytes is { } maxBytes)
        {
            _propLimit = new(maxBytes, options.Value.Props.CacheMaxEntries, options.Value.Props.CacheAccountForOverhead);
            _boundedProps = new MemoryCache(new MemoryCacheOptions { SizeLimit = maxBytes, Clock = new CacheClock(timeProvider) });
        }

        _props = _boundedProps ?? memoryCache;
        _evicted = OnEvicted;
    }

    public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) => new(Get(key));

    internal byte[]? Get(InertiaCacheKey key)
    {
        if (!Cache(key).TryGetValue(CacheKey(key), out var value)) return default;
        if (value is not Observed observed) return value as byte[];
        observed.Reused = true;
        return observed.Bytes;
    }

    public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        var measuring = _metrics?.StorageEnabled == true;
        if (measuring) _metrics!.Store(key.Kind, "memory", "attempt");
        if (options.Expiration <= TimeSpan.Zero)
        {
            if (measuring) _metrics!.Store(key.Kind, "memory", "rejected", value.Length);
            return RemoveAsync(key, cancellationToken);
        }

        // The kind tag is implied by the cache the entry lives in: clearing a kind enumerates that cache, so an entry with no other tag
        // needs no index, no eviction callback and no lock.
        var tags = options.Tags;
        var limit = Limit(key);
        var cost = limit.Charge(key, value.Length, tags);
        if (cost > limit.Bytes)
        {
            if (measuring) _metrics!.Store(key.Kind, "memory", "rejected", value.Length);
            return RemoveAsync(key, cancellationToken);
        }
        var implied = key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        var plainEntry = Enumerable(key) is not null && OnlyTag(tags, implied);
        if (plainEntry && limit.Entries is null && !measuring)
        {
            using var plain = Cache(key).CreateEntry(CacheKey(key));
            plain.Value = value;
            plain.Size = cost;
            if (options.Expiration < MaxExpiration) plain.AbsoluteExpirationRelativeToNow = options.Expiration;
            return default;
        }

        // Publish the entry and its tags together; invalidation must not consume an index before publication.
        lock (_lock)
        {
            var cache = Cache(key);
            var cacheKey = CacheKey(key);
            if (limit.Entries is { } cap && cache is MemoryCache owned && owned.Count >= cap && !owned.TryGetValue(cacheKey, out _))
            {
                // Compact(0) prunes expired entries, but scans every entry: at most once a second. Reclaim a small batch only if the
                // live count still fills the cache.
                var now = _time.GetTimestamp();
                if (now >= _nextPrune)
                {
                    _nextPrune = now + _time.TimestampFrequency;
                    owned.Compact(0);
                }
                if (owned.Count >= cap) TrimProbation(owned, cap);
                if (owned.Count >= cap)
                {
                    if (measuring) _metrics!.Store(key.Kind, "memory", "rejected", value.Length);
                    return default;
                }
            }
            var estimate = measuring && _metrics!.RetentionEnabled
                ? (limit with { Overhead = true }).Charge(key, value.Length, tags) : 0;
            object stored = estimate > 0 || limit.Entries.HasValue ? new Observed(value, estimate) : value;
            using (var entry = cache.CreateEntry(cacheKey))
            {
                entry.Value = stored;
                entry.Size = cost;
                if (options.Expiration < MaxExpiration)
                {
                    entry.AbsoluteExpirationRelativeToNow = options.Expiration;
                }

                if (!plainEntry || estimate > 0) entry.RegisterPostEvictionCallback(_evicted, plainEntry ? null : tags);
            }

            // A bounded cache may refuse a write. Publish tags only for the value that was committed.
            if (plainEntry && !measuring) return default;
            var admitted = cache.TryGetValue(cacheKey, out var current) && ReferenceEquals(current, stored);
            if (measuring) _metrics!.Store(key.Kind, "memory", admitted ? "admitted" : "rejected", value.Length);
            if (admitted && stored is Observed { Estimate: > 0 } tracked)
            {
                tracked.Admitted = true;
                _metrics!.Retain(key.Kind, "memory", tracked.Estimate);
            }
            if (!plainEntry && admitted)
            {
                foreach (var tag in tags)
                {
                    if (!_tags.TryGetValue(tag, out var entries))
                    {
                        _tags[tag] = entries = [];
                    }

                    entries[key] = stored;
                }
            }
        }

        return default;
    }

    private static void TrimProbation(MemoryCache owned, int cap)
    {
        // Prefer entries that have never served a hit. Bound probes on a hot working set and fall back to normal LRU.
        var probes = Math.Max(64, cap / 32);
        // Count takes all dictionary stripes. Track removals locally and check capacity once after the batch.
        var remaining = Math.Max(1, cap / 64);
        foreach (var key in owned.Keys)
        {
            if (owned.TryGetValue(key, out var value) && value is Observed { Reused: false })
            {
                owned.Remove(key);
                if (--remaining == 0) break;
            }
            if (--probes == 0) break;
        }
        if (owned.Count >= cap) owned.Compact(Math.Min(1, Math.Max(1d / 64, 1.5 / cap)));
    }

    public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Cache(key).Remove(CacheKey(key));
        }

        return default;
    }

    public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
    {
        if (tag is InertiaCacheTags.Props or InertiaCacheTags.Ssr)
        {
            var kind = tag == InertiaCacheTags.Ssr ? InertiaCacheEntryKind.Ssr : InertiaCacheEntryKind.Prop;
            if (Enumerable(new InertiaCacheKey(kind, "")) is { } cache)
            {
                foreach (var cacheKey in cache.Keys)
                {
                    if (kind == InertiaCacheEntryKind.Ssr || cacheKey is PropKey) cache.Remove(cacheKey);
                }
            }
        }

        lock (_lock)
        {
            if (!_tags.Remove(tag, out var tagged))
            {
                return default;
            }

            foreach (var (key, value) in tagged)
            {
                // Only the entry stored with the tag: a later value under the same key may not carry it.
                var cache = Cache(key);
                var cacheKey = CacheKey(key);
                if (cache.TryGetValue(cacheKey, out var current) && ReferenceEquals(current, value))
                {
                    cache.Remove(cacheKey);
                }
            }
        }

        return default;
    }

    public void Dispose()
    {
        _renders.Dispose();
        _boundedProps?.Dispose();
    }

    // The cache a kind lives in, when its keys can be listed (the app's IMemoryCache may be another implementation).
    private MemoryCache? Enumerable(InertiaCacheKey key) => key.Kind == InertiaCacheEntryKind.Ssr ? _renders : _props as MemoryCache;

    private static bool OnlyTag(IReadOnlyList<string> tags, string implied)
    {
        foreach (var tag in tags)
        {
            if (tag != implied) return false;
        }

        return true;
    }

    private IMemoryCache Cache(InertiaCacheKey key) => key.Kind == InertiaCacheEntryKind.Ssr ? _renders : _props;

    // Renders are keyed by their hash in the private cache; props by a key no app entry can equal.
    private static object CacheKey(InertiaCacheKey key) => key.Kind == InertiaCacheEntryKind.Ssr ? key.Value : new PropKey(key.Value);

    // Runs after an entry leaves its cache (expired, removed, replaced or refused for size): drops it from its tags.
    private void OnEvicted(object key, object? value, EvictionReason reason, object? state)
    {
        var name = key is PropKey prop ? new InertiaCacheKey(InertiaCacheEntryKind.Prop, prop.Key) : new InertiaCacheKey(InertiaCacheEntryKind.Ssr, (string)key);
        lock (_lock)
        {
            if (value is Observed { Admitted: true } tracked)
                _metrics!.Retain(name.Kind, "memory", -tracked.Estimate, !tracked.Reused);
            if (state is null) return;
            foreach (var tag in (IReadOnlyList<string>)state)
            {
                if (_tags.TryGetValue(tag, out var entries) && entries.TryGetValue(name, out var current) && ReferenceEquals(current, value))
                {
                    entries.Remove(name);
                    if (entries.Count == 0)
                    {
                        _tags.Remove(tag);
                    }
                }
            }
        }
    }

    /// <summary>A prop key in the app's memory cache: never equal to the app's own keys.</summary>
    private readonly record struct PropKey(string Key);

    // MemoryCacheOptions.Clock takes the older ISystemClock; this lets tests move the cache's time with a FakeTimeProvider.
    internal sealed class CacheClock(TimeProvider time) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }
}
