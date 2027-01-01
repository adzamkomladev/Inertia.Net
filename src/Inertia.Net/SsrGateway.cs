using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// Thrown when server-side rendering fails and the page's SSR mode is <see cref="SsrMode.Required"/>.
/// Exceptions emitted by the adapter have a generic message suitable for an error page. Renderer details remain in logs
/// and the diagnostic properties, which must not be displayed to end users.
/// </summary>
public sealed class InertiaSsrException : Exception
{
    /// <summary>Creates the exception.</summary>
    public InertiaSsrException(string message, string? type = null, string? hint = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Type = type;
        Hint = hint;
    }

    /// <summary>
    /// The failure kind: the SSR server's error <c>type</c>, or <c>startup</c>, <c>connection</c>, <c>timeout</c>, <c>http</c>, <c>response</c>,
    /// <c>response-too-large</c>, <c>overloaded</c>, <c>circuit-open</c>, <c>not-ready</c>, <c>page-too-large</c>, <c>bundle-missing</c> or <c>unknown</c>.
    /// Renderer-supplied values are bounded to 2 KB plus a marker and may contain internal details; do not display them to end users.
    /// </summary>
    public string? Type { get; }

    /// <summary>The SSR server's diagnostic hint, bounded to 2 KB plus a marker. May contain internal details; do not display to end users.</summary>
    public string? Hint { get; }
}

/// <summary>Names for configuring the SSR HTTP client.</summary>
public static class InertiaSsr
{
    /// <summary>
    /// The named <see cref="HttpClient"/> used for SSR requests, e.g. to add an auth header for a remote renderer with
    /// <c>services.AddHttpClient(InertiaSsr.HttpClientName).AddHttpMessageHandler(...)</c>. Its primary handler does not follow redirects
    /// and does not use a proxy; keep both when replacing it.
    /// </summary>
    public const string HttpClientName = "Inertia.Net.Ssr";
}

internal sealed record SsrError(
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("hint")] string? Hint,
    [property: JsonPropertyName("browserApi")] JsonElement? BrowserApi,
    [property: JsonPropertyName("sourceLocation")] JsonElement? SourceLocation,
    [property: JsonPropertyName("stack")] string? Stack = null);

/// <summary>
/// Renders pages on the Inertia SSR servers (or the Vite dev server) and falls back to client-side rendering on failure: policy, then
/// endpoint selection (circuit breakers), then render slots, then the HTTP call (docs/protocol.md §8).
/// </summary>
internal sealed partial class SsrGateway : IInertiaSsrRenderer, IDisposable
{
    internal const string HttpClientName = InertiaSsr.HttpClientName;
    private const int MaxLoggedChars = 2048;
    private static readonly TimeSpan SkipLogInterval = TimeSpan.FromSeconds(30);

    private readonly SsrOptions _ssr;
    private readonly ViteAssets _vite;
    private readonly IHttpClientFactory? _httpClients; // null when SsrHttp.IsSupported is off
    // Created once: the library gives the SSR client an infinite handler lifetime, so the factory would hand out the same handler on
    // every render anyway. An app that set a finite SetHandlerLifetime on this client name no longer gets rotation for renders.
    private HttpClient? _httpClient;
    private readonly SsrNodeProcess _nodeProcess;
    private readonly TimeProvider _timeProvider;
    private readonly InertiaMetrics _metrics;
    private readonly InertiaRefreshQueue _refreshes;
    private readonly ILogger _logger;
    private readonly bool _managed;
    private readonly SsrEndpoint[] _endpoints;
    private readonly long[] _nextSkipLog = new long[SsrFailures.Count];
    private readonly int[] _suppressedSkips = new int[SsrFailures.Count];
    private SsrEndpoint[]? _dev;
    private uint _next;

    // Bundle presence is cached like the manifest: a present bundle is never stat-ed again in production, a missing one is re-checked
    // at most once per second (every second in Development), instead of a File.Exists on every server-rendered page.
    private readonly FileCache<string> _bundles;
    private readonly string? _bundlePath; // Ssr.BundlePath under the content root, combined once

    // Rendered HTML by page JSON hash (bounded by Ssr.Cache.MaxBytes in the default store); only filled for responses that use the cache.
    private readonly InertiaCaching _caching;
    private readonly string? _mount;

    public SsrGateway(
        IOptions<InertiaOptions> options,
        ViteAssets vite,
        IHostEnvironment environment,
        SsrNodeProcess nodeProcess,
        TimeProvider timeProvider,
        InertiaMetrics metrics,
        InertiaRefreshQueue refreshes,
        InertiaCaching caching,
        ILogger<SsrGateway> logger,
        IHttpClientFactory? httpClients = null)
    {
        _ssr = options.Value.Ssr;
        _mount = options.Value.Mount;
        _vite = vite;
        _httpClients = httpClients;
        _nodeProcess = nodeProcess;
        _timeProvider = timeProvider;
        _metrics = metrics;
        _refreshes = refreshes;
        _logger = logger;
        _managed = _ssr.NodeProcess is not null || _ssr.EngineFactory is not null; // an engine is managed instance 0
        _bundles = new(static path => path, environment.IsDevelopment(), timeProvider);
        // Relative to the content root, or absolute (then used as it is).
        _bundlePath = _ssr.BundlePath is { Length: > 0 } bundle
            ? Path.IsPathRooted(bundle) ? bundle : Path.Join(environment.ContentRootPath, bundle)
            : null;
        _caching = caching;
        // Disabled is a kill switch (RenderAsync returns before any endpoint): no URIs, limiters or circuit gauge, which load
        // System.Private.Uri parsing, System.Threading.RateLimiting and System.Collections.Immutable at startup.
        if (_ssr.Mode == SsrMode.Disabled)
        {
            _endpoints = [];
            return;
        }

        if (_ssr.Cache.AdmitOnRepeat is not null) _admission = new(_ssr.Cache.MaxBytes, timeProvider);
        _endpoints = [.. EndpointUrls(_ssr).Select((url, i) => new SsrEndpoint(
            i.ToString(System.Globalization.CultureInfo.InvariantCulture), url, "/render", _managed ? i : null, _ssr, timeProvider, metrics))];
        nodeProcess.InstanceReady += instance =>
        {
            if (_managed && instance < _endpoints.Length) _endpoints[instance].Breaker.Reset();
        };
        metrics.ObserveCircuits(ObserveCircuits);
    }

    /// <summary>The production SSR server base URLs: the managed instances, or <see cref="SsrOptions.Urls"/> (default <see cref="SsrOptions.DefaultUrl"/>).</summary>
    internal static IEnumerable<string> EndpointUrls(SsrOptions ssr) => ssr.EngineFactory is not null ? [EngineUrl]
        : ssr.NodeProcess is { } node
            ? Enumerable.Range(0, Math.Max(1, node.Instances)).Select(i => SsrNodeProcess.InstanceUrl(node.BasePort + i))
            : ssr.Urls.Count > 0 ? ssr.Urls : [SsrOptions.DefaultUrl];

    // The display URL of an engine's endpoint; never requested.
    private const string EngineUrl = "embedded";

    internal IReadOnlyList<SsrEndpoint> Endpoints => _endpoints;

    internal SsrOptions Options => _ssr;

    internal bool IsManaged => _managed;

    internal bool IsInstanceReady(int instance) => _nodeProcess.IsInstanceReady(instance);

    internal bool DevServerRunning => _vite.DevServerOrigin is not null;

    /// <summary>The effective mode: the global mode is a kill switch; a response's own mode wins over the excluded paths.</summary>
    internal static SsrMode ResolveMode(SsrMode global, SsrMode? response, bool excluded) =>
        global == SsrMode.Disabled ? SsrMode.Disabled : response ?? (excluded ? SsrMode.Disabled : global);

    // Not async itself: an uncached render runs in RenderOnServersAsync alone, one state machine as before the cache existed. Failures
    // of the checks still come out of the returned task.
    public ValueTask<SsrRender?> RenderAsync(InertiaRootViewContext context)
    {
        try
        {
            var http = context.HttpContext;
            var mode = ResolveMode(_ssr.Mode, context.SsrMode, IsExcluded(_ssr.ExcludePaths, http.Request.Path.Value));
            if (mode == SsrMode.Disabled)
            {
                if (http.Features.Get<InertiaPrewarmFeature>()?.Attempt is { } disabled) disabled.Result = "disabled";
                return default;
            }

            http.RequestAborted.ThrowIfCancellationRequested();
            var devOrigin = _vite.DevServerOrigin;
            // A dev render's output can change without a change to the page JSON.
            var settings = context.SsrCache;
            var cacheDuration = devOrigin is null && _nodeProcess.Engine?.ReloadsBundle != true
                ? settings?.Duration ?? _ssr.Cache.Duration
                : TimeSpan.Zero;
            var prewarm = http.Features.Get<InertiaPrewarmFeature>();
            if (prewarm is not null && http.Features.Get<SsrWorkerCapture>() is { } capture)
            {
                capture.Set(_ssr, context.PageJson);
                return default;
            }
            if (prewarm?.Attempt is { } attempt)
            {
                if (attempt.Mount != (_mount ?? "") || !attempt.IsCurrent)
                {
                    attempt.Result = "wrong-mount";
                    return default;
                }
                attempt.Result = cacheDuration > TimeSpan.Zero ? "failed" : "disabled";
            }
            if (cacheDuration <= TimeSpan.Zero && prewarm is not null)
            {
                return default;
            }

            var endpoints = devOrigin is null ? _endpoints : DevEndpoints(devOrigin);
            if (devOrigin is null && _bundlePath is not null && _bundles.Get(_bundlePath) is null)
            {
                http.Inertia().OutputCacheBypass = "ssr-fallback";
                return new(Skip(mode, SsrFailure.BundleMissing, "The SSR bundle does not exist.", log: false));
            }

            if (context.PageJson.Length > _ssr.MaxPageBytes)
            {
                http.Inertia().OutputCacheBypass = "ssr-fallback";
                return new(Skip(mode, SsrFailure.PageTooLarge, $"The page JSON is larger than Ssr.MaxPageBytes ({_ssr.MaxPageBytes} bytes)."));
            }

            using var work = prewarm is not null ? SsrWorkerWork.Background() : default;
            if (DevToolsRecorder.Recording && http.Features.Get<DevToolsCapture>() is { } inspection)
                inspection.RenderOutcome = cacheDuration <= TimeSpan.Zero ? "bypass" : "miss";
            var pending = cacheDuration <= TimeSpan.Zero
                ? RenderOnServersAsync(mode, context.PageJson, endpoints, managed: devOrigin is null && _managed, http.RequestAborted,
                    sensitive: http.Features.Get<InertiaFeature>()?.Sensitive == true)
                : RenderCachedAsync(mode, context, cacheDuration, settings?.StaleFor ?? _ssr.Cache.StaleFor, settings?.RenderBehind ?? _ssr.Cache.RenderBehind);
            return http.Features.Get<IOutputCacheFeature>()?.Context.AllowCacheStorage == true
                ? CheckOutputAsync(http, pending) : pending;
        }
        catch (Exception ex)
        {
            return ValueTask.FromException<SsrRender?>(ex);
        }

        static async ValueTask<SsrRender?> CheckOutputAsync(HttpContext http, ValueTask<SsrRender?> pending)
        {
            var render = await pending;
            if (render is null) http.Inertia().OutputCacheBypass ??= "ssr-fallback";
            return render;
        }
    }

    private async ValueTask<SsrRender?> RenderCachedAsync(SsrMode mode, InertiaRootViewContext context, TimeSpan duration, TimeSpan staleFor, bool renderBehind)
    {
        var http = context.HttpContext;
        var revision = _ssr.Cache.RenderRevision ?? (_ssr.Cache.PrewarmOrigin is not null ? "" : null);
        var key = InertiaCaching.SsrKey(_mount, context.PageJson.Span, revision, http.Request);
        if (http.Features.Get<InertiaPrewarmFeature>()?.Attempt is { } attempt)
        {
            return await PrewarmAsync(mode, context, key, duration, staleFor, attempt);
        }
        var sequence = _caching.WriteSequence; // read before the lookup: see FillRenderAsync
        InertiaCacheObservation? miss = null;
        CachedRender? lookup;
        using (_metrics.MeasureCache("ssr-lookup", _caching.Store))
        {
            if (_ssr.Cache.CombineReads && _caching.SupportsCombinedReads)
                (lookup, miss) = await _caching.ReadRenderAsync(key, false, http.RequestAborted);
            else lookup = await _caching.GetRenderAsync(key, http.RequestAborted);
        }
        if (lookup is { } hit)
        {
            if (DevToolsRecorder.Recording && http.Features.Get<DevToolsCapture>() is { } capture)
                capture.RenderOutcome = hit.IsStale ? "stale" : "fresh";
            _admission?.Hit(key);
            if (hit.IsStale)
            {
                http.Inertia().OutputCacheBypass = "stale-render";
                ScheduleRefresh(http, key, context.PageJson, duration, staleFor, hit.Stamp, behind: false);
            }

            _metrics.RecordOutcome("rendered", hit.IsStale ? "stale" : "cache", _mount);
            return new SsrRender(hit.Head, hit.Body);
        }

        if (renderBehind && mode == SsrMode.Preferred && http.Features.Get<InertiaPrewarmFeature>() is null)
        {
            // This request is rendered on the client; the page is rendered and cached once its response has been sent. A render already
            // scheduled for the page, or a full refresh budget, leaves it to a later request.
            ScheduleRefresh(http, key, context.PageJson, duration, staleFor, _caching.InvalidationStamp(key, InertiaCaching.SsrTags), behind: true);
            _metrics.RecordOutcome("deferred", "render-behind", _mount);
            http.Inertia().OutputCacheBypass = "render-behind";
            return null;
        }

        return await FillRenderAsync(mode, context, key, duration, staleFor, sequence, miss);
    }

    private async ValueTask<SsrRender?> FillRenderAsync(SsrMode mode, InertiaRootViewContext context, InertiaCacheKey key, TimeSpan duration, TimeSpan staleFor,
        long sequence, InertiaCacheObservation? miss)
    {
        var http = context.HttpContext;
        var started = Stopwatch.GetTimestamp();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        deadline.CancelAfter(_ssr.Timeout);
        var retry = false;
        var handedOff = false;
        try
        {
            if (!BeginRenderFill(key, out var completion))
            {
                var shared = await _metrics.WaitAsync(completion.Task, "ssr", deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
                if (shared is not null && CacheEntry.TryReadRender(shared, _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(), out var filled)) return Cached(filled, scheduleRefresh: false);
                if (!_ssr.Cache.ShareRecovery)
                {
                    if (await _caching.GetRenderAsync(key, deadline.Token) is { } stored) return Cached(stored);
                    _metrics.Retry("ssr");
                    return await RenderAndStoreAsync(null);
                }
                if (!_caching.TryRecover(key, InertiaCaching.SsrTags, ref completion, _admission))
                {
                    shared = await _metrics.WaitAsync(completion.Task, "ssr", deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (shared is not null && CacheEntry.TryReadRender(shared, _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(), out var recovered)) return Cached(recovered, scheduleRefresh: false);
                    if (await _caching.GetRenderAsync(key, deadline.Token) is { } stored) return Cached(stored);
                    return Fail(mode, SsrFailure.RenderError, "render", null, null);
                }
                retry = true;
            }

            try
            {
                if (retry) await InertiaCaching.BackoffAsync(deadline.Token);
                // The miss was read just before the claim: only a store by this instance since then (a fill that ended in between) needs
                // a second read, as for props. Another instance storing in that window costs one extra render, not a stale page.
                if (retry || _caching.WrittenSince(key, sequence))
                {
                    miss = null;
                    if (await _caching.GetRenderAsync(key, deadline.Token) is { } hit) return Cached(hit);
                }
                if (retry) _metrics.Retry("ssr");
                return await RenderAndStoreAsync(completion);
            }
            finally
            {
                if (!handedOff) _caching.EndFill(key, completion);
            }
        }
        catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested)
        {
            return Fail(mode, SsrFailure.Timeout, "timeout", null, null);
        }

        SsrRender Cached(CachedRender hit, bool scheduleRefresh = true)
        {
            if (DevToolsRecorder.Recording && http.Features.Get<DevToolsCapture>() is { } capture)
                capture.RenderOutcome = hit.IsStale ? "stale" : "fresh";
            if (hit.IsStale)
            {
                http.Inertia().OutputCacheBypass = "stale-render";
                if (scheduleRefresh) ScheduleRefresh(http, key, context.PageJson, duration, staleFor, hit.Stamp, behind: false);
            }
            _metrics.RecordOutcome("rendered", hit.IsStale ? "stale" : "cache", _mount);
            return new SsrRender(hit.Head, hit.Body);
        }

        async ValueTask<SsrRender?> RenderAndStoreAsync(TaskCompletionSource<byte[]?>? fill)
        {
            deadline.Token.ThrowIfCancellationRequested();
            var stamp = _caching.InvalidationStamp(key, InertiaCaching.SsrTags);
            var observed = !retry && fill is not null ? miss : null;
            if (observed is null)
            {
                using var stage = _metrics.MeasureCache("ssr-observe", _caching.Store);
                observed = await _caching.ObserveAsync(key, deadline.Token);
            }
            var remaining = _ssr.Timeout;
            if (remaining != Timeout.InfiniteTimeSpan)
            {
                remaining -= Stopwatch.GetElapsedTime(started);
                if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            }

            var selective = _admission is not null && !retry && fill is not null && http.Features.Get<InertiaPrewarmFeature>() is null
                && _ssr.Cache.AdmitOnRepeat!(http);
            var render = await RenderOnServersAsync(mode, context.PageJson, _endpoints, _managed, http.RequestAborted, remaining);
            if (selective && render is not null && !_admission!.Admit(_caching, key, fill!))
            {
                _metrics.Store(key.Kind, "policy", "attempt");
                _metrics.Store(key.Kind, "policy", "rejected", CacheEntry.RenderSize(render.Head.Length, render.Body.Length));
                return render;
            }
            if (render is null) return null;
            // A prewarmed page is done only when its render is stored.
            var deferred = fill is not null && http.Features.Get<InertiaPrewarmFeature>() is null ? _caching.Deferred : null;
            if (deferred is null) return await StoreAsync(key, duration, staleFor, render, http.RequestAborted, fill, stamp, observed);
            var (entry, stored, expiration) = CreateEntry(duration, staleFor, render);
            var cancellation = new CancellationTokenSource();
            var storing = StoreAndEndFillAsync(key, entry, expiration, fill!, stamp, observed, cancellation.Token);
            handedOff = true;
            if (storing.IsCompleted || !deferred.TryAdd([storing], entry.Length, cancellation))
            {
                using (cancellation)
                using (http.RequestAborted.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), cancellation)) await storing;
            }

            return stored;
        }
    }

    // Selects a server, fails over once on a refused connection, and reports the outcome by the page's SSR mode.
    private async ValueTask<SsrRender?> RenderOnServersAsync(SsrMode mode, ReadOnlyMemory<byte> pageJson, SsrEndpoint[] endpoints, bool managed, CancellationToken aborted, TimeSpan? timeout = null, bool sensitive = false)
    {
        using var activity = InertiaDiagnostics.ActivitySource.StartActivity("inertia.ssr");
        var started = Stopwatch.GetTimestamp();
        // An embedded render is bounded by the render deadline only: interrupting it for a disconnected client would cost its worker a
        // new isolate or runtime, and the result is discarded anyway. The wait for a render slot still ends with the request.
        using var deadline = managed && _ssr.EngineFactory is not null
            ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(aborted);
        deadline.CancelAfter(timeout ?? _ssr.Timeout);
        SsrEndpoint? failed = null;
        Attempt? previous = null;
        while (true)
        {
            var endpoint = Select(endpoints, failed, managed, out var probe, out var notReady);
            if (endpoint is null)
            {
                if (previous is { } last)
                {
                    return Complete(mode, activity, started, last, pageJson, sensitive); // no other server can take the render
                }

                Complete(activity, started, null, notReady ? SsrFailure.NotReady : SsrFailure.CircuitOpen);
                return notReady
                    ? Skip(mode, SsrFailure.NotReady, "No managed SSR process is ready.")
                    : Skip(mode, SsrFailure.CircuitOpen, "Every SSR server's circuit is open after repeated failures.");
            }

            if (previous is { } earlier)
            {
                LogAttempt(earlier, sensitive); // failing over to another server
            }

            activity?.SetTag("inertia.ssr.endpoint", endpoint.Name);
            var attempt = await AttemptAsync(endpoint, probe, pageJson, deadline, aborted);
            if (attempt.Render is { } render)
            {
                Complete(activity, started, render, null);
                return render;
            }

            // A refused connection received nothing, so one other server can take the render within the same deadline.
            if (attempt is { Failure: SsrFailure.Connection, Retryable: true } && previous is null && endpoints.Length > 1 && !deadline.IsCancellationRequested)
            {
                failed = endpoint;
                previous = attempt;
                continue;
            }

            return Complete(mode, activity, started, attempt, pageJson, sensitive);
        }
    }

    // The first request to read a stale render renders the page again once its response has been sent; the others serve it meanwhile.
    // With behind, the same for a page with no render yet (render-behind). The page JSON is copied: the response's buffer goes back to the
    // pool when the response ends.
    private void ScheduleRefresh(HttpContext http, InertiaCacheKey key, ReadOnlyMemory<byte> pageJson, TimeSpan duration, TimeSpan staleFor, long stamp, bool behind)
    {
        if (!_caching.TryBeginRefresh(key, out var claim)) return;
        if (_refreshes.TryReserveSsr(pageJson.Length) is not { } reservation)
        {
            _caching.EndRefresh(key, claim);
            return;
        }

        try
        {
            OnCompleted(http, key, claim, pageJson.ToArray(), duration, staleFor, stamp, behind, reservation);
        }
        catch
        {
            reservation.ReleaseIfPending();
            _caching.EndRefresh(key, claim);
            throw;
        }
    }

    // Its own method: the closure would otherwise be allocated on every stale hit, refresh or not.
    private void OnCompleted(HttpContext http, InertiaCacheKey key, long claim, byte[] pageJson, TimeSpan duration, TimeSpan staleFor, long stamp,
        bool behind, InertiaRefreshQueue.SsrReservation reservation)
    {
        Task Refresh(CancellationToken ct) => RefreshAsync(key, pageJson, duration, staleFor, stamp, behind, ct);
        var refresh = (Func<CancellationToken, Task>)Refresh;
        var work = new RefreshWork(ct => reservation.RunAsync(refresh, ct), () =>
        {
            _caching.EndRefresh(key, claim);
            reservation.ReleaseIfPending();
        }, "ssr");
        http.Response.OnCompleted(() =>
        {
            _refreshes.Enqueue(work);
            return Task.CompletedTask;
        });
    }

    private async Task RefreshAsync(InertiaCacheKey key, byte[] pageJson, TimeSpan duration, TimeSpan staleFor, long stamp, bool behind,
        CancellationToken cancellationToken)
    {
        using var work = SsrWorkerWork.Background();
        using var stage = _metrics.MeasureCache("ssr-refresh", _caching.Store);
        // Render-behind fills the key as a request would: a request that misses meanwhile (Required, prewarm) waits for this render, and
        // one already filling it is left to store its own.
        TaskCompletionSource<byte[]?>? fill = null;
        if (behind && !BeginRenderFill(key, out fill)) return;
        try
        {
            // As for props: a render stored fresh since this response read it stale needs no second render. Render-behind: a render
            // stored since the miss (a Required request, another instance) needs none either; a removal since then is caught by the stamp.
            InertiaCacheObservation? observed;
            CachedRender? stored;
            if (_ssr.Cache.CombineReads && _caching.SupportsCombinedReads)
                (stored, observed) = await _caching.ReadRenderAsync(key, true, cancellationToken);
            else
            {
                observed = await _caching.ObserveAsync(key, cancellationToken);
                stored = await _caching.GetRenderAsync(key, cancellationToken);
            }
            if (behind
                    ? stored is not null || stamp != _caching.InvalidationStamp(key, InertiaCaching.SsrTags)
                    : stored is not { IsStale: true, Stamp: var current } || current != stamp)
            {
                return;
            }

            // Preferred: a failed refresh is logged like any fallback, and the stale render stays until it expires.
            if (await RenderOnServersAsync(SsrMode.Preferred, pageJson, _endpoints, _managed, cancellationToken) is { } render)
            {
                (await StoreAsync(key, duration, staleFor, render, cancellationToken, fill, stamp, observed)).Dispose();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _caching.LogRefreshFailure(ex, "an SSR render");
        }
        finally
        {
            if (fill is not null) _caching.EndFill(key, fill);
        }
    }

    private SsrRender? Complete(SsrMode mode, Activity? activity, long started, Attempt attempt, ReadOnlyMemory<byte> pageJson, bool sensitive)
    {
        Complete(activity, started, null, attempt.Failure);
        if (!sensitive && _ssr.OnRenderFailed is { } notify)
        {
            try
            {
                using var page = JsonDocument.Parse(pageJson);
                notify(new SsrRenderFailed
                {
                    Error = Truncate(attempt.Message)!,
                    Type = Truncate(attempt.Type)!,
                    Hint = Truncate(attempt.Hint) ?? "",
                    Timestamp = _timeProvider.GetUtcNow(),
                    Component = page.RootElement.TryGetProperty("component", out var component) ? component.GetString() : null,
                    Url = page.RootElement.TryGetProperty("url", out var url) ? url.GetString() : null,
                    BrowserApi = attempt.Details?.BrowserApi?.Clone(),
                    SourceLocation = attempt.Details?.SourceLocation?.Clone(),
                    Stack = Truncate(attempt.Details?.Stack),
                });
            }
            catch (Exception exception)
            {
                LogFailure(_logger, _ssr.ReduceLogDetails ? null : exception, "notification", "The SSR failure callback failed.", null, null, null);
            }
        }
        if (attempt.Failure == SsrFailure.Overloaded)
        {
            return Skip(mode, SsrFailure.Overloaded, attempt.Message);
        }

        LogAttempt(attempt, sensitive);
        if (sensitive) return Fail(mode, attempt.Failure, attempt.Failure.Name(), null, null);
        return Fail(mode, attempt.Failure, attempt.Type, attempt.Hint, attempt.Inner);
    }

    private void Complete(Activity? activity, long started, SsrRender? render, SsrFailure? failure)
    {
        var outcome = render is not null ? "rendered" : "fallback";
        if (_metrics.SsrDurationEnabled)
        {
            _metrics.RecordSsr(Stopwatch.GetElapsedTime(started).TotalSeconds, outcome, _mount);
        }

        if (render is not null)
        {
            _metrics.RecordOutcome(outcome, "ok", _mount);
        }

        if (activity is not null)
        {
            activity.SetTag("inertia.ssr.outcome", outcome);
            if (failure is { } reason)
            {
                activity.SetTag("inertia.ssr.reason", reason.Name());
            }
        }
    }

    // Probes first (an open circuit whose break elapsed gets one render even while other servers are healthy), then the closed server
    // with the fewest renders in flight, starting at a rotating index so ties spread evenly.
    private SsrEndpoint? Select(SsrEndpoint[] endpoints, SsrEndpoint? exclude, bool managed, out bool probe, out bool notReady)
    {
        probe = false;
        notReady = false;
        var count = endpoints.Length;
        var start = count == 1 ? 0 : (int)(Interlocked.Increment(ref _next) % (uint)count);
        var anyReady = !managed;
        SsrEndpoint? best = null;
        for (var i = 0; i < count; i++)
        {
            var endpoint = endpoints[(start + i) % count];
            if (ReferenceEquals(endpoint, exclude) || (managed && endpoint.Instance is { } instance && !_nodeProcess.IsInstanceReady(instance)))
            {
                continue;
            }

            anyReady = true;
            if (endpoint.Breaker.TryBeginProbe())
            {
                probe = true;
                return endpoint;
            }

            if (endpoint.Breaker.IsClosed && (best is null || Volatile.Read(ref endpoint.InFlight) < Volatile.Read(ref best.InFlight)))
            {
                best = endpoint;
            }
        }

        notReady = !anyReady;
        return best;
    }

    private async ValueTask<Attempt> AttemptAsync(SsrEndpoint endpoint, bool probe, ReadOnlyMemory<byte> pageJson, CancellationTokenSource deadline, CancellationToken aborted)
    {
        Interlocked.Increment(ref endpoint.InFlight);
        RateLimitLease? lease = null;
        try
        {
            if (endpoint.Limiter is { } limiter)
            {
                lease = limiter.AttemptAcquire();
                if (!lease.IsAcquired)
                {
                    lease.Dispose();
                    lease = await WaitForSlotAsync(limiter, deadline.Token, aborted);
                    if (lease is null)
                    {
                        endpoint.Breaker.RecordNeutral(probe);
                        return new Attempt(SsrFailure.Overloaded, "overloaded", $"No free SSR render slot on {endpoint.DisplayUrl}.");
                    }
                }
            }

            _metrics.SsrStarted();
            var managedInstance = _ssr.NodeProcess is not null && endpoint.Instance is not null;
            // The process that answers must be the one that announced itself: one that stopped meanwhile (its unauthenticated
            // /shutdown) could have handed its port to another local process.
            var generation = managedInstance ? _nodeProcess.ProcessOf(endpoint.Instance!.Value) : null;
            if (managedInstance) SsrWorkerMetrics.State(_ssr, "managed", "busy", 1);
            Attempt attempt;
            try
            {
                attempt = _ssr.EngineFactory is not null && endpoint.Instance is not null
                    ? await RenderOnEngineAsync(pageJson, deadline, aborted)
                    : SsrHttp.IsSupported && _httpClients is not null
                        ? await SendAsync(endpoint, pageJson, deadline, aborted) // the dev server renders in Development
                        : new Attempt(SsrFailure.Connection, "connection",
                            $"SSR over HTTP is turned off (<InertiaSsrHttp>false</InertiaSsrHttp>), so {endpoint.DisplayUrl} is not called.");
            }
            finally
            {
                if (managedInstance) SsrWorkerMetrics.State(_ssr, "managed", "busy", -1);
                _metrics.SsrEnded();
            }

            if (managedInstance && attempt.Render is { } unverified
                && (generation is null || !_nodeProcess.IsGenerationReady(endpoint.Instance!.Value, generation)))
            {
                unverified.Dispose();
                attempt = new Attempt(SsrFailure.NotReady, "not-ready", $"The managed SSR process at {endpoint.DisplayUrl} stopped during the render.");
            }

            if (attempt.Render is not null || attempt.Failure.ServerResponded())
            {
                endpoint.Breaker.RecordSuccess(probe);
            }
            else if (attempt.Failure.IsSystemic())
            {
                endpoint.Breaker.RecordFailure(probe);
            }
            else
            {
                endpoint.Breaker.RecordNeutral(probe);
            }

            return attempt;
        }
        catch
        {
            endpoint.Breaker.RecordNeutral(probe); // the client aborted
            throw;
        }
        finally
        {
            lease?.Dispose();
            Interlocked.Decrement(ref endpoint.InFlight);
        }
    }

    // A visitor waits for a slot within both the queue timeout and the render deadline. Background work (prewarm, refreshes, render-behind)
    // has no visitor waiting on it, so it waits up to the render deadline.
    private async ValueTask<RateLimitLease?> WaitForSlotAsync(SsrWorkerLimiter limiter, CancellationToken deadline, CancellationToken aborted)
    {
        var queued = Stopwatch.GetTimestamp();
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(deadline, aborted);
        if (SsrWorkerWork.Class is null) wait.CancelAfter(_ssr.Concurrency.QueueTimeout);
        try
        {
            var lease = await limiter.AcquireAsync(1, wait.Token);
            if (lease.IsAcquired) return lease;
            lease.Dispose();
        }
        catch (OperationCanceledException) when (!aborted.IsCancellationRequested) { }
        finally
        {
            if (_metrics.QueueDurationEnabled) _metrics.RecordQueue(Stopwatch.GetElapsedTime(queued).TotalSeconds);
        }
        return null;
    }

    // Shared: the client only reads it to write the request header.
    private static readonly MediaTypeHeaderValue JsonContentType = new("application/json") { CharSet = "utf-8" };

    private async ValueTask<Attempt> SendAsync(SsrEndpoint endpoint, ReadOnlyMemory<byte> pageJson, CancellationTokenSource deadline, CancellationToken aborted)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.RenderUri ?? new Uri(endpoint.RenderUrl, UriKind.RelativeOrAbsolute)) { Content = new ReadOnlyMemoryContent(pageJson) };
            if (_mount is not null) request.Options.Set(SsrHttpTransport.MountKey, _mount);
            request.Content.Headers.ContentType = JsonContentType;
            HttpResponseMessage response;
            try
            {
                response = await (_httpClient ??= _httpClients!.CreateClient(HttpClientName)).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            }
            catch (HttpRequestException ex)
            {
                // Only a failed connect means the server never saw the render. A response that ended early may be a render that crashed
                // the server: sending it to another one would crash that one too.
                return new Attempt(SsrFailure.Connection, "connection", $"Could not reach the SSR server at {endpoint.DisplayUrl}: {ex.Message}", Inner: ex,
                    Retryable: ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError);
            }

            using (response)
            {
                var length = response.Content.Headers.ContentLength;
                if (length > _ssr.MaxResponseBytes) throw new SsrResponseTooLargeException(_ssr.MaxResponseBytes);
                using var stream = new SsrResponseStream(await response.Content.ReadAsStreamAsync(deadline.Token), _ssr.MaxResponseBytes);
                if (!response.IsSuccessStatusCode)
                {
                    return await FailedResponseAsync((int)response.StatusCode, stream, deadline.Token);
                }

                // The bounded body goes into a pooled buffer and head/body are unescaped once into a pooled UTF-8 array that the root view
                // writes as-is: no UTF-16 strings (twice the size), no per-render allocation of the body and no re-encoding on the way out.
                using var buffer = new PooledBufferWriter(InitialBufferSize(length));
                byte[]? extra = null;
                while (true)
                {
                    // A zero-byte read into an empty buffer cannot distinguish EOF from a full buffer. A chunked response grows the buffer
                    // instead: a 1-byte read would refill the connection's 4 KiB buffer and every later read would copy through it.
                    var remaining = buffer.FreeMemory;
                    if (remaining.IsEmpty && length is null)
                    {
                        if (buffer.WrittenMemory.Length == PooledBufferWriter.MaxPooledLength) break;
                        remaining = buffer.GetMemory(1);
                    }
                    if (remaining.IsEmpty)
                    {
                        extra ??= new byte[1];
                        if (await stream.ReadAsync(extra, deadline.Token) == 0) break;
                        buffer.GetSpan(1)[0] = extra[0];
                        buffer.Advance(1);
                        continue;
                    }

                    var read = await stream.ReadAsync(remaining, deadline.Token);
                    if (read == 0) break;
                    buffer.Advance(read);
                }

                using var joined = length is null && buffer.WrittenMemory.Length == PooledBufferWriter.MaxPooledLength
                    ? await ReadTailAsync(buffer.WrittenMemory, stream, deadline.Token).ConfigureAwait(false) : null;
                _metrics.RecordResponseSize((joined ?? buffer).WrittenMemory.Length);
                // The stock server's JSON, or the embedded engines' HTML framing from a server that skips JSON.stringify.
                return ParseBufferedRender(joined ?? buffer) is { } page
                    ? page.Body.Length > 0 ? new Attempt(page) : Invalid(page)
                    : new Attempt(SsrFailure.InvalidResponse, "response", "The SSR server returned an empty or invalid response.");
            }
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            throw;
        }
        catch (SsrResponseTooLargeException ex)
        {
            return new Attempt(SsrFailure.ResponseTooLarge, "response-too-large", ex.Message, Inner: ex);
        }
        catch (OperationCanceledException ex) when (!deadline.IsCancellationRequested)
        {
            return new Attempt(SsrFailure.Connection, "connection", $"Connecting to the SSR server at {endpoint.DisplayUrl} exceeded Ssr.ConnectTimeout.", Inner: ex, Retryable: true);
        }
        catch (OperationCanceledException ex)
        {
            return new Attempt(SsrFailure.Timeout, "timeout", $"The SSR server at {endpoint.DisplayUrl} did not respond within {_ssr.Timeout}.", Inner: ex);
        }
        catch (HttpRequestException ex)
        {
            return new Attempt(SsrFailure.Connection, "connection", $"The connection to the SSR server at {endpoint.DisplayUrl} failed: {ex.Message}", Inner: ex);
        }
        catch (Exception ex) when (ex is not InertiaSsrException)
        {
            // e.g. a malformed URL; SSR problems never take the page down unless the page requires SSR.
            return new Attempt(SsrFailure.Unknown, "unknown", $"SSR request to {endpoint.DisplayUrl} failed: {ex.Message}", Inner: ex);
        }

        static Attempt Invalid(SsrRender page)
        {
            page.Dispose();
            return new Attempt(SsrFailure.InvalidResponse, "response", "The SSR server returned an empty or invalid response.");
        }
    }

    private async ValueTask<Attempt> RenderOnEngineAsync(ReadOnlyMemory<byte> pageJson, CancellationTokenSource deadline, CancellationToken aborted)
    {
        if (_nodeProcess.Engine is not { } engine)
        {
            return new Attempt(SsrFailure.Unknown, "unknown", "The embedded SSR renderer has not started.");
        }

        SsrEngineResult result;
        try
        {
            result = await engine.RenderAsync(pageJson, deadline.Token);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            return new Attempt(SsrFailure.Timeout, "timeout", $"The {engine.Name} renderer did not finish within {_ssr.Timeout}.", Inner: ex);
        }
        catch (Exception ex)
        {
            return new Attempt(SsrFailure.Unknown, "unknown", $"The {engine.Name} renderer failed: {ex.Message}", Inner: ex);
        }

        if (aborted.IsCancellationRequested)
        {
            result.Render?.Dispose();
            aborted.ThrowIfCancellationRequested();
        }

        if (result.Render is { } render)
        {
            _metrics.RecordResponseSize(render.Head.Length + render.Body.Length);
            if (render.Head.Length + (long)render.Body.Length > _ssr.MaxResponseBytes)
            {
                render.Dispose();
                var ex = new SsrResponseTooLargeException(_ssr.MaxResponseBytes);
                return new Attempt(SsrFailure.ResponseTooLarge, "response-too-large", ex.Message, Inner: ex);
            }

            if (render.Body.Length > 0) return new Attempt(render);
            render.Dispose();
            return new Attempt(SsrFailure.InvalidResponse, "response", $"The {engine.Name} renderer returned an empty or invalid page.");
        }

        var message = result.Message ?? $"The {engine.Name} renderer failed.";
        return result.Failure switch
        {
            SsrFailure.RenderError => new Attempt(SsrFailure.RenderError, "render", message,
                Details: new SsrError(message, "render", null, null, null, result.Stack)),
            SsrFailure.Timeout when deadline.IsCancellationRequested =>
                new Attempt(SsrFailure.Timeout, "timeout", $"The {engine.Name} renderer did not finish within {_ssr.Timeout}."),
            var failure => new Attempt(failure, failure.Name(), message),
        };
    }

    // At exactly the pool limit use the existing single-byte EOF probe rather than an unpooled array.
    private static int InitialBufferSize(long? contentLength) => contentLength switch
    {
        null => 16 * 1024,
        PooledBufferWriter.MaxPooledLength => PooledBufferWriter.MaxPooledLength,
        var length => (int)Math.Clamp(length.Value + 1, 1, 64 * 1024 * 1024),
    };

    // A full pooled buffer may already be the whole chunked response. Avoid doubling unpooled arrays
    // to find EOF. Collect the bounded tail, then make one exact-sized array the render can keep.
    private static async ValueTask<PooledBufferWriter?> ReadTailAsync(ReadOnlyMemory<byte> prefix, SsrResponseStream stream,
        CancellationToken token)
    {
        const int Block = 256 * 1024;
        var blocks = new List<byte[]>();
        var length = prefix.Length;
        try
        {
            while (true)
            {
                var block = ArrayPool<byte>.Shared.Rent(Block);
                blocks.Add(block);
                var count = await stream.ReadAtLeastAsync(block.AsMemory(0, Block), Block, false, token).ConfigureAwait(false);
                length = checked(length + count);
                if (count < Block) break;
            }

            if (length == prefix.Length) return null;
            token.ThrowIfCancellationRequested();
            var joined = new PooledBufferWriter(length);
            prefix.CopyTo(joined.GetMemory(prefix.Length));
            joined.Advance(prefix.Length);
            foreach (var block in blocks)
            {
                var count = Math.Min(Block, length - joined.WrittenMemory.Length);
                if (count == 0) break;
                block.AsSpan(0, count).CopyTo(joined.GetSpan(count));
                joined.Advance(count);
            }
            return joined;
        }
        finally
        {
            foreach (var block in blocks) ArrayPool<byte>.Shared.Return(block, clearArray: true);
        }
    }

    internal static SsrRender? ParseBufferedRender(PooledBufferWriter buffer)
    {
        var data = buffer.WrittenMemory;
        // Only unpooled responses can outlive the writer. Limit slack retained by a slow response.
        if (data.Length > PooledBufferWriter.MaxPooledLength && buffer.FreeMemory.Length <= data.Length / 8)
        {
            if (data.Span[0] == 0)
            {
                var length = EmbeddedHeadLength(data.Span);
                return length < 0 ? null : new SsrRender(data.Slice(5, length), data[(5 + length)..]);
            }

            // A plain stock response can use the body verbatim. Escapes, other shapes and even
            // an extra quote go through the full parser, which still checks the entire document.
            ReadOnlySpan<byte> prefix = "{\"head\":[],\"body\":\""u8;
            if (data.Span.StartsWith(prefix) && data.Span.EndsWith("\"}"u8))
            {
                var body = data[prefix.Length..^2];
                if (FastRender.IsPlain(body.Span))
                    return System.Text.Unicode.Utf8.IsValid(body.Span) ? new SsrRender(default, body) : null;
            }
        }

        return ParseEmbeddedRender(data.Span);
    }

    /// <summary>
    /// Reads an embedded engine's output: the JSON text <see cref="ParseRender"/> takes, or, when the bundle returned a
    /// <c>{head, body}</c> object, 0x00, the head's UTF-8 length (u32, little endian), the head entries joined with <c>\n</c>, then the
    /// body. JSON never starts with 0x00. Null when the output is malformed or not valid UTF-8.
    /// </summary>
    internal static SsrRender? ParseEmbeddedRender(ReadOnlySpan<byte> output)
    {
        if (output.IsEmpty || output[0] != 0) return ParseRender(output);
        var headLength = EmbeddedHeadLength(output);
        if (headLength < 0) return null;
        var html = output[5..];
        var rented = PooledBufferWriter.Rent(Math.Max(html.Length, 1));
        html.CopyTo(rented);
        return new SsrRender(rented, ..headLength, headLength..html.Length);
    }

    private static int EmbeddedHeadLength(ReadOnlySpan<byte> output)
    {
        if (output.Length < 5) return -1;
        var length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(output.Slice(1, 4));
        var html = output[5..];
        if (length > (uint)html.Length) return -1;
        var split = (int)length;
        return System.Text.Unicode.Utf8.IsValid(html[..split]) && System.Text.Unicode.Utf8.IsValid(html[split..]) ? split : -1;
    }

    /// <summary>
    /// Reads <c>{"head": string[], "body": string}</c> into UTF-8 HTML in one pooled array: head entries joined with <c>\n</c>, then the
    /// body. Unescaping only shrinks, so the array never needs more than the JSON's length. Null when the JSON is malformed, not an object,
    /// or not valid UTF-8. The caller disposes the result to return the array.
    /// </summary>
    internal static SsrRender? ParseRender(ReadOnlySpan<byte> json)
    {
        var output = PooledBufferWriter.Rent(Math.Max(json.Length, 1));
        try
        {
            // The stock server's shape ({"head": [strings], "body": string}) skips Utf8JsonReader, whose escaped-string scan is byte by byte.
            if (FastRender.TryParse(json, output, out var fastHead, out var fastBody))
            {
                if (!System.Text.Unicode.Utf8.IsValid(output.AsSpan(fastHead)) || !System.Text.Unicode.Utf8.IsValid(output.AsSpan(fastBody))) return null;
                var fast = new SsrRender(output, fastHead, fastBody);
                output = null;
                return fast;
            }

            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            var written = 0;
            Range head = default, body = default;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("body"u8))
                {
                    reader.Read();
                    body = reader.TokenType == JsonTokenType.String ? Unescape(ref reader, output, ref written) : default;
                    reader.Skip();
                }
                else if (reader.ValueTextEquals("head"u8))
                {
                    reader.Read();
                    head = reader.TokenType == JsonTokenType.StartArray ? ReadHead(ref reader, output, ref written) : default;
                    reader.Skip();
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (reader.TokenType != JsonTokenType.EndObject || reader.Read()
                || !System.Text.Unicode.Utf8.IsValid(output.AsSpan(head)) || !System.Text.Unicode.Utf8.IsValid(output.AsSpan(body)))
            {
                return null;
            }

            var render = new SsrRender(output, head, body);
            output = null;
            return render;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) // InvalidOperationException: an unpaired \uD800 escape
        {
            return null;
        }
        finally
        {
            if (output is not null)
            {
                PooledBufferWriter.Return(output);
            }
        }
    }

    // Accepts only the plain shape; anything else (other keys, non-string head entries, surrogate escapes, control characters,
    // malformed input) returns false and the Utf8JsonReader path decides.
    private static class FastRender
    {
        private static readonly SearchValues<byte> Special = SearchValues.Create([.. Enumerable.Range(0, 0x20).Select(b => (byte)b), (byte)'"', (byte)'\\']);

        internal static bool IsPlain(ReadOnlySpan<byte> body) => !body.ContainsAny(Special);

        public static bool TryParse(ReadOnlySpan<byte> json, byte[] output, out Range head, out Range body)
        {
            head = body = default;
            var written = 0;
            var pos = Ws(json, 0);
            if (pos >= json.Length || json[pos++] != '{') return false;
            pos = Ws(json, pos);
            if (pos < json.Length && json[pos] == '}') return Ws(json, pos + 1) == json.Length;
            while (true)
            {
                if (pos >= json.Length || json[pos++] != '"') return false;
                var end = json[pos..].IndexOfAny((byte)'"', (byte)'\\');
                if (end < 0 || json[pos + end] != '"') return false;
                var key = json.Slice(pos, end);
                pos = Ws(json, pos + end + 1);
                if (pos >= json.Length || json[pos++] != ':') return false;
                pos = Ws(json, pos);
                if (pos >= json.Length) return false;
                if (key.SequenceEqual("body"u8))
                {
                    if (json[pos++] != '"') return false;
                    var start = written;
                    if (!String(json, ref pos, output, ref written)) return false;
                    body = start..written;
                }
                else if (key.SequenceEqual("head"u8))
                {
                    if (json[pos++] != '[') return false;
                    var start = written;
                    pos = Ws(json, pos);
                    if (pos < json.Length && json[pos] == ']') pos++;
                    else
                    {
                        while (true)
                        {
                            if (pos >= json.Length || json[pos++] != '"') return false;
                            if (written > start) output[written++] = (byte)'\n';
                            if (!String(json, ref pos, output, ref written)) return false;
                            pos = Ws(json, pos);
                            if (pos >= json.Length) return false;
                            var c = json[pos++];
                            if (c == ']') break;
                            if (c != ',') return false;
                            pos = Ws(json, pos);
                        }
                    }

                    head = start..written;
                }
                else return false;

                pos = Ws(json, pos);
                if (pos >= json.Length) return false;
                var next = json[pos++];
                if (next == '}') return Ws(json, pos) == json.Length;
                if (next != ',') return false;
                pos = Ws(json, pos);
            }
        }

        private static int Ws(ReadOnlySpan<byte> json, int pos)
        {
            while (pos < json.Length && json[pos] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r') pos++;
            return pos;
        }

        // pos is just past the opening quote; on success it is just past the closing one.
        private static bool String(ReadOnlySpan<byte> json, ref int pos, byte[] output, ref int written)
        {
            while (true)
            {
                // Scan and copy 16 bytes at a time: written <= pos always (unescaping shrinks), so the store stays inside output.
                while (true)
                {
                    if (pos + 16 > json.Length)
                    {
                        var tail = json[pos..].IndexOfAny(Special);
                        if (tail < 0) return false;
                        json.Slice(pos, tail).CopyTo(output.AsSpan(written));
                        written += tail;
                        pos += tail;
                        break;
                    }

                    var v = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(json), (nuint)pos);
                    v.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(output), (nuint)written);
                    var mask = (Vector128.Equals(v, Vector128.Create((byte)'"'))
                        | Vector128.Equals(v, Vector128.Create((byte)'\\'))
                        | Vector128.LessThan(v, Vector128.Create((byte)0x20))).ExtractMostSignificantBits();
                    if (mask == 0)
                    {
                        pos += 16;
                        written += 16;
                        continue;
                    }

                    var at = BitOperations.TrailingZeroCount(mask);
                    pos += at;
                    written += at;
                    break;
                }

                var c = json[pos];
                if (c == '"')
                {
                    pos++;
                    return true;
                }

                if (c != '\\' || pos + 1 >= json.Length) return false;
                byte value;
                switch (json[pos + 1])
                {
                    case (byte)'"': value = (byte)'"'; break;
                    case (byte)'\\': value = (byte)'\\'; break;
                    case (byte)'/': value = (byte)'/'; break;
                    case (byte)'b': value = 8; break;
                    case (byte)'f': value = 12; break;
                    case (byte)'n': value = 10; break;
                    case (byte)'r': value = 13; break;
                    case (byte)'t': value = 9; break;
                    case (byte)'u':
                        if (pos + 6 > json.Length || !System.Buffers.Text.Utf8Parser.TryParse(json.Slice(pos + 2, 4), out ushort code, out var used, 'X') || used != 4
                            || char.IsSurrogate((char)code)) return false;
                        written += new Rune(code).EncodeToUtf8(output.AsSpan(written));
                        pos += 6;
                        continue;
                    default: return false;
                }

                output[written++] = value;
                pos += 2;
            }
        }
    }

    private static Range Unescape(ref Utf8JsonReader reader, byte[] output, ref int written)
    {
        var start = written;
        written += reader.ValueIsEscaped ? reader.CopyString(output.AsSpan(written)) : Copy(reader.ValueSpan, output.AsSpan(written));
        return start..written;

        static int Copy(ReadOnlySpan<byte> value, Span<byte> destination)
        {
            value.CopyTo(destination);
            return value.Length;
        }
    }

    // Each entry's quotes and comma in the JSON leave room for the joining newline.
    private static Range ReadHead(ref Utf8JsonReader reader, byte[] output, ref int written)
    {
        var start = written;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                reader.Skip();
                continue;
            }

            if (written > start)
            {
                output[written++] = (byte)'\n';
            }

            Unescape(ref reader, output, ref written);
        }

        return start..written;
    }

    private SsrEndpoint[] DevEndpoints(string origin)
    {
        if (_dev is { } dev && dev[0].RenderUrl.StartsWith(origin, StringComparison.Ordinal) && dev[0].RenderUrl.Length == origin.Length + "/__inertia_ssr".Length)
        {
            return dev;
        }

        dev = [new SsrEndpoint("dev", origin, "/__inertia_ssr", null, _ssr, _timeProvider, _metrics)];
        _dev = dev;
        return dev;
    }

    private IEnumerable<System.Diagnostics.Metrics.Measurement<int>> ObserveCircuits()
    {
        foreach (var endpoint in _endpoints)
        {
            yield return CircuitState(endpoint.Breaker.State, endpoint.Name);
        }

        if (_dev is { } dev)
        {
            yield return CircuitState(dev[0].Breaker.State, "dev");
        }
    }

    private System.Diagnostics.Metrics.Measurement<int> CircuitState(SsrCircuitState state, string endpoint) => _mount is null
        ? new((int)state, new KeyValuePair<string, object?>("inertia.ssr.endpoint", endpoint))
        : new((int)state, new KeyValuePair<string, object?>("inertia.ssr.endpoint", endpoint), new KeyValuePair<string, object?>(InertiaMetrics.MountTag, _mount));

    /// <summary>Matches the request path against exact entries and entries ending in <c>*</c> (prefix match).</summary>
    internal static bool IsExcluded(IList<string> patterns, string? path)
    {
        path ??= "/";
        foreach (var pattern in patterns)
        {
            if (pattern.EndsWith('*') ? path.StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase) : string.Equals(path, pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask<Attempt> FailedResponseAsync(int status, Stream body, CancellationToken cancellationToken)
    {
        SsrError? error = null;
        try
        {
            error = await JsonSerializer.DeserializeAsync(body, InertiaJsonContext.Default.SsrError, cancellationToken);
        }
        catch (JsonException)
        {
            await body.CopyToAsync(Stream.Null, cancellationToken); // drain within the size limit
        }

        // A structured error is the renderer reporting one page's problem (a component threw); anything else is the server or a proxy.
        return error is { Error: not null } or { Type: not null }
            ? new Attempt(SsrFailure.RenderError, error.Type ?? "render", error.Error ?? $"The SSR server responded with HTTP {status}.", error.Hint, Details: error)
            : new Attempt(SsrFailure.Http, "http", $"The SSR server responded with HTTP {status}.");
    }

    private SsrRender? Skip(SsrMode mode, SsrFailure failure, string message, bool log = true)
    {
        _metrics.RecordOutcome(mode == SsrMode.Required ? "error" : "fallback", failure.Name(), _mount);
        if (log && ShouldLogSkip(failure, out var suppressed))
        {
            LogSkipped(_logger, failure.Name(), _ssr.ReduceLogDetails ? "(omitted)" : LogText(message)!, suppressed);
        }

        return mode == SsrMode.Required ? throw new InertiaSsrException(PublicFailureMessage(failure), failure.Name()) : null;
    }

    private SsrRender? Fail(SsrMode mode, SsrFailure failure, string type, string? hint, Exception? inner)
    {
        _metrics.RecordOutcome(mode == SsrMode.Required ? "error" : "fallback", failure.Name(), _mount);
        return mode == SsrMode.Required
            ? throw new InertiaSsrException(PublicFailureMessage(failure), Truncate(type), Truncate(hint), inner)
            : null;
    }

    private static string PublicFailureMessage(SsrFailure failure) => $"Inertia SSR failed ({failure.Name()}). See application logs for details.";

    private void LogAttempt(Attempt attempt, bool sensitive)
    {
        if (sensitive || _ssr.ReduceLogDetails) LogFailure(_logger, null, "render", "(omitted)", null, null, null);
        else LogFailure(_logger, attempt.Inner, LogText(attempt.Type)!, LogText(attempt.Message)!, LogText(attempt.Hint),
            LogText(attempt.Details?.BrowserApi?.ToString()), LogText(attempt.Details?.SourceLocation?.ToString()));
    }

    // SSR error text comes from the renderer and can be large (stack traces, serialized props): logs keep the first 2 KB.
    internal static string? Truncate(string? text) => text is { Length: > MaxLoggedChars } ? string.Concat(text.AsSpan(0, MaxLoggedChars), "…") : text;

    // Renderer text in a log entry: bounded, and on one line, so it cannot forge entries in line-based log sinks.
    internal static string? LogText(string? text) => text is null ? null : EmbeddedSsrConsole.SingleLine(Truncate(text)!);

    // Repeating skip reasons (no process ready, open circuit, overload) are logged at most once per 30 seconds each, with a count.
    private bool ShouldLogSkip(SsrFailure failure, out int suppressed)
    {
        var index = (int)failure;
        var now = _timeProvider.GetTimestamp();
        var next = Volatile.Read(ref _nextSkipLog[index]);
        if (next != 0 && now < next)
        {
            Interlocked.Increment(ref _suppressedSkips[index]);
            suppressed = 0;
            return false;
        }

        var due = now + (long)(SkipLogInterval.TotalSeconds * _timeProvider.TimestampFrequency);
        if (Interlocked.CompareExchange(ref _nextSkipLog[index], due, next) != next)
        {
            Interlocked.Increment(ref _suppressedSkips[index]);
            suppressed = 0;
            return false;
        }

        suppressed = Interlocked.Exchange(ref _suppressedSkips[index], 0);
        return true;
    }

    // Keeps a copy of the render in a cache entry of its own and hands out the copy, so the pooled array goes back at once.
    private async ValueTask<SsrRender> StoreAsync(InertiaCacheKey key, TimeSpan duration, TimeSpan staleFor, SsrRender render, CancellationToken cancellationToken,
        TaskCompletionSource<byte[]?>? fill = null, long? stamp = null, InertiaCacheObservation? observed = null)
    {
        // A claimed fill still needs an owned copy for its waiters even when the store cannot retain it.
        if (fill is null && _caching.Store is MemoryInertiaCacheStore memory && !memory.Fits(key, CacheEntry.RenderSize(render.Head.Length, render.Body.Length), InertiaCaching.SsrTags))
        {
            _metrics.Store(key.Kind, "memory", "attempt");
            _metrics.Store(key.Kind, "memory", "rejected", CacheEntry.RenderSize(render.Head.Length, render.Body.Length));
            return render;
        }
        var (entry, stored, expiration) = CreateEntry(duration, staleFor, render);
        if (await _caching.SetAsync(key, entry, expiration, InertiaCaching.SsrTags, cancellationToken, stamp, observed: observed))
        {
            fill?.SetResult(entry);
        }
        return stored;
    }

    // The entry to store, and the render as read back from it, which outlives the rented original.
    private (byte[] Entry, SsrRender Stored, TimeSpan Expiration) CreateEntry(TimeSpan duration, TimeSpan staleFor, SsrRender render)
    {
        var expiration = InertiaCaching.Expiration(duration, staleFor);
        var (freshUntil, expiresAt) = _caching.Times(duration, expiration);
        var entry = CacheEntry.CreateRender(render.Head.Span, render.Body.Span, freshUntil, expiresAt, out var stored);
        render.Dispose();
        return (entry, new SsrRender(stored.Head, stored.Body), expiration);
    }

    // The claim lasts through storage, as for props.
    private async Task StoreAndEndFillAsync(InertiaCacheKey key, byte[] entry, TimeSpan expiration, TaskCompletionSource<byte[]?> fill, long stamp,
        InertiaCacheObservation? observed, CancellationToken cancellationToken)
    {
        try
        {
            if (await _caching.SetAsync(key, entry, expiration, InertiaCaching.SsrTags, cancellationToken, stamp, observed: observed)) fill.SetResult(entry);
        }
        finally
        {
            _caching.EndFill(key, fill);
        }
    }

    public void Dispose()
    {
        foreach (var endpoint in _endpoints)
        {
            endpoint.Dispose();
        }

        _dev?[0].Dispose();
    }

    private readonly record struct Attempt(
        SsrFailure Failure,
        string Type,
        string Message,
        string? Hint = null,
        Exception? Inner = null,
        SsrError? Details = null,
        bool Retryable = false)
    {
        public Attempt(SsrRender render)
            : this(default, "", "")
        {
            Render = render;
        }

        public SsrRender? Render { get; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inertia SSR failed ({Type}), falling back to client-side rendering: {Error} Hint: {Hint} Browser API: {BrowserApi} Source: {SourceLocation}")]
    private static partial void LogFailure(ILogger logger, Exception? exception, string type, string error, string? hint, string? browserApi, string? sourceLocation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Inertia SSR skipped ({Reason}), rendering on the client: {Detail} ({Suppressed} similar skips not logged since the last message)")]
    private static partial void LogSkipped(ILogger logger, string reason, string detail, int suppressed);
}
