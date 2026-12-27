using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Inertia.Net;

/// <summary>Output caching for Inertia pages that are the same for every visitor.</summary>
public static class InertiaOutputCacheExtensions
{
    /// <summary>
    /// Caches the whole response of these Inertia pages with ASP.NET Core output caching (<c>services.AddOutputCache()</c> and
    /// <c>app.UseOutputCache()</c> after <c>app.UseInertia()</c> and authentication). On top of the default output cache rules (GET or HEAD, anonymous
    /// requests, 200 responses without <c>Set-Cookie</c>), a request with any authenticated identity is never looked up or stored, and entries vary on the Inertia request headers, so full, partial and stale-version
    /// visits never share an entry, and a request with pending flash, errors or history flags, a page that flashes, or an HTML page with
    /// a CSP nonce is never cached, nor is a response the handler marks <c>Cache-Control: private</c> or <c>no-store</c>.
    /// A wildcard or an unkeyed application header in <c>Vary</c> prevents storage. Entries are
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

    /// <summary>
    /// Caches the negotiated representation of an anonymous public Inertia page. On this branch call
    /// <c>UseInertia()</c>, <c>UseOutputCache()</c>, then <c>UseResponseCompression()</c>, in that order.
    /// Use only for pages identical for all anonymous visitors. Requests with cookies or ranges bypass caching.
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    /// <param name="duration">The lifetime of each representation, or null for the output cache default.</param>
    /// <param name="varyByPurpose">Keep prefetch and ordinary visits separate if their responses differ.</param>
    /// <param name="tags">Tags shared by all representations for eviction.</param>
    public static TBuilder CacheCompressedInertiaOutput<TBuilder>(this TBuilder builder, TimeSpan? duration = null, bool varyByPurpose = false, params string[] tags)
        where TBuilder : IEndpointConventionBuilder =>
        Cache(builder, varyByPurpose ? InertiaHeaders.PageVaryHeaders : OutputVaryHeaders, duration, tags, compressed: true);

    private static TBuilder Cache<TBuilder>(TBuilder builder, string[] varyHeaders, TimeSpan? duration, string[] tags, bool compressed = false) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(tags);
        return builder.CacheOutput(policy =>
        {
            policy.AddPolicy(typeof(InertiaOutputCachePolicy)).SetVaryByHeader(varyHeaders);
            if (compressed) policy.AddPolicy(typeof(CompressedInertiaOutputPolicy));
            if (duration is { } expire) policy.Expire(expire);
            if (tags.Length > 0) policy.Tag(tags);
        });
    }

    // Not Purpose: only stateless 200 pages are stored, and a prefetch of one renders the same bytes as the visit (it only skips loading
    // state, and a visit with state never reads the cache), so the visit after a prefetch reuses its entry. Responses still vary on it.
    internal static readonly string[] OutputVaryHeaders = [.. InertiaHeaders.PageVaryHeaders.Where(h => h != InertiaHeaders.Purpose)];
}

// Only the framework's negotiator has a fixed provider list. Never put a caller-supplied encoding list in the key.
internal sealed class CompressedInertiaOutputPolicy : IOutputCachePolicy
{
    internal const string EncodingKey = "inertia-encoding";

    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var http = context.HttpContext;
        var request = http.Request;
        InertiaHeaders.AppendVary(http.Response.Headers, HeaderNames.AcceptEncoding);
        if (!context.AllowCacheLookup && !context.AllowCacheStorage) return ValueTask.CompletedTask;

        var feature = http.Features.Get<InertiaFeature>();
        var options = InertiaMountServices.PageWriter(http)?.Options;
        if (!HttpMethods.IsGet(request.Method) || request.Headers.ContainsKey(HeaderNames.Range)
            || request.Headers.ContainsKey(HeaderNames.Cookie) || request.Headers.ContainsKey(HeaderNames.Authorization)
            || (feature?.HistoryEncrypted ?? options?.EncryptHistory ?? false)
            || (string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia]) && options?.CspNonce is not null)
            || http.Response.Headers.ContainsKey(HeaderNames.SetCookie)
            || http.Response.Headers.ContainsKey(HeaderNames.ContentEncoding)
            || http.Features.Get<IHttpsCompressionFeature>() is not null
            || http.RequestServices.GetService<IResponseCompressionProvider>() is not { } provider
            || provider.GetType() != typeof(ResponseCompressionProvider))
        {
            context.AllowCacheLookup = context.AllowCacheStorage = false;
            return ValueTask.CompletedTask;
        }

        var encoding = Negotiate(http, provider);
        var vary = context.CacheVaryByRules.VaryByValues;
        vary[EncodingKey] = encoding;
        vary["inertia-mount"] = feature?.Mount ?? "";
        vary["inertia-host"] = request.Host.Value ?? "";
        return ValueTask.CompletedTask;
    }

    // The negotiator's answer depends only on Accept-Encoding, the scheme and the page type (the other inputs bypass the cache above):
    // remembered for the first few header values this app's provider sees. Other values negotiate each time.
    private const int MaxNegotiations = 64;
    private readonly ConcurrentDictionary<(string AcceptEncoding, bool Https, bool Json), string> _negotiated = new();
    private IResponseCompressionProvider? _negotiator;

    private string Negotiate(HttpContext http, IResponseCompressionProvider provider)
    {
        var request = http.Request;
        var accept = request.Headers.AcceptEncoding;
        var remember = accept.Count <= 1 && !http.Response.Headers.ContainsKey(HeaderNames.ContentRange)
            && ReferenceEquals(Interlocked.CompareExchange(ref _negotiator, provider, null) ?? provider, provider);
        var key = remember ? (accept.ToString(), request.IsHttps, !string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia])) : default;
        if (remember && _negotiated.TryGetValue(key, out var known)) return known;

        var encoding = "identity";
        if (provider.CheckRequestAcceptsCompression(http))
        {
            // The result sets its MIME type after lookup. Probe with the same type and restore the caller's headers.
            var original = http.Response.ContentType;
            try
            {
                http.Response.ContentType = PageType(request);
                if (provider.ShouldCompressResponse(http))
                    encoding = provider.GetCompressionProvider(http)?.EncodingName ?? encoding;
            }
            finally
            {
                http.Response.ContentType = original;
            }
        }

        if (remember && _negotiated.Count < MaxNegotiations) _negotiated.TryAdd(key, encoding);
        return encoding;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        if (!context.AllowCacheStorage) return ValueTask.CompletedTask;
        var http = context.HttpContext;
        var headers = http.Response.Headers;
        var actual = headers.ContentEncoding.Count == 0 ? "identity" : headers.ContentEncoding.ToString();
        if (!context.CacheVaryByRules.VaryByValues.TryGetValue(EncodingKey, out var expected)
            || !string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)
            || http.Response.ContentType != PageType(http.Request)
            || headers.ContainsKey(HeaderNames.ContentRange))
        {
            context.AllowCacheStorage = false;
        }
        return ValueTask.CompletedTask;
    }

    private static string PageType(HttpRequest request) => string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia])
        ? "text/html; charset=utf-8" : "application/json; charset=utf-8";
}

/// <summary>Keeps responses that carry per-visitor Inertia state out of the output cache.</summary>
internal sealed class InertiaOutputCachePolicy : IOutputCachePolicy
{
    private const string UrlKey = "inertia-url";
    private const string UnkeyedVary = "unkeyed-vary";

    // A principal may have an anonymous primary identity and a second authenticated scheme.
    internal static bool IsAuthenticated(HttpContext http) =>
        http.User.Identities.Any(static identity => identity.IsAuthenticated);

    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var writer = InertiaMountServices.PageWriter(context.HttpContext);
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<InertiaNoStoreAttribute>() is not null)
        {
            context.AllowCacheLookup = context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "no-store", writer.Options.Mount);
            return ValueTask.CompletedTask;
        }
        // Only the in-process prewarmer sets this feature. A client can send the header too.
        if (context.HttpContext.Features.Get<InertiaPrewarmFeature>() is not null)
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "prewarm", writer.Options.Mount);
            return ValueTask.CompletedTask;
        }

        // Older ASP.NET Core versions only checked the primary identity, and only if authentication already ran.
        if (IsAuthenticated(context.HttpContext))
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "authenticated", writer.Options.Mount);
            return ValueTask.CompletedTask;
        }

        // Pending flash or errors were loaded for (or set by middleware before) this visit: it must render them, not a cached page (and must not store one).
        if (context.HttpContext.Features.Get<InertiaFeature>() is { StateLoaded: true } or { HasState: true })
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "pending-state", writer.Options.Mount);
            return ValueTask.CompletedTask;
        }

        // A reload from before a deploy echoes the client's own version: any version string would otherwise make an entry.
        if (context.HttpContext.Features.Get<InertiaFeature>()?.OldVersion is not null)
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
            writer?.Metrics.RecordOutputCacheBypass("lookup", "old-version", writer.Options.Mount);
            return ValueTask.CompletedTask;
        }

        // After a deploy, the full reload that follows a 409 sends no version header: keyed on the server's version, it gets fresh HTML.
        if (writer is not null)
            context.CacheVaryByRules.VaryByValues["inertia-version"] = writer.Version(context.HttpContext);

        // The default key ignores path case and the order of repeated query values, but page.url echoes both: key on them exactly.
        var request = context.HttpContext.Request;
        context.CacheVaryByRules.VaryByValues[UrlKey] = request.PathBase.Value + request.Path.Value + request.QueryString.Value;
#if NET11_0_OR_GREATER
        // With no Accept-Encoding, the outer compressor adds Vary in OnStarting without installing
        // IHttpsCompressionFeature. Callbacks run inside out: check the app's headers before it does.
        if (context.AllowCacheStorage && StringValues.IsNullOrEmpty(request.Headers.AcceptEncoding))
        {
            context.HttpContext.Response.OnStarting(static state =>
            {
                CheckApplicationVary((HttpContext)state);
                return Task.CompletedTask;
            }, context.HttpContext);
        }
#endif
        if (writer?.Options.Ssr.Cache.RenderRevision is { } revision)
            context.CacheVaryByRules.VaryByValues["inertia-revision"] =
                InertiaCaching.Identity(writer.Options.Mount, revision, request.Scheme, request.Host.Value);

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

        if ((context.AllowCacheStorage || context.AllowCacheLookup)
            && context.HttpContext.GetEndpoint()?.Metadata.GetOrderedMetadata<CacheDependencyTag>() is { Count: > 0 } groups)
            return context.HttpContext.RequestServices.GetRequiredService<CacheDependencies>().VaryAsync(context, groups, cancellation);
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
        var headers = http.Response.Headers;
        var control = headers.CacheControl;
        var personal = control.Count != 0 && CacheControlHeaderValue.TryParse(control.ToString(), out var cacheControl)
            && (cacheControl.NoStore || cacheControl.Private);
        // The page writer's own rule: the per-request flag, else the global EncryptHistory option.
        var encrypted = feature?.HistoryEncrypted ?? (writer ??= InertiaMountServices.PageWriter(http))?.Options.EncryptHistory ?? false;
        // An ordinary endpoint can share a pipeline with negotiated endpoints. If the compressor ran
        // inside the cache, do not store its encoded bytes under an unvaried key.
        var negotiated = context.CacheVaryByRules.VaryByValues.ContainsKey(CompressedInertiaOutputPolicy.EncodingKey);
        var unkeyedEncoding = !negotiated && headers.ContainsKey(HeaderNames.ContentEncoding)
            && http.Features.Get<IHttpsCompressionFeature>() is null;
        // Authentication can run after the lookup when UseOutputCache() comes first: check again before storing.
        var reason = http.GetEndpoint()?.Metadata.GetMetadata<InertiaNoStoreAttribute>() is not null ? "no-store"
            : IsAuthenticated(http) ? "authenticated"
            : feature is { HasState: true } ? "response-state"
            : encrypted ? "history-encryption"
            : htmlWithNonce ? "csp-nonce"
            : unkeyedEncoding ? "unkeyed-encoding"
            // An early Vary veto causes the page writer to apply the private default.
            : personal && feature?.OutputCacheBypass != UnkeyedVary ? "cache-control" : feature?.OutputCacheBypass;
        if (reason is null && context.AllowCacheStorage && !VaryCovered(context, negotiated)) reason = UnkeyedVary;
        if (reason is not null)
        {
            context.AllowCacheStorage = false;
            writer ??= InertiaMountServices.PageWriter(http);
            writer?.Metrics.RecordOutputCacheBypass("store", reason, writer.Options.Mount);
        }

        return ValueTask.CompletedTask;
    }

    // Reject unkeyed application variants before the output cache buffers the body. In particular, an
    // app-supplied Accept-Encoding must be distinguished from the one compression adds on delivery
    // (even for identity responses on .NET 11). Only the Inertia policies set inertia-url.
    internal static void CheckApplicationVary(HttpContext http)
    {
        if (http.Features.Get<IOutputCacheFeature>()?.Context is not { AllowCacheStorage: true } context) return;
        var values = context.CacheVaryByRules.VaryByValues;
        if (!values.ContainsKey(UrlKey) || VaryCovered(context, values.ContainsKey(CompressedInertiaOutputPolicy.EncodingKey), beforeWrite: true)) return;

        context.AllowCacheStorage = false;
        http.Inertia().OutputCacheBypass ??= UnkeyedVary;
    }

    // The key was fixed before rendering. Check again at storage for headers added by views or middleware.
    private static bool VaryCovered(OutputCacheContext context, bool negotiated, bool beforeWrite = false)
    {
        var keyed = context.CacheVaryByRules.HeaderNames;
        var encoding = false;
        foreach (var value in context.HttpContext.Response.Headers.Vary)
        {
            // Most pages use the writer's exact list. Check the effective key too: policies can change it.
            if (value == InertiaHeaders.PageVary && (keyed == InertiaOutputCacheExtensions.OutputVaryHeaders || keyed == InertiaHeaders.PageVaryHeaders))
                continue;

            var span = value.AsSpan();
            foreach (var range in span.Split(','))
            {
                var name = span[range].Trim();
                if (name.SequenceEqual("*")) return false;
                // A prefetch and its visit share an entry by default.
                if (name.IsEmpty || name.Equals(InertiaHeaders.Purpose, StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals(HeaderNames.AcceptEncoding, StringComparison.OrdinalIgnoreCase)
                    && (negotiated || (!beforeWrite && CompressedOnDelivery(context.HttpContext))))
                {
                    encoding = true;
                    continue;
                }

                if (!IsKeyed(name)) return false;
            }
        }
        return beforeWrite || !negotiated || encoding;

        bool IsKeyed(ReadOnlySpan<char> name)
        {
            foreach (var header in keyed)
                if (name.Equals(header, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    private static bool CompressedOnDelivery(HttpContext http)
    {
#if NET11_0_OR_GREATER
        // With no encoding requested, the OnStarting check above already rejected application variation.
        if (StringValues.IsNullOrEmpty(http.Request.Headers.AcceptEncoding)) return true;
#endif
        return http.Features.Get<IHttpsCompressionFeature>() is not null;
    }
}
