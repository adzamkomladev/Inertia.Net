using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// The Inertia protocol middleware (protocol §3):
/// <list type="number">
/// <item>An Inertia GET with a stale <c>X-Inertia-Version</c> gets a 409 with <c>X-Inertia-Location</c> (the request's path and query) before the handler runs; the stored state is kept.
/// With <see cref="InertiaOptions.AnswerReloadsFromOldVersions"/>, a partial reload runs instead.</item>
/// <item>The stored flash/errors/history flags are loaded into <see cref="InertiaFeature"/> (and consumed), except for live transport requests and prefetches,
/// which render without them and leave them stored for the visit.</item>
/// <item>After the handler, an Inertia request answered with an empty 200 is redirected back (or handed to <see cref="InertiaOptions.OnEmptyResponse"/>).</item>
/// <item>When the response starts: <c>Vary: X-Inertia</c>; for Inertia requests a 302 becomes a 303 for PUT/PATCH/DELETE/QUERY and a
/// redirect to a URL with a fragment becomes a 409 with <c>X-Inertia-Redirect</c> (except prefetches); when the response is a redirect,
/// the state set during the request plus the loaded state not rendered yet is saved, otherwise the loaded state is cleared (consumed).</item>
/// </list>
/// </summary>
internal sealed class InertiaMiddleware
{
    private readonly RequestDelegate _next;
    private readonly VersionProvider _versionProvider;
    private readonly IInertiaStateStore _store;
    private readonly InertiaPageWriter _pageWriter;
    private readonly Func<object, Task> _onStarting;
    private readonly DevToolsRecorder? _devTools;
    private readonly string? _mount;

    public InertiaMiddleware(RequestDelegate next, VersionProvider versionProvider, IInertiaStateStore store, InertiaPageWriter pageWriter, DevToolsRecorder? devTools = null)
    {
        _next = next;
        _mount = pageWriter.Options.Mount;
        _devTools = devTools;
        _versionProvider = versionProvider;
        _store = store;
        _pageWriter = pageWriter;
        _onStarting = state => FinishAsync((HttpContext)state); // cached: no per-request closure
    }

    public async Task InvokeAsync(HttpContext httpContext)
    {
        var request = httpContext.Request;
        var response = httpContext.Response;
        var isInertia = IsInertia(request);
        if (_mount is not null)
        {
            httpContext.Inertia().Mount = _mount; // first, so the result, error pages and option readers use this mount
        }

        // Inspector reads are not page visits: they must never consume pending form errors or flash.
        if (request.Path.StartsWithSegments(InertiaDevToolsExtensions.PathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            response.OnStarting(static state =>
            {
                InertiaHeaders.AppendVary(((HttpResponse)state).Headers);
                return Task.CompletedTask;
            }, response);
            await _next(httpContext);
            return;
        }

        var metadata = httpContext.GetEndpoint()?.Metadata;
        if (metadata?.GetMetadata<InertiaSensitiveAttribute>() is not null)
        {
            httpContext.Inertia().Sensitive = true;
            response.OnStarting(static state =>
            {
                ((HttpResponse)state).Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }, response);
            if (httpContext.Features.Get<InertiaPrewarmFeature>() is not null)
            {
                response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
        }

        if (isInertia && HttpMethods.IsGet(request.Method) && !_versionProvider.Matches(httpContext))
        {
            if (!_pageWriter.Options.AnswerReloadsFromOldVersions || OldVersionOfReload(request) is not { } oldVersion)
            {
                await RejectVersionAsync(httpContext, _pageWriter);
                return;
            }

            httpContext.Inertia().OldVersion = oldVersion; // the result still rejects a component the client did not name
        }

        // A prefetch is not the visit: it must leave pending flash and errors for the visit that follows (inertia-laravel #933).
        var prefetch = isInertia && IsPrefetch(request);
        // Negotiation and reconnects can race the page visit following a redirect.
        if (metadata?.GetMetadata<InertiaIgnoreStateAttribute>() is not null)
        {
            // A background endpoint may itself redirect. Never let it replace another visit's state.
            httpContext.Inertia().StateFinished = true;
        }
        else if (!prefetch && metadata?.GetMetadata<InertiaLiveEndpointMetadata>() is null
            && await _store.LoadAsync(httpContext) is { } state)
        {
            var feature = httpContext.Inertia();
            feature.StateLoaded = true;
            InertiaStateSerializer.TryRestore(feature, state);
        }

        response.OnStarting(_onStarting, httpContext);

        // A request that is neither Inertia nor recorded gets no tracker: skip its feature lookups.
        var capture = DevToolsRecorder.Recording ? httpContext.Features.Get<DevToolsCapture>() : null;
        var originalBody = isInertia || capture is not null ? httpContext.Features.Get<IHttpResponseBodyFeature>() : null;
        var tracker = originalBody is not null ? new ResponseWriteTracker(originalBody, capture) : null;
        ResponseWriteTracker? previousTracker = null;
        if (tracker is not null)
        {
            previousTracker = httpContext.Features.Get<ResponseWriteTracker>();
            httpContext.Features.Set<IHttpResponseBodyFeature>(tracker);
            httpContext.Features.Set(tracker);
        }
        try
        {
            var tooLarge = false;
            try
            {
                await _next(httpContext);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge && !response.HasStarted && CanReportTooLarge(httpContext))
            {
                tooLarge = true;
            }

            if (tracker is not null)
            {
                // The handler's queued bytes would start the response being replaced. shortcut: only Inertia requests have a tracker, so a
                // useHttp handler that wrote before the 413 keeps its bytes; wrap those too if that ever shows up.
                if (tooLarge) await tracker.DiscardAsync();
                else await tracker.DrainAsync(httpContext.RequestAborted);
            }

            if (tooLarge || (response.StatusCode == StatusCodes.Status413PayloadTooLarge && !response.HasStarted && tracker?.HasWritten != true
                && CanReportTooLarge(httpContext)))
            {
                // Minimal APIs answer an oversized form with an empty 413; the client would show it as a raw error page.
                var errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { [_pageWriter.Options.RequestTooLargeErrorKey!] = [_pageWriter.Options.RequestTooLargeMessage] };
                response.ContentLength = null; // an empty 413 may have declared 0
                var result = InertiaPrecognition.IsPrecognitive(request)
                    ? InertiaPrecognition.Rejected(errors) // never filtered by Validate-Only: no field was validated
                    : InertiaValidationFilter.Respond(httpContext, errors, naming: null, schema: null)!;
                await result.ExecuteAsync(httpContext);
                if (tracker is not null) await tracker.DrainAsync(httpContext.RequestAborted);
            }

            if (isInertia
                && response.StatusCode == StatusCodes.Status200OK
                && !response.HasStarted
                && tracker?.HasWritten != true
                && response.ContentLength is null or 0)
            {
                if (_pageWriter.Options.OnEmptyResponse is { } onEmptyResponse)
                {
                    await onEmptyResponse(httpContext);
                    if (tracker is not null) await tracker.DrainAsync(httpContext.RequestAborted); // what the hook wrote but did not flush
                }
                else
                {
                    response.StatusCode = RequiresSeeOther(request.Method) ? StatusCodes.Status303SeeOther : StatusCodes.Status302Found;
                    response.Headers.Location = InertiaBackResult.GetBackUrl(request, "~/", _pageWriter.Options.State);
                }
            }

            // Finish while outer middleware such as UseSession is still active.
            if (!response.HasStarted)
            {
                await FinishAsync(httpContext);
            }
        }
        finally
        {
            if (tracker is not null) await tracker.ReleaseAsync();
            if (tracker is not null) httpContext.Features.Set(previousTracker);
            if (tracker is not null && ReferenceEquals(httpContext.Features.Get<IHttpResponseBodyFeature>(), tracker))
                httpContext.Features.Set(originalBody);
        }
    }

    /// <summary>The middleware with DevTools recording around it; only used while the recorder is on.</summary>
    public async Task InvokeRecordedAsync(HttpContext httpContext)
    {
        if (_devTools!.Begin(httpContext) is not { } capture)
        {
            await InvokeAsync(httpContext);
            return;
        }

        var failed = false;
        try
        {
            await InvokeAsync(httpContext);
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            await _devTools.CompleteAsync(httpContext, capture, failed);
        }
    }

    // The version of a partial reload that is not a prefetch; null for any other request, or without a version to give back.
    private static string? OldVersionOfReload(HttpRequest request) =>
        !IsPrefetch(request) && !string.IsNullOrEmpty(request.Headers[InertiaHeaders.PartialComponent])
        && request.Headers[InertiaHeaders.Version] is [{ Length: > 0 } version] ? version : null;

    /// <summary>The 409 for a client whose assets are out of date.</summary>
    internal static async Task RejectVersionAsync(HttpContext httpContext, InertiaPageWriter pageWriter)
    {
        var request = httpContext.Request;
        var response = httpContext.Response;
        // The page's variation: a shared cache must not answer a current client with this 409, or a stale one with a cached page.
        InertiaHeaders.AppendPageVary(response.Headers);
        response.StatusCode = StatusCodes.Status409Conflict;
        // Relative, so a wrong Host or an unforwarded scheme never reaches the client. "//host" would be read as another origin.
        var location = request.GetEncodedPathAndQuery();
        response.Headers[InertiaHeaders.Location] = location.StartsWith("//", StringComparison.Ordinal) ? request.GetEncodedUrl() : location;
        response.Headers[InertiaHeaders.Version] = pageWriter.Version(httpContext);
        if (pageWriter.Options.OnVersionChange is { } onVersionChange) await onVersionChange(httpContext);
    }

    private bool CanReportTooLarge(HttpContext httpContext) =>
        _pageWriter.Options.RequestTooLargeErrorKey is not null
        && (InertiaPrecognition.IsPrecognitive(httpContext.Request) || InertiaValidationFilter.IsInertiaMutation(httpContext)
            || InertiaValidationFilter.IsHttpRequest(httpContext));

    private static bool IsInertia(HttpRequest request) => !string.IsNullOrEmpty(request.Headers[InertiaHeaders.Inertia]);

    private static bool IsPrefetch(HttpRequest request) => string.Equals(request.Headers[InertiaHeaders.Purpose], "prefetch", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresSeeOther(string method) =>
        HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method) || HttpMethods.IsQuery(method);

    // An absolute (or protocol-relative) http(s) URL whose scheme, host or port differs from the request's. Relative URLs are same-origin.
    internal static bool IsOtherOrigin(HttpRequest request, string location)
    {
        // A local path: Uri would only read it as a file: URL (Unix) or fail (Windows), both same-origin, after allocating.
        if (location.Length > 0 && location[0] == '/' && (location.Length == 1 || location[1] is not ('/' or '\\' or '\t' or '\n' or '\r')))
        {
            return false;
        }

        // Browsers parse the URL first: they trim leading and trailing C0 controls and spaces, drop tabs and newlines, and read a
        // backslash as a slash, so /\host, \\host, \/host, ///host and " //host" are all protocol-relative.
        location = location.Trim(UrlTrimmed);
        if (location.AsSpan().ContainsAny('\t', '\n', '\r'))
        {
            location = location.Replace("\t", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal);
        }

        if (location is ['/' or '\\', '/' or '\\', ..])
        {
            location = request.Scheme + "://" + location.TrimStart('/', '\\');
        }
        else if (location is ['/' or '\\', ..])
        {
            return false;
        }

        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        // Host is bracketed for IPv6 like HostString.Host; IdnHost is the punycode form a Host header carries.
        var host = request.Host.Host;
        var requestPort = request.Host.Port ?? (request.IsHttps ? 443 : 80);
        return !string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            || (!string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase) && !string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase))
            || uri.Port != requestPort;
    }

    private static readonly char[] UrlTrimmed = [.. Enumerable.Range(0, 0x21).Select(static c => (char)c)];

    // Symfony's Response::isRedirect() codes (minus 201): a 304 or 300 is not a redirect.
    private static bool IsRedirect(int statusCode) => statusCode is 301 or 302 or 303 or 307 or 308;

    // Idempotent: runs after the handler when the response has not started, and again (or only) when it starts.
    private async Task FinishAsync(HttpContext httpContext)
    {
        var response = httpContext.Response;
        var headers = response.Headers;
        InertiaHeaders.AppendVary(headers);

        if (IsInertia(httpContext.Request))
        {
            if (response.StatusCode == StatusCodes.Status302Found && RequiresSeeOther(httpContext.Request.Method))
            {
                response.StatusCode = StatusCodes.Status303SeeOther;
            }

            if (IsRedirect(response.StatusCode) && headers.Location.ToString() is { Length: > 0 } location)
            {
                var redirectHeader = _pageWriter.Options.ConvertExternalRedirects && IsOtherOrigin(httpContext.Request, location)
                    ? InertiaHeaders.Location
                    : location.Contains('#', StringComparison.Ordinal) ? InertiaHeaders.Redirect : null;
                if (redirectHeader is not null)
                {
                    InertiaHeaders.AppendVary(headers, InertiaHeaders.Purpose);
                    if (!IsPrefetch(httpContext.Request))
                    {
                        response.StatusCode = StatusCodes.Status409Conflict;
                        headers.Location = default;
                        headers[redirectHeader] = location;
                        SuppressRedirectBody(httpContext);
                    }
                }
            }
        }

        if (httpContext.Features.Get<InertiaFeature>() is not { StateFinished: false } feature)
        {
            return;
        }

        feature.StateFinished = true;

        // A redirect, or a 409 the client turns into a visit (Location()/fragment redirect), carries the state forward.
        var redirects = IsRedirect(response.StatusCode)
            || (response.StatusCode == StatusCodes.Status409Conflict
                && (headers.ContainsKey(InertiaHeaders.Location) || headers.ContainsKey(InertiaHeaders.Redirect)));
        if (redirects && feature.HasState)
        {
            // A speculative redirect leaves the stored state alone. Its Set-Cookie behavior differs from a real visit.
            if (IsInertia(httpContext.Request))
            {
                InertiaHeaders.AppendVary(headers, InertiaHeaders.Purpose);
                if (IsPrefetch(httpContext.Request)) return;
            }

            await _store.SaveAsync(httpContext, InertiaStateSerializer.Serialize(feature, _pageWriter.SerializerOptions));
        }
        else if (feature.StateLoaded)
        {
            await _store.ClearAsync(httpContext);
        }
    }

    private static void SuppressRedirectBody(HttpContext httpContext)
    {
        httpContext.Response.ContentLength = 0;
        httpContext.Response.ContentType = null;
        if (httpContext.Features.Get<ResponseWriteTracker>() is { } tracker)
            tracker.SuppressBody = true;
    }
}

/// <summary>Adds the Inertia middleware.</summary>
public static class InertiaApplicationBuilderExtensions
{
    /// <summary>
    /// Adds exception handling and status code pages that render Inertia error pages. Call before <c>UseInertia()</c>.
    /// If the application already calls <c>UseExceptionHandler()</c>, pass false for <paramref name="useExceptionHandler"/>
    /// to add only the status code pages. Development keeps the developer exception page unless enabled in the options.
    /// Register services with <c>AddInertiaErrorPages()</c>.
    /// </summary>
    public static IApplicationBuilder UseInertiaErrorPages(this IApplicationBuilder app, bool useExceptionHandler = true)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.ApplicationServices.GetService<InertiaErrorPagesRegistration>() is null)
            throw new InvalidOperationException("Inertia.Net error page services are not registered. Call services.AddInertiaErrorPages() at startup.");
        var options = app.ApplicationServices.GetRequiredService<IOptions<InertiaErrorPagesOptions>>().Value;
        var environment = app.ApplicationServices.GetRequiredService<IHostEnvironment>();
        if (useExceptionHandler && (options.EnabledInDevelopment || !environment.IsDevelopment())) app.UseExceptionHandler();
        return app.UseStatusCodePages(InertiaErrorPages.HandleStatusCodeAsync);
    }

    /// <summary>
    /// Adds the Inertia protocol middleware: asset version check, <c>Vary</c>, 303 and fragment redirects, empty-response
    /// redirects, and carrying flash data/errors/history flags across redirects. Call it before the endpoints
    /// (and after <c>UseSession()</c> when the session state store is used).
    /// </summary>
    public static IApplicationBuilder UseInertia(this IApplicationBuilder app) => UseInertia(app, Options.DefaultName);

    /// <summary>
    /// Adds the Inertia protocol middleware for the mount <paramref name="name"/> registered with
    /// <c>services.AddInertia(name, ...)</c>: requests through it use that mount's options, asset version, state cookie and root view.
    /// Call it in the branch that serves the mount, e.g. inside <c>app.Map("/dashboard", branch =&gt; ...)</c>, before routing.
    /// <c>""</c> is the default mount.
    /// </summary>
    public static IApplicationBuilder UseInertia(this IApplicationBuilder app, string name)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(name);
        var services = app.ApplicationServices;
        var named = name.Length > 0;
        if (named)
        {
            if (services.GetService<InertiaMounts>() is not { } mounts || !mounts.Names.Contains(name))
                throw new InvalidOperationException($"The Inertia mount '{name}' is not registered. Call services.AddInertia(\"{name}\", ...) at startup.");
            EnsureDistinctStateCookies(services, mounts);
        }

        var versionProvider = (named ? services.GetKeyedService<VersionProvider>(name) : services.GetService<VersionProvider>())
            ?? throw new InvalidOperationException("Inertia.Net services are not registered. Call services.AddInertia() at startup.");
        var store = named ? services.GetRequiredKeyedService<IInertiaStateStore>(name) : services.GetRequiredService<IInertiaStateStore>();
        var pageWriter = named ? services.GetRequiredKeyedService<InertiaPageWriter>(name) : services.GetRequiredService<InertiaPageWriter>();
        var devTools = services.GetService<DevToolsRecorder>() is { Enabled: true } recorder ? recorder : null;
        return app.Use(next =>
        {
            var middleware = new InertiaMiddleware(next, versionProvider, store, pageWriter, devTools);
            return devTools is null ? middleware.InvokeAsync : middleware.InvokeRecordedAsync;
        });
    }

    // Mounts share the request's cookies: one mount reading another's state cookie would render (and consume) its flash.
    private static void EnsureDistinctStateCookies(IServiceProvider services, InertiaMounts mounts)
    {
        var monitor = services.GetRequiredService<IOptionsMonitor<InertiaOptions>>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var mount in mounts.Names)
        {
            var state = monitor.Get(mount).State;
            foreach (var cookie in new[] { state.CookieName, state.PreviousUrlCookieName })
            {
                if (!seen.TryAdd(cookie, mount) && seen[cookie] != mount)
                    throw new InvalidOperationException($"The Inertia mounts '{seen[cookie]}' and '{mount}' both use the cookie '{cookie}'. Give each mount its own State.CookieName and State.PreviousUrlCookieName.");
            }
        }
    }
}

internal sealed class InertiaLiveEndpointMetadata;
