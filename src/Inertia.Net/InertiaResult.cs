using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

/// <summary>Renders an Inertia page: a JSON page for Inertia requests, otherwise the root view with the page embedded.</summary>
public sealed class InertiaResult : IResult, IStatusCodeHttpResult, IContentTypeHttpResult, IEndpointMetadataProvider
{
    // Measured with a 2.2 MB page and 32 clients: peak RSS 288 MB with one write of the whole page, 209 MB in 32 KB slices.
    private const int MaxWriteSlice = 32 * 1024;

    private int _statusCode = StatusCodes.Status200OK;
    private string? _rootView;
    private Dictionary<string, object?>? _viewData;
    private SsrMode? _ssrMode;
    private static readonly SsrCaching NoRenderCache = new(TimeSpan.Zero, null);
    private SsrCaching? _ssrCache; // one reference, set only by WithSsrCache()
    private InertiaHead? _head;
    private bool? _preserveBigIntegers;
    private readonly (string File, int Line)? _renderSource;

    /// <summary>Overrides big-integer preservation for this response, including its props and flash data.</summary>
    public InertiaResult PreserveBigIntegers(bool preserve = true)
    {
        _preserveBigIntegers = preserve;
        return this;
    }

    internal InertiaResult(string component, object? props)
    {
        ArgumentNullException.ThrowIfNull(component);
        Component = component;
        Props = props;
        if (DevToolsRecorder.Recording)
        {
            _renderSource = FindRenderSource();
        }
    }

    // Its own method: compiling the constructor then does not load System.Diagnostics.StackTrace when DevTools is off.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (string File, int Line)? FindRenderSource()
    {
        foreach (var frame in new StackTrace(true).GetFrames())
        {
            var method = DiagnosticMethodInfo.Create(frame);
            var assembly = method?.DeclaringAssemblyName?.Split(',')[0].Trim();
            if (assembly is "Inertia.Net" or "Inertia.Net.Mvc" or "Inertia.Net.FastEndpoints"
                || frame.GetFileName() is not { } file || frame.GetFileLineNumber() <= 0) continue;
            return (file, frame.GetFileLineNumber());
        }

        return null;
    }

    /// <summary>The client-side page component.</summary>
    public string Component { get; }

    /// <summary>The page props.</summary>
    public object? Props { get; }

    /// <summary>The response status code. Default 200.</summary>
    public int? StatusCode => _statusCode;

    /// <summary>Always null: the content type depends on the request (JSON for Inertia requests, HTML otherwise).</summary>
    public string? ContentType => null;

    /// <summary>Sets the response status code (for error pages).</summary>
    public InertiaResult WithStatusCode(int statusCode)
    {
        _statusCode = statusCode;
        return this;
    }

    /// <summary>
    /// Overrides <see cref="InertiaOptions.RootView"/> for this response. The template view only accepts paths inside the content
    /// root; never pass a value taken from the request.
    /// </summary>
    public InertiaResult WithRootView(string rootView)
    {
        ArgumentNullException.ThrowIfNull(rootView);
        _rootView = rootView;
        return this;
    }

    /// <summary>Passes data to the root view (not to the page props).</summary>
    public InertiaResult WithViewData(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        (_viewData ??= new(StringComparer.Ordinal))[key] = value;
        return this;
    }

    /// <summary>
    /// Sets how this response uses server-side rendering, overriding <see cref="SsrOptions.Mode"/> and <see cref="SsrOptions.ExcludePaths"/>.
    /// A global <see cref="SsrMode.Disabled"/> still wins. Has no effect on Inertia (JSON) visits.
    /// </summary>
    public InertiaResult WithSsr(SsrMode mode)
    {
        _ssrMode = mode;
        return this;
    }

    /// <summary>Renders this response on the client only: same as <c>WithSsr(SsrMode.Disabled)</c>.</summary>
    public InertiaResult WithoutSsr() => WithSsr(SsrMode.Disabled);

    /// <summary>Render a known one-off page without looking up or storing SSR HTML.</summary>
    public InertiaResult WithoutSsrCache() => WithSsrCache(TimeSpan.Zero);

    /// <summary>
    /// Reuses this page's server-rendered HTML for <paramref name="duration"/> when the page JSON is the same, overriding
    /// <see cref="SsrCacheOptions.Duration"/>; <see cref="TimeSpan.Zero"/> turns the cache off for this response.
    /// </summary>
    public InertiaResult WithSsrCache(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        _ssrCache = new SsrCaching(duration, null);
        return this;
    }

    /// <summary>
    /// Reuses this page's server-rendered HTML like <see cref="WithSsrCache(TimeSpan)"/>, and once <paramref name="duration"/> has passed
    /// keeps serving it for <paramref name="staleFor"/> more while the page is rendered again after the response has been sent
    /// (stale-while-revalidate), overriding <see cref="SsrCacheOptions.StaleFor"/>.
    /// </summary>
    public InertiaResult WithSsrCache(TimeSpan duration, TimeSpan staleFor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(staleFor, TimeSpan.Zero);
        _ssrCache = new SsrCaching(duration, staleFor);
        return this;
    }

    /// <summary>
    /// Reuses this page's server-rendered HTML like <see cref="WithSsrCache(TimeSpan, TimeSpan)"/>; with <paramref name="renderBehind"/>,
    /// a request that finds no cached render gets the client-rendered page and the page is rendered after its response, overriding
    /// <see cref="SsrCacheOptions.RenderBehind"/>.
    /// </summary>
    public InertiaResult WithSsrCache(TimeSpan duration, TimeSpan staleFor, bool renderBehind)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(staleFor, TimeSpan.Zero);
        _ssrCache = new SsrCaching(duration, staleFor, renderBehind);
        return this;
    }

    /// <summary>
    /// Sets head tags for this page (see <see cref="InertiaHead"/>); they replace the request's shared tags
    /// (<c>HttpContext.Inertia().Head</c>) with the same key: <c>.WithHead(h =&gt; h.Title(post.Title).Meta("description", post.Summary))</c>.
    /// </summary>
    public InertiaResult WithHead(Action<InertiaHead> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_head ??= new InertiaHead());
        return this;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (_head is not null)
        {
            var feature = httpContext.Inertia();
            if (feature.HeadOrNull is { } shared)
            {
                _head.CopyTo(shared);
            }
            else
            {
                feature.HeadOrNull = _head; // no shared tags to merge into: the page's own tags are the head (Removed entries are skipped)
            }
        }
        var rootViewName = _rootView;
        var ssrMode = _ssrMode;
        InertiaEndpointConventionExtensions.Apply(httpContext, ref rootViewName, ref ssrMode);
        var pageWriter = InertiaMountServices.PageWriter(httpContext)
            ?? throw new InvalidOperationException("Inertia.Net services are not registered. Call services.AddInertia() at startup.");
        pageWriter = pageWriter.ForBigIntegers(_preserveBigIntegers);
        var component = pageWriter.Options.ComponentTransformer?.Invoke(Component) ?? Component;
        var metrics = pageWriter.Metrics;
        var started = metrics?.PageDurationEnabled == true ? Stopwatch.GetTimestamp() : 0;
        var request = new InertiaRequest(httpContext.Request.Headers);
        var response = httpContext.Response;
        if (httpContext.Features.Get<InertiaFeature>()?.OldVersion is not null && !string.Equals(request.PartialComponent, component, StringComparison.Ordinal))
        {
            await InertiaMiddleware.RejectVersionAsync(httpContext, pageWriter); // the old JavaScript may not have this page
            return;
        }

        pageWriter.Pages?.EnsureExists(component);
        using var activity = InertiaDiagnostics.ActivitySource.StartActivity("inertia.render");
        activity?.SetTag("inertia.component", component);

        // The page is fully buffered first, so a failing loader never produces a partial 200.
        using var page = await pageWriter.WritePageAsync(httpContext, component, Props, request, htmlSafe: !request.IsInertia);
        var partial = string.Equals(request.PartialComponent, component, StringComparison.Ordinal);
        var devTools = DevToolsRecorder.Recording ? httpContext.Features.Get<DevToolsCapture>() : null;
        if (devTools is not null)
        {
            devTools.Component = component;
            devTools.RenderSource = _renderSource;
            devTools.PageBytes = page.WrittenMemory.Length;
            if (devTools.PageBytes <= devTools.MaxPageBytes)
            {
                devTools.PageJson = page.WrittenMemory.ToArray(); // a larger page is recorded without its body, never copied
            }
        }

        response.StatusCode = _statusCode;
        if (_statusCode == StatusCodes.Status200OK && pageWriter.Options.State.RememberPreviousUrl
            && httpContext.Features.Get<InertiaFeature>()?.Sensitive != true)
        {
            PreviousUrlCookie.Store(httpContext, request, pageWriter.Options.State, component);
        }
        if (response.Headers.Vary.Count > 0) InertiaOutputCachePolicy.CheckApplicationVary(httpContext);
        InertiaHeaders.AppendPageVary(response.Headers);

        if (request.IsInertia)
        {
            response.Headers[InertiaHeaders.Inertia] = "true";
            if (httpContext.Features.Get<InertiaFeature>()?.PropTags is { } tags)
            {
                response.Headers[InertiaHeaders.PropTags] = tags;
                InertiaHeaders.AppendVary(response.Headers, InertiaHeaders.HeldProps);
            }

            response.ContentType = "application/json; charset=utf-8";
            response.ContentLength = page.WrittenMemory.Length;
            SetCacheControl(httpContext, pageWriter.Options);
            // In slices, so a large page waits for the client instead of Kestrel copying all of it while this buffer is still held.
            var body = page.WrittenMemory;
            // Only when the tracker is the current body feature: a wrapper added after it (compression) must still see the page.
            var writer = httpContext.Features.Get<IHttpResponseBodyFeature>() is ResponseWriteTracker tracker ? tracker.PageWriter : response.BodyWriter;
            for (var offset = 0; offset < body.Length; offset += MaxWriteSlice)
            {
                await writer.WriteAsync(body.Slice(offset, Math.Min(MaxWriteSlice, body.Length - offset)), httpContext.RequestAborted);
            }

            metrics?.RecordPage(started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalSeconds, page.WrittenMemory.Length, json: true, partial, pageWriter.Options.Mount, pageWriter.Options.PageSizeBudgetBytes);
            return;
        }

        response.ContentType = "text/html; charset=utf-8";
        // Once the view has run: antiforgery warns when it has to replace a Cache-Control that is already set.
        response.OnStarting(static state => SetCacheControl(((HttpContext, InertiaOptions))state), (httpContext, pageWriter.Options));
        var rootView = InertiaMountServices.RootView(httpContext);
        await rootView.RenderAsync(new InertiaRootViewContext(
            httpContext,
            component,
            rootViewName ?? pageWriter.Options.RootView,
            _viewData ?? (IReadOnlyDictionary<string, object?>)InertiaRootViewContext.EmptyViewData,
            page.WrittenMemory,
            pageWriter.Options.RootElementId,
            ssrMode,
            CspNonce.Resolve(pageWriter.Options.CspNonce, httpContext),
            httpContext.Features.Get<InertiaFeature>()?.Sensitive == true ? NoRenderCache : _ssrCache));
        if (devTools is not null)
        {
            // The extension reads the first page's entry id from this tag; after the document is fine for a script data block.
            await response.BodyWriter.WriteAsync(DevToolsRecorder.DiscoveryTag(devTools.Id, httpContext.Request.PathBase.ToUriComponent()), httpContext.RequestAborted);
        }

        metrics?.RecordPage(started == 0 ? 0 : Stopwatch.GetElapsedTime(started).TotalSeconds, page.WrittenMemory.Length, json: false, partial, pageWriter.Options.Mount, pageWriter.Options.PageSizeBudgetBytes);
    }

    private static Task SetCacheControl((HttpContext Http, InertiaOptions Options) state)
    {
        SetCacheControl(state.Http, state.Options);
        return Task.CompletedTask;
    }

    private static void SetCacheControl(HttpContext httpContext, InertiaOptions options)
    {
        var headers = httpContext.Response.Headers;
        if (InertiaSensitiveAttribute.NoStore(httpContext))
        {
            if (Microsoft.Net.Http.Headers.CacheControlHeaderValue.TryParse(headers.CacheControl.ToString(), out var policy))
            {
                policy.Public = false;
                policy.NoStore = true;
                headers.CacheControl = policy.ToString();
            }
            else headers.CacheControl = "no-store";
            return;
        }
        if (options.DefaultCacheControl is not { } value || headers.CacheControl.Count > 0) return;
        // A storable page is public by the app's own choice; the policy never stores one for a signed-in user.
        if (httpContext.Features.Get<IOutputCacheFeature>()?.Context.AllowCacheStorage == true
            && !InertiaOutputCachePolicy.IsAuthenticated(httpContext)) return;
        headers.CacheControl = value;
    }

    /// <inheritdoc />
    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(void), ["text/html", "application/json"]));
        if (!builder.Metadata.Contains(InertiaPageEndpoint.Instance)) builder.Metadata.Add(InertiaPageEndpoint.Instance);
    }
}

/// <summary>A full page visit: 409 with <c>X-Inertia-Location</c> for Inertia requests, otherwise a 302 redirect.</summary>
public sealed class InertiaLocationResult : IResult
{
    internal InertiaLocationResult(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        // The client navigates with window.location = url: a javascript: (or data:) URL from user input would run script.
        if (OtherScheme(url) is { } scheme)
            throw new ArgumentException($"Location URLs must be http(s) or relative; got a '{scheme}:' URL.", nameof(url));
        Url = url;
    }

    // The URL's scheme when it is not http or https, read the way browsers do: leading spaces and controls, tabs and newlines are ignored.
    internal static string? OtherScheme(string url)
    {
        var scheme = new System.Text.StringBuilder();
        foreach (var c in url)
        {
            if (c is '\t' or '\n' or '\r' || (scheme.Length == 0 && c <= ' ')) continue;
            if (c == ':')
            {
                var name = scheme.ToString();
                return name.Length == 0 || name.Equals("http", StringComparison.OrdinalIgnoreCase) || name.Equals("https", StringComparison.OrdinalIgnoreCase)
                    ? null : name;
            }

            if (scheme.Length == 0 ? !char.IsAsciiLetter(c) : !(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.')) return null; // relative
            scheme.Append(c);
        }

        return null;
    }

    /// <summary>The target URL.</summary>
    public string Url { get; }

    /// <inheritdoc />
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var response = httpContext.Response;
        InertiaHeaders.AppendVary(response.Headers);
        if (!string.IsNullOrEmpty(httpContext.Request.Headers[InertiaHeaders.Inertia]))
        {
            response.StatusCode = StatusCodes.Status409Conflict;
            response.Headers[InertiaHeaders.Location] = Url;
        }
        else
        {
            response.StatusCode = StatusCodes.Status302Found;
            response.Headers.Location = Url;
        }

        return Task.CompletedTask;
    }
}
