namespace Inertia.Net;

/// <summary>Reusable cache identity and policy. Include every dependency (tenant, permission scope, locale, query, cursor and revision) in the key.</summary>
public sealed class InertiaPropCache
{
    /// <summary>Defines one prop entry. The optional maximum counts encoded bytes including headers, scroll metadata and tag digest.</summary>
    public InertiaPropCache(string key, TimeSpan duration, TimeSpan? staleFor = null, IEnumerable<string>? tags = null,
        int? maxBytes = null, bool useLocalCache = true)
    {
        if (maxBytes is <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        Settings = new PropCaching.Recipe(key, duration, staleFor, tags, maxBytes, useLocalCache);
    }

    internal PropCaching.Recipe Settings { get; }

    /// <summary>The key used by the store and by invalidation.</summary>
    public string Key => Settings.Key;

    /// <summary>Hashes ordered, length-prefixed components. Empty components are distinct from omitted ones.</summary>
    public static string ScopedKey(params string[] components)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentOutOfRangeException.ThrowIfZero(components.Length);
        foreach (var part in components) ArgumentNullException.ThrowIfNull(part);
        Span<byte> digest = stackalloc byte[32];
        CacheEntry.HashComponents(components, digest);
        return "scope:" + Convert.ToHexString(digest);
    }
}

internal partial class PropCaching
{
    internal sealed class Recipe : PropCaching
    {
        public Recipe(string key, TimeSpan duration, TimeSpan? staleFor, IEnumerable<string>? tags, int? maxBytes, bool useLocalCache)
            : base(key, duration)
        {
            StaleFor = staleFor ?? TimeSpan.Zero;
            ArgumentOutOfRangeException.ThrowIfLessThan(StaleFor, TimeSpan.Zero, nameof(staleFor));
            Tags = tags is null ? DefaultTags : InertiaCaching.WithTag(tags, InertiaCacheTags.Props);
            MaxBytes = maxBytes;
            UseLocalCache = useLocalCache;
        }

        public override TimeSpan StaleFor { get; }
        public override string[] Tags { get; }
        internal int? MaxBytes { get; }
        internal bool UseLocalCache { get; }
    }

    internal sealed class Factory(Func<InertiaPropCache> create) : PropCaching("unresolved", TimeSpan.FromTicks(1))
    {
        public Recipe Resolve() => create().Settings;
    }

    internal bool Accepts(int length) => this is not Recipe { MaxBytes: { } limit } || length <= limit;
    internal bool AllowLocal => this is not Recipe { UseLocalCache: false };
}

public abstract partial class InertiaProp
{
    /// <summary>Use the key, lifetime, tags and admission policy of a reusable recipe.</summary>
    public InertiaProp Cache(InertiaPropCache recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return SetCaching(recipe.Settings);
    }

    /// <summary>Resolve the cache identity only if included, once per prop and render, before starting its read.</summary>
    public InertiaProp Cache(Func<InertiaPropCache> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return SetCaching(new PropCaching.Factory(factory));
    }

    private InertiaProp SetCaching(PropCaching caching)
    {
        if (Refresh is { } refresh) PropRefreshSettings.Validate(caching, refresh.BeforeExpiry, refresh.Validation?.Tags);
        Caching = caching;
        return this;
    }

    // The same prop, cached under the tags of the tables its loader is known to read.
    internal InertiaProp WithTableTags()
    {
        if (Tables is not { } tables) return this;
        var copy = (InertiaProp)MemberwiseClone();
        copy.Caching = tables.Tag(Caching!);
        return copy;
    }

    internal InertiaProp WithoutReuse()
    {
        var copy = (InertiaProp)MemberwiseClone();
        copy.Caching = null;
        copy.IsOnce = false;
        return copy;
    }

    internal InertiaProp WithResolvedCache(PropCaching.Factory factory)
    {
        var copy = (InertiaProp)MemberwiseClone();
        return copy.SetCaching(factory.Resolve());
    }
}

/// <summary>Use the same cache recipe for invalidation, prewarming and replacement as for page rendering.</summary>
public static class InertiaPropCacheExtensions
{
    /// <summary>Remove this recipe's key.</summary>
    public static ValueTask RemovePropAsync(this IInertiaCache cache, InertiaPropCache recipe, CancellationToken cancellationToken = default) =>
        cache.RemovePropAsync(recipe.Key, cancellationToken);

    /// <summary>Prewarm or replace the entry. Throws if the encoded entry exceeds the recipe's limit.</summary>
    public static ValueTask SetPropAsync<T>(this IInertiaCache cache, InertiaPropCache recipe, T value, CancellationToken cancellationToken = default)
    {
        var settings = recipe.Settings;
        if (cache is InertiaCache adapter) return adapter.SetPropAsync(settings, value, cancellationToken);
        if (settings.MaxBytes.HasValue) throw new NotSupportedException("A custom cache service must enforce the recipe's size limit.");
        return cache.SetPropAsync(settings.Key, value, settings.Duration, settings.StaleFor, settings.Tags, cancellationToken);
    }
}

internal sealed partial class PropsWriter
{
    private Dictionary<InertiaProp, InertiaProp>? _resolvedKeys;

    internal bool Sensitive { get; set; }

    // Keep the planner and writer on the same instance, without mutating shared props or evaluating key factories.
    private InertiaProp ForSensitivePage(InertiaProp prop)
    {
        if (prop.Caching is null && !prop.IsOnce) return prop;
        _resolvedKeys ??= new(ReferenceEqualityComparer.Instance);
        if (!_resolvedKeys.TryGetValue(prop, out var copy)) _resolvedKeys.Add(prop, copy = prop.WithoutReuse());
        return copy;
    }

    private InertiaProp ResolveKey(InertiaProp prop)
    {
        if (Sensitive) return ForSensitivePage(prop);
        if (prop.Caching is not PropCaching.Factory && prop.Tables is null) return prop;
        _resolvedKeys ??= new(ReferenceEqualityComparer.Instance);
        if (!_resolvedKeys.TryGetValue(prop, out var copy))
        {
            copy = prop.Caching is PropCaching.Factory factory ? prop.WithResolvedCache(factory) : prop;
            _resolvedKeys.Add(prop, copy = copy.WithTableTags());
        }

        return copy;
    }
}
