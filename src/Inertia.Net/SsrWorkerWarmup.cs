using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

internal sealed class SsrWorkerCapture(SsrOptions expected)
{
    public byte[]? Page { get; private set; }

    public void Set(SsrOptions actual, ReadOnlyMemory<byte> page)
    {
        if (ReferenceEquals(actual, expected) && page.Length <= expected.MaxPageBytes)
            Page = page.ToArray(); // the request owns the pooled input only until it returns
    }
}

internal sealed partial class SsrPrewarmer
{
    internal async Task<byte[]> CaptureWorkerPageAsync(SsrOptions ssr, CancellationToken token)
    {
        var pipeline = _pipeline ?? throw new InvalidOperationException("The app has not built its request pipeline.");
        var capture = new SsrWorkerCapture(ssr);
        var (scheme, host) = ssr.Cache.PrewarmOrigin is { } origin ? (origin.Scheme, origin.Authority) : Origin();
        var status = await RequestAsync(http =>
        {
            http.Features.Set(capture);
            return pipeline(http);
        }, services.GetRequiredService<IHttpContextFactory>(), scheme, host, ssr.WorkerWarmupPath!, token);
        return status == 200 && capture.Page is { Length: > 0 } page ? page
            : throw new InvalidOperationException("The worker warmup request did not produce an eligible SSR page for this mount.");
    }
}

internal sealed partial class SsrGateway
{
    // Same named client, mount, size limit and response parser as a visitor, without endpoint selection or cache access.
    internal async Task<bool> WarmInstanceAsync(int index, Process process, byte[] page, CancellationTokenSource deadline)
    {
        if (!SsrHttp.IsSupported || _httpClients is null || !_nodeProcess.IsInstanceReady(index)) return false;
        var endpoint = _endpoints[index];
        using var work = SsrWorkerWork.Background(warmup: true);
        using var lease = endpoint.Limiter is { } limiter ? await limiter.AcquireAsync(1, deadline.Token) : null;
        if (lease is { IsAcquired: false } || !_nodeProcess.IsGenerationReady(index, process)) return false;
        var attempt = await SendAsync(endpoint, page, deadline, deadline.Token);
        using var render = attempt.Render;
        return render is not null;
    }
}

internal sealed partial class SsrWorkerWarmup(SsrOptions ssr, Func<CancellationToken, Task<byte[]>> capture, ILogger logger, CancellationToken stopping = default) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(ssr.Concurrency.MaxActive is > 0 and < 64 ? ssr.Concurrency.MaxActive : 64);
    public void Dispose() => _slots.Dispose();

    internal async Task<byte[]?> CaptureAsync(CancellationToken token)
    {
        try
        {
            Task<byte[]> pending;
            // A reload can originate inside a visitor request. Never inherit its identity or HttpContextAccessor.
            using (ExecutionContext.SuppressFlow()) pending = Task.Run(() => capture(token), token);
            return await pending.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            LogFailure(logger, error);
            if (ssr.Mode == SsrMode.Required) throw new InvalidOperationException("SSR worker warmup failed.", error);
            return null;
        }
    }

    // Called on the isolate's own thread. Never puts a speculative job in the shared dispatch queue.
    internal bool Run(string engine, byte[]? batch, bool initial, Func<byte[], CancellationToken, SsrEngineResult> render, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        SsrWorkerMetrics.State(ssr, engine, "warming", 1);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, stopping);
        deadline.CancelAfter(ssr.WorkerWarmupTimeout);
        var acquired = false;
        var ok = false;
        try
        {
            var page = initial ? batch : CaptureAsync(deadline.Token).GetAwaiter().GetResult();
            if (page is null) return false;
            var queued = Stopwatch.GetTimestamp();
            _slots.Wait(deadline.Token);
            acquired = true;
            SsrWorkerMetrics.Waited(ssr, "warmup", queued);
            using var output = render(page, deadline.Token).Render;
            ok = output is { Body.Length: > 0 } && !deadline.IsCancellationRequested;
            if (!ok)
            {
                LogFailure(logger, null);
                if (ssr.Mode == SsrMode.Required) throw new InvalidOperationException("Worker warmup failed.");
            }
            return ok;
        }
        finally
        {
            if (acquired) _slots.Release();
            SsrWorkerMetrics.Warmed(ssr, engine, start, ok);
            SsrWorkerMetrics.State(ssr, engine, "warming", -1);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "SSR worker warmup failed. This worker generation is not warm.")]
    private static partial void LogFailure(ILogger logger, Exception? error);
}

internal static class SsrWorkerMetrics
{
    private static readonly Meter Meter = new("Inertia.Net.Ssr.Workers");
    private static readonly UpDownCounter<long> Counts = Meter.CreateUpDownCounter<long>("inertia.ssr.workers");
    private static readonly Counter<long> Events = Meter.CreateCounter<long>("inertia.ssr.worker.events");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("inertia.ssr.worker.warmup.duration", "s");
    private static readonly Histogram<double> Wait = Meter.CreateHistogram<double>("inertia.ssr.worker.queue.duration", "s");

    internal static void Waited(SsrOptions ssr, string work, long start)
    {
        if (!Wait.Enabled) return;
        var engine = ssr.EngineMethod switch
        {
            "UseQuickJs" => "quickjs",
            "UseV8" => "v8",
            _ => ssr.NodeProcess is not null ? "managed" : "http",
        };
        Wait.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, new("mount", ssr.WorkerMount ?? ""),
            new("engine", engine), new("work", work));
    }

    internal static void State(SsrOptions ssr, string engine, string state, int delta)
    {
        if (Counts.Enabled) Counts.Add(delta, new("mount", ssr.WorkerMount ?? ""), new("engine", engine), new("state", state));
    }

    internal static void Event(SsrOptions ssr, string engine, string outcome)
    {
        if (Events.Enabled) Events.Add(1, new("mount", ssr.WorkerMount ?? ""), new("engine", engine), new("outcome", outcome));
    }

    internal static void Warmed(SsrOptions ssr, string engine, long start, bool ok)
    {
        Event(ssr, engine, ok ? "warm" : "failed");
        if (Duration.Enabled) Duration.Record(Stopwatch.GetElapsedTime(start).TotalSeconds,
            new("mount", ssr.WorkerMount ?? ""), new("engine", engine), new("outcome", ok ? "warm" : "failed"));
    }
}
