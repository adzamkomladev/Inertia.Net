using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// Requests pages through the app's own pipeline so their server-rendered HTML is in the SSR cache before the first visitor asks for
/// them, for instance right after a deploy. The paths in <see cref="SsrCacheOptions.PrewarmPaths"/> are requested once the app has
/// started; this service requests others on demand.
/// </summary>
/// <remarks>
/// Each path is requested as an anonymous visitor would: an HTML <c>GET</c> with no cookies, carrying the header
/// <c>X-Inertia-Prewarm: 1</c>, two at a time. It renders during the request even with <see cref="SsrCacheOptions.RenderBehind"/>.
/// Only pages whose JSON is the same for every anonymous visitor are then served from the cache. A path that fails or redirects is
/// logged and the others still run.
/// </remarks>
public interface IInertiaSsrPrewarmer
{
    /// <summary>
    /// Requests each distinct URL in <paramref name="paths"/>, two at a time. Only responses with SSR caching enabled are rendered.
    /// </summary>
    /// <exception cref="ArgumentException">A URL is not an app-relative path with an optional query and no fragment.</exception>
    /// <exception cref="InvalidOperationException">The app has not built its request pipeline yet.</exception>
    Task WarmAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
}

/// <summary>Marks a prewarm request: the SSR gateway renders it during the request even with render-behind.</summary>
internal sealed class InertiaPrewarmFeature
{
    public static readonly InertiaPrewarmFeature Instance = new();

    internal SsrPrewarmAttempt? Attempt { get; init; }
}

/// <summary>
/// Captures the app's pipeline (as the outermost startup filter it adds a middleware that only records the rest of the pipeline),
/// warms <see cref="SsrCacheOptions.PrewarmPaths"/> of every mount once the app has started and its managed SSR processes are ready,
/// and serves <see cref="IInertiaSsrPrewarmer"/>.
/// </summary>
internal sealed partial class SsrPrewarmer(IServiceProvider services, IOptionsMonitor<InertiaOptions> options, ILogger<SsrPrewarmer> logger)
    : IInertiaSsrPrewarmer, IInertiaSsrPrewarmDiagnostics, IStartupFilter, IHostedService, IDisposable
{
    internal const string Header = "X-Inertia-Prewarm";
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(60);

    private readonly CancellationTokenSource _stopping = new();
    private RequestDelegate? _pipeline;
    private Task? _warming;
    private SsrPrewarmScheduler? _scheduler;
    private int _disposed;

    public IReadOnlyList<SsrPrewarmStatus> GetStatus() => _scheduler?.GetStatus() ?? [];

    // shortcut: startup filters registered before AddInertia (the host's host filtering and forwarded headers among them) wrap this one,
    // so prewarm requests skip them; being outermost would make host filtering reject prewarm on apps that restrict AllowedHosts. Send
    // prewarm through the server instead if an app needs those filters on warm requests.
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(rest =>
        {
            _pipeline = rest;
            return rest; // nothing runs per request
        });
        next(app);
    };

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (InertiaTypeScriptWriter.IsGenerateOnly) return Task.CompletedTask;
        var mounts = Mounts().Where(name => options.Get(name).Ssr is { Mode: not SsrMode.Disabled, Cache.PrewarmPaths.Count: > 0 }).ToArray();
        if (mounts.Length == 0) return Task.CompletedTask;
        services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() =>
        {
            var (scheme, host) = Origin();
            var origin = new Uri($"{scheme}://{host}");
            var targets = mounts.SelectMany(name =>
            {
                var cache = options.Get(name).Ssr.Cache;
                return cache.PrewarmPaths.Distinct(StringComparer.Ordinal)
                    .Select(path => new SsrPrewarmScheduler.Target(name, cache.PrewarmOrigin ?? origin, path, cache));
            }).ToArray();
            _scheduler = new SsrPrewarmScheduler(services, targets, options.CurrentValue.Ssr.Cache.PrewarmConcurrency, VisitAsync);
            var stopping = _stopping.Token;
            _warming = Task.Run(() => RunAsync(_scheduler, stopping));
        });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        if (_warming is { } warming)
        {
            await warming.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>The startup warm-up of <see cref="SsrCacheOptions.PrewarmPaths"/>; completed when there is none.</summary>
    internal Task Warming => _scheduler?.InitialPass.Task ?? Task.CompletedTask;

    private HashSet<string> Mounts() => services.GetService<InertiaMounts>()?.Names ?? [Options.DefaultName];

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping.Cancel();
        _stopping.Dispose();
    }

    private async Task RunAsync(SsrPrewarmScheduler scheduler, CancellationToken stopping)
    {
        try
        {
            await WaitForSsrAsync(stopping);
            await scheduler.RunAsync(stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogWarmFailed(logger, options.CurrentValue.Ssr.ReduceLogDetails ? null : ex, "(all)", null);
        }
        finally
        {
            scheduler.InitialPass.TrySetResult();
        }
    }

    private async Task VisitAsync(SsrPrewarmScheduler.Target target, SsrPrewarmAttempt attempt, CancellationToken token)
    {
        var status = await RequestAsync(_pipeline!, services.GetRequiredService<IHttpContextFactory>(),
            target.Origin.Scheme, target.Origin.Authority, target.Path, token, new InertiaPrewarmFeature { Attempt = attempt });
        if (status is >= 200 and < 300)
        {
            if (attempt.Publish is { } publish && attempt.IsCurrent) await publish();
            return;
        }
        attempt.Result = status switch
        {
            >= 300 and < 400 => "redirect",
            >= 400 and < 500 and not (408 or 429) => "skipped",
            _ => "failed",
        };
        LogWarmFailed(logger, null, LogPath(target.Path), status);
    }

    // A managed Node process starts with the app: warming before it is ready would only cache nothing.
    private async Task WaitForSsrAsync(CancellationToken cancellationToken)
    {
        var clock = services.GetRequiredService<TimeProvider>();
        var started = clock.GetTimestamp();
        foreach (var name in Mounts())
        {
            var ssr = options.Get(name).Ssr;
            if (ssr.Mode == SsrMode.Disabled || ssr.Cache.PrewarmPaths.Count == 0 || (ssr.NodeProcess is null && ssr.EngineFactory is null)) continue;
            var process = name.Length == 0 ? services.GetRequiredService<SsrNodeProcess>() : services.GetRequiredKeyedService<SsrNodeProcess>(name);
            while (!process.IsReady && !process.RendersThroughDevServer && clock.GetElapsedTime(started) < ReadyWait)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), clock, cancellationToken);
            }
        }
    }

    internal static bool IsPath(string? path) =>
        path is ['/', ..] && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('#') && !path.Contains('\\')
        && !path.Any(char.IsControl);

    public Task WarmAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var list = paths.Distinct(StringComparer.Ordinal).ToArray();
        foreach (var path in list)
        {
            if (!IsPath(path)) throw new ArgumentException("Prewarm URLs must be app-relative paths with an optional query and no fragment.", nameof(paths));
        }

        var pipeline = _pipeline ?? throw new InvalidOperationException("The app has not built its request pipeline yet: warm pages once it has started.");
        var contexts = services.GetRequiredService<IHttpContextFactory>();
        var (scheme, host) = options.CurrentValue.Ssr.Cache.PrewarmOrigin is { } origin ? (origin.Scheme, origin.Authority) : Origin();

        // Not in the caller's execution context: creating a request context would replace the caller's IHttpContextAccessor.HttpContext.
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(() => Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken }, async (path, token) =>
            {
                try
                {
                    // A redirect (HTTPS redirection, a login page) renders nothing either.
                    var status = await RequestAsync(pipeline, contexts, scheme, host, path, token);
                    if (status >= 300) LogWarmFailed(logger, null, LogPath(path), status);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    LogWarmFailed(logger, options.CurrentValue.Ssr.ReduceLogDetails || path.Contains('?') ? null : ex, LogPath(path), null);
                }
            }), cancellationToken);
        }
    }

    // An address the server listens on, HTTPS first (HTTPS redirection would redirect an HTTP request), so host filtering and absolute
    // URLs see the app's own origin. PrewarmOrigin overrides this behind a proxy.
    private (string Scheme, string Host) Origin()
    {
        var addresses = services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var origins = addresses
            .Select(address => Uri.TryCreate(address.Replace("://+", "://localhost").Replace("://*", "://localhost"), UriKind.Absolute, out var uri) ? uri : null)
            .OfType<Uri>()
            .ToArray();
        var origin = origins.FirstOrDefault(uri => uri.Scheme == Uri.UriSchemeHttps) ?? origins.FirstOrDefault();
        return origin is null ? ("http", "localhost") : (origin.Scheme, origin.Authority);
    }

    internal static async Task<int> RequestAsync(RequestDelegate pipeline, IHttpContextFactory contexts, string scheme, string host, string path,
        CancellationToken cancellationToken, InertiaPrewarmFeature? feature = null)
    {
        var query = path.IndexOf('?', StringComparison.Ordinal);
        var request = new HttpRequestFeature
        {
            Method = HttpMethods.Get,
            Scheme = scheme,
            Protocol = "HTTP/1.1",
            Path = PathString.FromUriComponent(query < 0 ? path : path[..query]).Value!, // decoded, as a server sets it
            QueryString = query < 0 ? "" : path[query..],
            RawTarget = path,
        };
        request.Headers.Host = host;
        request.Headers.Accept = "text/html";
        request.Headers[Header] = "1";
        var response = new ResponseFeature();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(request);
        features.Set<IHttpResponseFeature>(response);
        features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(Stream.Null));
        features.Set<IHttpRequestLifetimeFeature>(new HttpRequestLifetimeFeature { RequestAborted = cancellationToken });
        features.Set(feature ?? InertiaPrewarmFeature.Instance);
        var context = contexts.Create(features);
        try
        {
            await pipeline(context);
            await response.StartAsync(); // OnStarting callbacks may still change the status, as they would before a server sent it
            return context.Response.StatusCode;
        }
        finally
        {
            try { await response.CompleteAsync(); } // runs refreshes scheduled after the response and disposes the request's services
            finally { contexts.Dispose(context); }
        }
    }

    private static string LogPath(string path) => path.IndexOf('?') is var i && i >= 0 ? path[..i] : path;

    [LoggerMessage(Level = LogLevel.Warning, Message = "SSR prewarm of {Path} failed (status {Status}).")]
    private static partial void LogWarmFailed(ILogger logger, Exception? exception, string path, int? status);

    // The body goes nowhere; the callbacks run once the pipeline returns, as a server runs them when a response ends.
    private sealed class ResponseFeature : IHttpResponseFeature
    {
        private List<(Func<object, Task> Callback, object State)>? _starting;
        private List<(Func<object, Task> Callback, object State)>? _completed;

        public int StatusCode { get; set; } = StatusCodes.Status200OK;

        public string? ReasonPhrase { get; set; }

        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

        public Stream Body { get; set; } = Stream.Null;

        public bool HasStarted { get; private set; }

        public void OnStarting(Func<object, Task> callback, object state) => (_starting ??= []).Add((callback, state));

        public void OnCompleted(Func<object, Task> callback, object state) => (_completed ??= []).Add((callback, state));

        private Exception? _startFailure;

        // Runs the OnStarting callbacks once; a failure is rethrown by CompleteAsync, after the completion callbacks.
        public async Task StartAsync()
        {
            if (HasStarted) return;
            HasStarted = true;
            _startFailure = await RunAsync(_starting, stopOnFailure: true);
        }

        // Every completion callback runs (one disposes the request's services) even when a starting or another completion callback
        // throws; the first failure is rethrown afterwards.
        public async Task CompleteAsync()
        {
            await StartAsync();
            var failure = _startFailure;
            var completed = await RunAsync(_completed, stopOnFailure: false);
            failure ??= completed;
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        // Last registered first, as servers do.
        private static async Task<Exception?> RunAsync(List<(Func<object, Task> Callback, object State)>? callbacks, bool stopOnFailure)
        {
            Exception? failure = null;
            for (var i = (callbacks?.Count ?? 0) - 1; i >= 0; i--)
            {
                try
                {
                    await callbacks![i].Callback(callbacks[i].State);
                }
                catch (Exception ex)
                {
                    failure ??= ex;
                    if (stopOnFailure) break;
                }
            }

            return failure;
        }
    }
}
