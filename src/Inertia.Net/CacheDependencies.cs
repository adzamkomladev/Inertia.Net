using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inertia.Net;

/// <summary>Invalidates a configured group after a successful application data commit.</summary>
public interface IInertiaCacheDependencies
{
    /// <summary>
    /// Fences public output, expires props by tag, evicts tagged output and queues the configured URLs.
    /// Returns failed steps and their causes. Retrying the group is safe. Queue admission does not guarantee render success.
    /// </summary>
    ValueTask<IReadOnlyDictionary<string, Exception>> InvalidateAsync(string tag, CancellationToken cancellationToken = default);
}

/// <summary>Coordinates prop tags, public output variants and optional rewarm paths.</summary>
public static class InertiaCacheDependencyExtensions
{
    /// <summary>Registers a bounded dependency group. Use the same tag on cached props and on public output endpoints.</summary>
    public static IServiceCollection AddInertiaCacheDependency(this IServiceCollection services, string tag, params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(tag);
        ArgumentNullException.ThrowIfNull(paths);
        if (tag is InertiaCacheTags.Props or InertiaCacheTags.Ssr) throw new ArgumentException("Use an application tag.", nameof(tag));
        if (paths.Any(path => !SsrPrewarmer.IsPath(path))) throw new ArgumentException("Use app-relative URLs without fragments.", nameof(paths));
        services.AddSingleton(new CacheDependency(tag, paths.Distinct(StringComparer.Ordinal).ToArray()));
        services.TryAddSingleton<CacheDependencies>();
        services.TryAddSingleton<IInertiaCacheDependencies>(sp => sp.GetRequiredService<CacheDependencies>());
        return services;
    }

    /// <summary>Binds every plain or compressed Inertia output variant on this endpoint to a registered group.</summary>
    public static TBuilder WithInertiaCacheDependency<TBuilder>(this TBuilder builder, string tag) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(tag);
        return builder.WithMetadata(new CacheDependencyTag(tag));
    }
}

internal sealed record CacheDependencyTag(string Tag);

internal sealed class CacheDependency(string tag, string[] paths)
{
    public string Tag => tag;
    public string[] Paths => paths;
    // Fixed per group: the output vary key, hashed once instead of on every lookup.
    public string VaryKey { get; } = "inertia-group-" + InertiaCaching.Identity(tag);
    public string Generation = Guid.NewGuid().ToString("N");
    public int Queued;
}

internal sealed class CacheDependencies(IEnumerable<CacheDependency> groups, IInertiaCache cache, InertiaCaching caching,
    IOutputCacheStore output, InertiaRefreshQueue queue, IServiceProvider services, InertiaMetrics metrics) : IInertiaCacheDependencies
{
    private readonly Dictionary<string, CacheDependency> _groups = groups.ToDictionary(g => g.Tag, StringComparer.Ordinal);

    private CacheDependency Group(string tag) => _groups.TryGetValue(tag, out var group) ? group
        : throw new InvalidOperationException($"Register '{tag}' using AddInertiaCacheDependency.");

    private ValueTask<string> GenerationAsync(CacheDependency group, bool advance, CancellationToken token)
    {
        if (caching.Store is IInertiaCoordinatedCacheStore shared) return shared.GenerationAsync(group.Tag, advance, token);
        if (advance) Volatile.Write(ref group.Generation, Guid.NewGuid().ToString("N"));
        return new(Volatile.Read(ref group.Generation));
    }

    internal async ValueTask VaryAsync(OutputCacheContext context, IReadOnlyList<CacheDependencyTag> tags, CancellationToken token)
    {
        using var stage = metrics.MeasureCache("dependencies", caching.Store, tags.Count);
        string[]? names = null;
        string?[]? generations = null;
        if (tags.Count > 1 && caching.Store is ICombinedCacheReads batch)
        {
            names = tags.Select(t => Group(t.Tag).Tag).Distinct(StringComparer.Ordinal).ToArray();
            try
            {
                if (names.Length > 1)
                {
                    generations = await batch.GenerationsAsync(names, token);
                    if (generations is null) metrics.BatchFallback(batch.StoreName, "unsupported");
                    else if (Array.IndexOf(generations, null) >= 0)
                    {
                        metrics.BatchFallback(batch.StoreName, "initialize");
                        for (var i = 0; i < names.Length; i++)
                            if (generations[i] is null) await GenerationAsync(Group(names[i]), false, token);
                        generations = await batch.GenerationsAsync(names, token);
                    }
                }
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                metrics.BatchFallback(batch.StoreName, "error");
                context.AllowCacheLookup = context.AllowCacheStorage = false;
                return;
            }
        }
        for (var i = 0; i < (names?.Length ?? tags.Count); i++)
        {
            var group = Group(names?[i] ?? tags[i].Tag);
            context.Tags.Add(group.Tag);
            try
            {
                var generation = generations?[i] ?? await GenerationAsync(group, false, token);
                // The output lookup already read the shared fence. Repair a dropped backplane notification before
                // the handler can use an old prop to populate the new output generation.
                if (caching.Store is IInertiaCoordinatedCacheStore && caching.Local is { } local &&
                    !string.Equals(Volatile.Read(ref group.Generation), generation, StringComparison.Ordinal))
                {
                    local.InvalidateTag(group.Tag);
                    Volatile.Write(ref group.Generation, generation);
                }
                context.CacheVaryByRules.VaryByValues[group.VaryKey] = generation;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                context.AllowCacheLookup = context.AllowCacheStorage = false;
                return;
            }
        }
    }

    public async ValueTask<IReadOnlyDictionary<string, Exception>> InvalidateAsync(string tag, CancellationToken cancellationToken = default)
    {
        var group = Group(tag);
        Dictionary<string, Exception> failures = new(StringComparer.Ordinal);
        try { await GenerationAsync(group, true, cancellationToken); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { failures.Add("fence", ex); }
        try { await cache.RemoveByTagAsync(tag, cancellationToken); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { failures.Add("props", ex); }
        // Retire responses that started while the old props could still be read.
        try { await GenerationAsync(group, true, cancellationToken); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { failures.Add("publication", ex); }
        try { await output.EvictByTagAsync(tag, cancellationToken); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) { failures.Add("output", ex); }
        if (group.Paths.Length == 0 || failures.ContainsKey("props") || Interlocked.Exchange(ref group.Queued, 1) != 0) return failures;

        var started = false;
        var rejected = false;
        queue.Enqueue(new RefreshWork(token =>
        {
            started = true;
            Volatile.Write(ref group.Queued, 0);
            return services.GetRequiredService<IInertiaSsrPrewarmer>().WarmAsync(group.Paths, token);
        }, () =>
        {
            if (started) return;
            Volatile.Write(ref group.Queued, 0);
            rejected = true;
        }, "ssr"));
        if (rejected) failures.Add("rewarm", new InvalidOperationException("The refresh queue is full."));
        return failures;
    }
}
