using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Inertia.Net;

/// <summary>Output caching for Inertia pages that are the same for every visitor.</summary>
public static class InertiaOutputCacheExtensions
{
    /// <summary>
    /// Caches the whole response of these Inertia pages with ASP.NET Core output caching (<c>services.AddOutputCache()</c> and
    /// <c>app.UseOutputCache()</c> after <c>app.UseInertia()</c>). On top of the default output cache rules (GET or HEAD, anonymous
    /// requests, 200 responses without <c>Set-Cookie</c>), entries vary on the Inertia request headers, so full, partial and stale-version
    /// visits never share an entry, and a request with pending flash, errors or history flags, a page that flashes, or an HTML page with
    /// a CSP nonce is never cached, nor is a response the handler marks <c>Cache-Control: private</c> or <c>no-store</c>. Entries are
    /// keyed on the exact path and query, so <c>/p/Foo</c> and <c>/p/foo</c> never share one. Use it for anonymous pages only; with antiforgery, use the lazy XSRF cookie refresh, or every GET sets
    /// a cookie and nothing is stored.
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    /// <param name="duration">How long an entry lives; null uses the output cache default (60 seconds).</param>
    /// <param name="tags">Tags to evict entries with <c>IOutputCacheStore.EvictByTagAsync</c>.</param>
    /// <remarks>A prefetch (<c>Purpose: prefetch</c>) and the visit after it share one entry, so the page renders once.</remarks>
    public static TBuilder CacheInertiaOutput<TBuilder>(this TBuilder builder, TimeSpan? duration = null, params string[] tags) where TBuilder : IEndpointConventionBuilder =>
        Cache(builder, OutputVaryHeaders, duration, tags);

    /// <summary>
    /// Like <see cref="CacheInertiaOutput{TBuilder}(TBuilder, TimeSpan?, string[])"/>, but a prefetch and a visit are stored as separate
    /// entries. Use it when the handler renders something different for a prefetch.
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    /// <param name="duration">How long an entry lives; null uses the output cache default (60 seconds).</param>
    /// <param name="tags">Tags to evict entries with <c>IOutputCacheStore.EvictByTagAsync</c>.</param>
    public static TBuilder CacheInertiaOutputPerPurpose<TBuilder>(this TBuilder builder, TimeSpan? duration = null, params string[] tags) where TBuilder : IEndpointConventionBuilder =>
        Cache(builder, InertiaHeaders.PageVaryHeaders, duration, tags);

    private static TBuilder Cache<TBuilder>(TBuilder builder, string[] varyHeaders, TimeSpan? duration, string[] tags) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(tags);
        return builder.CacheOutput(policy =>
        {
            policy.AddPolicy(typeof(InertiaOutputCachePolicy)).SetVaryByHeader(varyHeaders);
            if (duration is { } expire) policy.Expire(expire);
            if (tags.Length > 0) policy.Tag(tags);
        });
    }

    // Not Purpose: only stateless 200 pages are stored, and a prefetch of one renders the same bytes as the visit (it only skips loading
    // state, and a visit with state never reads the cache), so the visit after a prefetch reuses its entry. Responses still vary on it.
    private static readonly string[] OutputVaryHeaders = [.. InertiaHeaders.PageVaryHeaders.Where(h => h != InertiaHeaders.Purpose)];
}

/// <summary>Keeps responses that carry per-visitor Inertia state out of the output cache.</summary>
internal sealed class InertiaOutputCachePolicy : IOutputCachePolicy
{

    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var writer = InertiaMountServices.PageWriter(context.HttpContext);
        // Pending flash or errors were loaded for (or set by middleware before) this visit: it must render them, not a cached page (and must not store one).
        if (context.HttpContext.Features.Get<InertiaFeature>() is { StateLoaded: true } or { HasState: true })
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "pending-state", writer.Options.Mount);
        }

        // After a deploy, the full reload that follows a 409 sends no version header: keyed on the server's version, it gets fresh HTML.
        if (writer is not null)
            context.CacheVaryByRules.VaryByValues["inertia-version"] = writer.Version(context.HttpContext);

        // The default key ignores path case and the order of repeated query values, but page.url echoes both: key on them exactly.
        var request = context.HttpContext.Request;
        context.CacheVaryByRules.VaryByValues["inertia-url"] = request.PathBase.Value + request.Path.Value + request.QueryString.Value;

        // A stored entry's bytes never change while it lives, so a random tag per rendered response is enough: a browser revalidating its
        // copy (Inertia's fetches go through its HTTP cache) gets a 304 from the output cache instead of the body. Set before the handler
        // runs, as the entry keeps the headers of the body's first write; a hit replaces it with the entry's own.
        if (context.AllowCacheStorage && !context.HttpContext.Response.Headers.ContainsKey(HeaderNames.ETag))
        {
            context.HttpContext.Response.Headers.ETag = string.Create(20, 0, static (chars, _) =>
            {
                // A weak validator, not a secret: a guessed tag only gets a 304 for the copy it names.
                Span<byte> bytes = stackalloc byte[8];
                Random.Shared.NextBytes(bytes);
                "W/\"".CopyTo(chars);
                Convert.TryToHexStringLower(bytes, chars[3..], out _);
                chars[^1] = '"';
            });
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var http = context.HttpContext;
        var feature = http.Features.Get<InertiaFeature>();
        InertiaPageWriter? writer = null;
        var htmlWithNonce = string.IsNullOrEmpty(http.Request.Headers[InertiaHeaders.Inertia])
            && (writer = InertiaMountServices.PageWriter(http))?.Options.CspNonce is not null;
        // A handler that marks its response private or no-store has said it is not for every visitor.
        var personal = CacheControlHeaderValue.TryParse(http.Response.Headers.CacheControl.ToString(), out var cacheControl)
            && (cacheControl.NoStore || cacheControl.Private);
        // The page writer's own rule: the per-request flag, else the global EncryptHistory option.
        var encrypted = feature?.HistoryEncrypted ?? (writer ??= InertiaMountServices.PageWriter(http))?.Options.EncryptHistory ?? false;
        var reason = feature is { HasState: true } ? "response-state"
            : encrypted ? "history-encryption"
            : htmlWithNonce ? "csp-nonce"
            : personal ? "cache-control" : null;
        if (reason is not null)
        {
            context.AllowCacheStorage = false;
            writer ??= InertiaMountServices.PageWriter(http);
            writer?.Metrics.RecordOutputCacheBypass("store", reason, writer.Options.Mount);
        }

        return ValueTask.CompletedTask;
    }
}
