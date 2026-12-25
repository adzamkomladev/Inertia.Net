namespace Inertia.Net;

/// <summary>
/// The tables read so far by the loaders of one <c>TrackTables()</c> call in the app's code. A cached value carries a tag per table, so a write
/// to one of them removes it; a value is stored only when its load read no table that was unknown before it started, because a write during
/// that load would otherwise have been missed.
/// </summary>
internal sealed class TableReads
{
    /// <summary>The loader running in this flow; the Entity Framework Core interceptor adds the tables of its queries.</summary>
    internal static readonly AsyncLocal<TableReads?> Current = new();

    private readonly Lock _lock = new();
    private volatile string[] _tags = [];

    /// <summary>One warning per call site: its loader has read no tracked table.</summary>
    internal int Warned;

    public bool Any => _tags.Length > 0;

    public void Add(IEnumerable<string> tags)
    {
        foreach (var tag in tags)
        {
            if (Array.IndexOf(_tags, tag) >= 0) continue;
            lock (_lock)
            {
                // Sorted: an entry records its tags in order, and app instances can meet the tables in another one.
                if (Array.IndexOf(_tags, tag) < 0) _tags = [.. _tags.Append(tag).Order(StringComparer.Ordinal)];
            }
        }
    }

    /// <summary>The settings with a tag for each known table. While none is known, a copy in the local cache could not be removed by its tag.</summary>
    public PropCaching Tag(PropCaching caching)
    {
        var tags = _tags;
        var recipe = caching as PropCaching.Recipe;
        return new PropCaching.Recipe(caching.Key, caching.Duration, caching.StaleFor, caching.Tags.Where(t => t != InertiaCacheTags.Props).Concat(tags),
            recipe?.MaxBytes, useLocalCache: tags.Length > 0 && caching.AllowLocal);
    }

    /// <summary>Whether every table known now was known when <paramref name="caching"/> was made, before the load.</summary>
    public bool Covers(PropCaching caching)
    {
        var tags = _tags;
        return tags.Length > 0 && Array.TrueForAll(tags, tag => Array.IndexOf(caching.Tags, tag) >= 0);
    }
}
