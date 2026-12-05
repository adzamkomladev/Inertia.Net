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
/// Only pages whose JSON is the same for every anonymous visitor are then served from the cache. A failing path is logged and the
/// others still run.
/// </remarks>
public interface IInertiaSsrPrewarmer
{
    /// <summary>Requests each of <paramref name="paths"/> (a path and an optional query, starting with <c>/</c>), two at a time.</summary>
    /// <exception cref="ArgumentException">A path does not start with <c>/</c>; nothing is requested.</exception>
    /// <exception cref="InvalidOperationException">The app has not built its request pipeline yet.</exception>
    Task WarmAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
}

/// <summary>Marks a prewarm request: the SSR gateway renders it during the request even with render-behind.</summary>
internal sealed class InertiaPrewarmFeature
{
    public static readonly InertiaPrewarmFeature Instance = new();
}

/// <summary>
/// Captures the app's pipeline (as the outermost startup filter it adds a middleware that only records the rest of the pipeline),
/// warms <see cref="SsrCacheOptions.PrewarmPaths"/> of every mount once the app has started and its managed SSR processes are ready,
/// and serves <see cref="IInertiaSsrPrewarmer"/>.
/// </summary>
internal sealed partial class SsrPrewarmer(IServiceProvider services, IOptionsMonitor<InertiaOptions> options, ILogger<SsrPrewarmer> logger)
    : IInertiaSsrPrewarmer, IStartupFilter, IHostedService, IDisposable
{
    internal const string Header = "X-Inertia-Prewarm";
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(60);

    private readonly CancellationTokenSource _stopping = new();
    private RequestDelegate? _pipeline;
    private Task? _warming;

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
        var paths = Mounts().SelectMany(name => options.Get(name).Ssr.Cache.PrewarmPaths).Distinct(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) return Task.CompletedTask;
        services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => _warming = Task.Run(() => RunAsync(paths)));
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

    private HashSet<string> Mounts() => services.GetService<InertiaMounts>()?.Names ?? [Options.DefaultName];

    public void Dispose() => _stopping.Dispose();

    private async Task RunAsync(string[] paths)
    {
        var stopping = _stopping.Token;
        try
        {
            await WaitForSsrAsync(stopping);
            await WarmAsync(paths, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogWarmFailed(logger, ex, "(all)", null);
        }
    }

    // A managed Node process starts with the app: warming before it is ready would only cache nothing.
    private async Task WaitForSsrAsync(CancellationToken cancellationToken)
    {
        var started = TimeProvider.System.GetTimestamp();
        foreach (var name in Mounts())
        {
            var ssr = options.Get(name).Ssr;
            if (ssr.Mode == SsrMode.Disabled || ssr.NodeProcess is null) continue;
            var process = name.Length == 0 ? services.GetRequiredService<SsrNodeProcess>() : services.GetRequiredKeyedService<SsrNodeProcess>(name);
            while (!process.IsReady && TimeProvider.System.GetElapsedTime(started) < ReadyWait)
            {
                await Task.Delay(100, cancellationToken);
            }
        }
    }

    public Task WarmAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var list = paths.ToArray();
        foreach (var path in list)
        {
            if (path is not ['/', ..]) throw new ArgumentException($"A prewarm path starts with '/': '{path}'.", nameof(paths));
        }

        var pipeline = _pipeline ?? throw new InvalidOperationException("The app has not built its request pipeline yet: warm pages once it has started.");
        var contexts = services.GetRequiredService<IHttpContextFactory>();
        var host = Host();
        return Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken }, async (path, token) =>
        {
            try
            {
                var status = await RequestAsync(pipeline, contexts, host, path, token);
                if (status >= 400) LogWarmFailed(logger, null, path, status);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                LogWarmFailed(logger, ex, path, null);
            }
        });
    }

    // The first address the server listens on, so host filtering and absolute URLs see the app's own host.
    private string Host()
    {
        var addresses = services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses;
        return addresses?.Select(address => Uri.TryCreate(address.Replace("://+", "://localhost").Replace("://*", "://localhost"), UriKind.Absolute, out var uri) ? uri.Authority : null)
            .FirstOrDefault(authority => authority is not null) ?? "localhost";
    }

    private static async Task<int> RequestAsync(RequestDelegate pipeline, IHttpContextFactory contexts, string host, string path, CancellationToken cancellationToken)
    {
        var query = path.IndexOf('?', StringComparison.Ordinal);
        var request = new HttpRequestFeature
        {
            Method = HttpMethods.Get,
            Scheme = "http",
            Protocol = "HTTP/1.1",
            Path = query < 0 ? path : path[..query],
            QueryString = query < 0 ? "" : path[query..],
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
        features.Set(InertiaPrewarmFeature.Instance);
        var context = contexts.Create(features);
        try
        {
            await pipeline(context);
            return context.Response.StatusCode;
        }
        finally
        {
            try { await response.CompleteAsync(); } // runs refreshes scheduled after the response and disposes the request's services
            finally { contexts.Dispose(context); }
        }
    }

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

        public async Task CompleteAsync()
        {
            if (!HasStarted)
            {
                HasStarted = true;
                await RunAsync(_starting);
            }

            await RunAsync(_completed);
        }

        // Last registered first, as servers do.
        private static async Task RunAsync(List<(Func<object, Task> Callback, object State)>? callbacks)
        {
            for (var i = (callbacks?.Count ?? 0) - 1; i >= 0; i--)
            {
                await callbacks![i].Callback(callbacks[i].State);
            }
        }
    }
}
