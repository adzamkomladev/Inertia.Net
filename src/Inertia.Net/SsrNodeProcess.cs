using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>
/// Starts, supervises and stops <c>node {bundle}</c> instances when <see cref="SsrOptions.UseNodeProcess"/> is set.
/// The v3 SSR server takes its port from the build (<c>inertia({ ssr: { port } })</c>, default 13714), not from the command line;
/// each instance gets <c>INERTIA_SSR_PORT</c> (its own port) for entries that read it, which several instances require.
/// With an embedded engine (<see cref="SsrOptions.UseEngine"/>) it creates, starts and disposes the engine instead, reported as instance 0.
/// </summary>
internal sealed partial class SsrNodeProcess(
    IOptions<InertiaOptions> options,
    ViteAssets vite,
    IHostEnvironment environment,
    InertiaMetrics metrics,
    ILoggerFactory loggers,
    IServiceProvider services,
    IHttpClientFactory? httpClients = null) : IHostedLifecycleService, IDisposable
{
    private static readonly string[] BundleCandidates = ["ssr/ssr.js", "ssr/ssr.mjs", "bootstrap/ssr/ssr.js", "bootstrap/ssr/ssr.mjs", "dist/ssr.js", "dist/ssr.mjs"];
    private static readonly TimeSpan MinRestartDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRestartDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LivenessTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan UnannouncedWarning = TimeSpan.FromSeconds(10);

    private readonly ILogger _logger = loggers.CreateLogger("Inertia.Net.Ssr");
    private readonly CancellationTokenSource _stopping = new();
    private readonly object _gate = new();
    private Instance[] _instances = [];
    private Task? _stopTask;
    private bool _stopRequested;
    private bool _disposed;
    private ISsrEngine? _engine;
    private SsrWorkerWarmup? _warmup;

    /// <summary>Whether the Vite dev server was running at startup, so nothing was started: renders go through it.</summary>
    internal bool RendersThroughDevServer { get; private set; }

    /// <summary>The started embedded engine; null without one, before startup or while the Vite dev server renders.</summary>
    internal ISsrEngine? Engine => Volatile.Read(ref _engine);

    /// <summary>Raised with the instance index whenever an instance becomes healthy (after startup or a restart).</summary>
    internal event Action<int>? InstanceReady;

    /// <summary>The URL of the managed instance listening on <paramref name="port"/>.</summary>
    internal static string InstanceUrl(int port) => $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The id of the first instance's running Node process; null when none runs.</summary>
    internal int? ProcessId => ProcessIdOf(0);

    internal int? ProcessIdOf(int instance)
    {
        lock (_gate)
        {
            return instance < _instances.Length && _instances[instance].Process is { HasExited: false } process ? process.Id : null;
        }
    }

    /// <summary>Whether at least one instance is healthy.</summary>
    internal bool IsReady
    {
        get
        {
            lock (_gate)
            {
                return _engine is { } engine ? IsReadyLocked(engine) : _instances.Any(IsReadyLocked);
            }
        }
    }

    // Called for every server-rendered page: one lock and a field read per candidate instance.
    internal bool IsInstanceReady(int instance)
    {
        lock (_gate)
        {
            return _engine is { } engine
                ? instance == 0 && IsReadyLocked(engine)
                : instance < _instances.Length && IsReadyLocked(_instances[instance]);
        }
    }

    private bool IsReadyLocked(ISsrEngine engine) => !_disposed && !_stopRequested && engine.IsReady;

    private bool IsReadyLocked(Instance instance) => !_disposed && !_stopRequested && instance.Ready && instance.Process is { HasExited: false };

    // The checks stay out of the async method: an app with nothing to start never compiles its state machine at startup.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var ssr = options.Value.Ssr;
        ssr.WorkerMount = options.Value.Mount;
        if (ssr.Mode != SsrMode.Disabled && ssr.WorkerWarmupPath is not null && !InertiaTypeScriptWriter.IsGenerateOnly)
        {
            if (ssr.NodeProcess is null && ssr.EngineFactory is null)
                StartupFailure(ssr, "Worker warmup cannot target individual workers behind external SSR URLs.");
            else if (!vite.IsDevServerRunning)
            {
                ssr.Warmup = _warmup = new(ssr, token => services.GetRequiredService<SsrPrewarmer>().CaptureWorkerPageAsync(ssr, token), _logger, stopping: _stopping.Token);
                // Only StartedAsync has both a built pipeline and the server's actual listening addresses: an engine loads its bundle
                // now, so it takes renders as soon as the server listens, and its workers warm then.
                if (ssr.EngineFactory is not null) _warmup.Defer();
            }
        }
        if (ssr.Mode != SsrMode.Disabled && ssr.NodeProcess is null && ssr.EngineFactory is null)
        {
            WarnAboutPlainHttpRemotes(ssr);
        }

        return ssr.Mode == SsrMode.Disabled || (ssr.NodeProcess is null && ssr.EngineFactory is null) ? Task.CompletedTask : StartCoreAsync(cancellationToken);
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StartedAsync(CancellationToken cancellationToken)
    {
        var ssr = options.Value.Ssr;
        if (ssr.Warmup is null) return;
        if (ssr.EngineFactory is not null)
        {
            // Preferred: a cold worker still renders; the warmup failure is already logged.
            if (!await WarmEngineAsync(ssr, cancellationToken) && ssr.Mode == SsrMode.Required)
                StartupFailure(ssr, "Embedded SSR worker warmup failed.");
            return;
        }

        (Instance, Process?)[] ready;
        lock (_gate)
        {
            _warmRestarts = true;
            ready = _instances.Where(IsReadyLocked).Select(static instance => (instance, instance.Process)).ToArray();
        }
        if (ready.Length > 0 && !await WarmManagedAsync(ready, cancellationToken))
            StartupFailure(ssr, "Managed SSR worker warmup failed.");
    }

    private bool _warmRestarts;

    // Releases the engine's workers, which render the batch page on their own threads, and waits for them.
    private async Task<bool> WarmEngineAsync(SsrOptions ssr, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, _stopping.Token);
        // One deadline for the anonymous request, one for the renders.
        deadline.CancelAfter(ssr.WorkerWarmupTimeout * 2);
        try
        {
            var warm = await ssr.Warmup!.PublishAsync(deadline.Token).ConfigureAwait(false);
            return warm || Engine is not { IsReady: true } || RendersThroughDevServer;
        }
        catch (InvalidOperationException) when (ssr.Mode == SsrMode.Required)
        {
            return false; // the page could not be captured; already logged
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return _stopping.IsCancellationRequested;
        }
    }

    private async Task<bool> WarmManagedAsync((Instance, Process?)[] targets, CancellationToken token)
    {
        var ssr = options.Value.Ssr;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token, _stopping.Token);
        deadline.CancelAfter(ssr.WorkerWarmupTimeout);
        try
        {
            if (await ssr.Warmup!.CaptureAsync(deadline.Token) is not { } page) return false;
            var gateway = options.Value.Mount is { } mount
                ? services.GetRequiredKeyedService<SsrGateway>(mount) : services.GetRequiredService<SsrGateway>();
            var results = await Task.WhenAll(targets.Select(async target =>
            {
                var (instance, process) = target;
                var start = Stopwatch.GetTimestamp();
                if (process is null) return false;
                SsrWorkerMetrics.State(ssr, "managed", "warming", 1);
                try
                {
                    var ok = await gateway.WarmInstanceAsync(instance.Index, process, page, deadline);
                    lock (_gate)
                    {
                        if (!ReferenceEquals(process, instance.Process)) return false;
                        instance.Warm = ok && IsReadyLocked(instance);
                        SsrWorkerMetrics.Warmed(ssr, "managed", start, instance.Warm);
                        return instance.Warm;
                    }
                }
                finally { SsrWorkerMetrics.State(ssr, "managed", "warming", -1); }
            }));
            return results.All(static ok => ok);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            if (options.Value.Ssr.ReduceLogDetails) LogStartupFailure(_logger, "SSR worker warmup failed.");
            else LogStartFailed(_logger, error, "worker warmup");
            return false;
        }
    }

    internal bool IsInstanceWarm(int index)
    {
        lock (_gate) return index < _instances.Length && _instances[index].Warm && IsReadyLocked(_instances[index]);
    }

    /// <summary>The ready process of a managed instance, to check with <see cref="IsGenerationReady"/> once a render returns.</summary>
    internal Process? ProcessOf(int index)
    {
        lock (_gate) return index < _instances.Length && IsReadyLocked(_instances[index]) ? _instances[index].Process : null;
    }

    internal bool IsGenerationReady(int index, Process process)
    {
        lock (_gate) return index < _instances.Length && ReferenceEquals(process, _instances[index].Process) && IsReadyLocked(_instances[index]);
    }

    internal static bool ReadyByDeadline(long started, long readyAt, TimeSpan timeout) =>
        Stopwatch.GetElapsedTime(started, readyAt) <= timeout;

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        var ssr = options.Value.Ssr;
        // --inertia-types only writes files and exits: no renderer is needed.
        if (!InertiaTypeScriptWriter.IsGenerateOnly && ssr is { Mode: not SsrMode.Disabled, EngineFactory: { } factory })
        {
            await StartEngineAsync(ssr, factory, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (InertiaTypeScriptWriter.IsGenerateOnly || ssr is not { Mode: not SsrMode.Disabled, NodeProcess: { } node })
        {
            return;
        }

        if (vite.IsDevServerRunning)
        {
            LogDevServer(_logger);
            RendersThroughDevServer = true;
            return;
        }

        if (node.StartupTimeout <= TimeSpan.Zero)
        {
            StartupFailure(ssr, "The managed SSR startup timeout must be positive.");
            return;
        }

        if (node.Instances < 1 || node.BasePort < 1 || node.BasePort + node.Instances - 1 > IPEndPoint.MaxPort)
        {
            StartupFailure(ssr, "NodeProcess.Instances must be at least 1 and every instance port (BasePort + index) a valid TCP port.");
            return;
        }

        lock (_gate)
        {
            if (_disposed || _stopRequested || _instances.Length > 0) return;
        }

        var ports = Enumerable.Range(node.BasePort, node.Instances).ToArray();
        if (ports.FirstOrDefault(port => IsOccupied(port, cancellationToken)) is var occupied and > 0)
        {
            StartupFailure(ssr, $"The managed SSR endpoint {InstanceUrl(occupied)} is already occupied; no process was started.");
            return;
        }

        var configured = node.BundlePath ?? ssr.BundlePath;
        var bundle = (configured is { Length: > 0 } ? [configured] : BundleCandidates)
            .Select(path => Path.Combine(environment.ContentRootPath, path))
            .FirstOrDefault(File.Exists);
        if (bundle is null)
        {
            LogBundleMissing(_logger, configured ?? string.Join(", ", BundleCandidates), environment.ContentRootPath);
            Fail(ssr, "The SSR bundle was not found.");
            return;
        }

        Instance[] instances;
        lock (_gate)
        {
            if (_disposed || _stopRequested) return;
            _instances = instances = [.. ports.Select((port, index) => new Instance(index, port, CreateStartInfo(node, bundle, port)))];
        }

        foreach (var instance in instances)
        {
            if (!TryStart(instance))
            {
                Fail(ssr, $"Could not start '{node.Executable}'.");
                return;
            }
        }

        lock (_gate)
        {
            foreach (var instance in instances)
            {
                instance.Supervisor = SuperviseAsync(instance, node, _stopping.Token);
            }
        }

        var started = Stopwatch.GetTimestamp();
        List<string>? pending = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan remaining;
            lock (_gate)
            {
                // Capture the decision and any timeout diagnostics together, even on a late wakeup.
                remaining = node.StartupTimeout - Stopwatch.GetElapsedTime(started);
                var settled = true;
                var ready = false;
                foreach (var instance in instances)
                {
                    if (IsReadyLocked(instance) && ReadyByDeadline(started, instance.ReadyAt, node.StartupTimeout))
                    {
                        ready = true;
                        continue;
                    }
                    if (!instance.Supervisor.IsCompleted) settled = false;
                    if (remaining <= TimeSpan.Zero) (pending ??= []).Add(InstanceUrl(instance.Port));
                }

                if (settled)
                {
                    if (!ready) Fail(ssr, "No managed SSR process is running.");
                    return;
                }
            }

            if (pending is not null) break;
            await Task.Delay((int)Math.Clamp(Math.Ceiling(remaining.TotalMilliseconds), 1, 100), cancellationToken).ConfigureAwait(false);
        }

        var waiting = string.Join(", ", pending);
        if (ports.Length > 1)
        {
            LogInstancesNotHealthy(_logger, waiting, node.StartupTimeout);
        }
        else
        {
            LogStartupTimeout(_logger, waiting, node.StartupTimeout);
        }

        Fail(ssr, $"The SSR server did not become healthy within {node.StartupTimeout} at {waiting}.");
    }

    private async Task StartEngineAsync(SsrOptions ssr, Func<IServiceProvider, ISsrEngine> factory, CancellationToken cancellationToken)
    {
        if (vite.IsDevServerRunning)
        {
            LogDevServer(_logger);
            RendersThroughDevServer = true;
            return;
        }

        ISsrEngine engine;
        try
        {
            engine = factory(services);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStartFailed(_logger, ex, ssr.EngineMethod ?? "engine");
            StartupFailure(ssr, $"The embedded SSR renderer could not be created: {ex.Message}");
            return;
        }

        lock (_gate)
        {
            if (_disposed || _stopRequested || _engine is not null)
            {
                engine.Dispose();
                return;
            }

            _engine = engine;
        }

        try
        {
            await engine.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStartFailed(_logger, ex, engine.Name);
        }

        if (IsInstanceReady(0))
        {
            InstanceReady?.Invoke(0);
        }
        else
        {
            StartupFailure(ssr, $"The embedded {engine.Name} SSR renderer is not ready.");
        }
    }

    // What Node and the system libraries read. Windows needs SystemRoot to open a socket.
    private static readonly HashSet<string> SystemVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "SystemRoot", "SystemDrive", "windir", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE",
        "LANG", "LC_ALL", "LC_CTYPE", "TZ", "LD_LIBRARY_PATH", "NODE_ENV",
    };

    internal ProcessStartInfo CreateStartInfo(SsrNodeProcessOptions node, string bundle, int port)
    {
        var startInfo = new ProcessStartInfo(node.Executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.Combine(environment.ContentRootPath, node.WorkingDirectory ?? ""),
        };
        foreach (var argument in node.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add(bundle);
        if (!node.InheritEnvironment)
        {
            foreach (var name in startInfo.Environment.Keys.ToArray())
            {
                if (!SystemVariables.Contains(name)) startInfo.Environment.Remove(name);
            }
        }

        startInfo.Environment.TryAdd("NODE_ENV", "production");
        foreach (var (name, value) in node.Environment)
        {
            startInfo.Environment[name] = value;
        }

        startInfo.Environment["INERTIA_SSR_PORT"] = port.ToString(CultureInfo.InvariantCulture);
        return startInfo;
    }

    // Page props travel to the renderer in clear text over plain HTTP: fine on loopback or a private network, worth a warning otherwise.
    private void WarnAboutPlainHttpRemotes(SsrOptions ssr)
    {
        foreach (var url in ssr.Urls)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
            {
                LogPlainHttpRemote(_logger, uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.Unescaped));
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task stop;
        lock (_gate)
        {
            if (_disposed) return;
            stop = BeginStop();
        }
        await stop.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    // Called under the lifecycle gate; the worker never captures a caller's synchronization context.
    private Task BeginStop()
    {
        _stopRequested = true;
        foreach (var instance in _instances)
        {
            instance.Ready = false;
        }

        return _stopTask ??= Task.Run(StopCoreAsync);
    }

    private async Task StopCoreAsync()
    {
        LogStopping(_logger);
        Instance[] instances;
        ISsrEngine? engine;
        lock (_gate) (instances, engine) = (_instances, _engine);
        try
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            engine?.Dispose(); // wake worker warmups before joining their native threads
            await Task.WhenAll(instances.Select(i => i.Supervisor)).ConfigureAwait(false);
        }
        finally
        {
            var exits = new List<Task>();
            Process[] processes;
            lock (_gate) processes = [.. instances.Select(static instance => instance.Process).OfType<Process>()];
            foreach (var process in processes)
            {
                Kill(process);
                exits.Add(process.WaitForExitAsync().WaitAsync(ShutdownGrace));
            }

            if (exits.Count > 0)
            {
                await Task.WhenAll(exits).ConfigureAwait(false);
                LogStopped(_logger);
            }
        }
    }

    /// <summary>Kills the process trees if they still run (e.g. the host was disposed without being stopped).</summary>
    public void Dispose()
    {
        Task stop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            stop = BeginStop();
        }
        try
        {
            stop.GetAwaiter().GetResult();
        }
        finally
        {
            lock (_gate)
            {
                foreach (var instance in _instances)
                {
                    instance.Process?.Dispose();
                    instance.Process = null;
                }

                _stopping.Dispose();
                _warmup?.Dispose();
            }
        }
    }

    private async Task SuperviseAsync(Instance instance, SsrNodeProcessOptions node, CancellationToken stopping)
    {
        var delay = MinRestartDelay;
        Process? process;
        lock (_gate) process = instance.Process;
        try
        {
            while (true)
            {
                var started = Stopwatch.GetTimestamp();
                var cause = "exit";
                if (process is not null)
                {
                    try { cause = await RunAsync(instance, process, node, stopping).ConfigureAwait(false); }
                    finally
                    {
                        if (instance.ReportedReady)
                        {
                            instance.ReportedReady = false;
                            SsrWorkerMetrics.State(options.Value.Ssr, "managed", "ready", -1);
                        }
                    }
                    lock (_gate) instance.Ready = false;
                    if (cause == "exit") LogExited(_logger, process.ExitCode);
                    if (cause == "exposure") return; // restarting would expose it again
                }

                if (!node.RestartOnExit)
                {
                    return;
                }

                if (Stopwatch.GetElapsedTime(started) > MaxRestartDelay)
                {
                    delay = MinRestartDelay;
                }

                LogRestarting(_logger, delay);
                await Task.Delay(delay, stopping).ConfigureAwait(false);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRestartDelay.Ticks));
                if (IsOccupied(instance.Port, stopping))
                {
                    LogStartupFailure(_logger, $"The managed SSR endpoint {InstanceUrl(instance.Port)} is occupied; restart was skipped.");
                    process = null; // nothing of ours runs: back off again instead of waiting on the old exit
                    continue;
                }

                lock (_gate)
                {
                    if (_disposed || _stopRequested) return;
                }

                process = TryStart(instance) ? instance.Process : null;

                if (process is not null)
                {
                    metrics.RecordRestart(cause);
                    SsrWorkerMetrics.Event(options.Value.Ssr, "managed", "replacement");
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
    }

    // Waits for the instance to become healthy, then checks it every LivenessInterval until it exits or stops answering.
    // Returns why it ended: "exit", "liveness" (killed after repeated failed checks) "inspection" (cannot check in strict mode) or "exposure" (killed for answering beyond loopback).
    private async Task<string> RunAsync(Instance instance, Process process, SsrNodeProcessOptions node, CancellationToken stopping)
    {
        var url = InstanceUrl(instance.Port);
        StrongBox<bool> announced;
        lock (_gate) announced = instance.Announced;
        long? unannounced = null; // when /health first answered before our process printed ReadyOutput
        var warned = false;
        var exposureChecks = 0; // 1: checked before the ready line, 2: checked since it appeared (or with no line to wait for)
        while (!process.HasExited && !IsInstanceReady(instance.Index))
        {
            stopping.ThrowIfCancellationRequested();
            // Read before the probe: a probe that started before the ready line never qualifies the instance.
            var announcedNow = node.ReadyOutput is null || Volatile.Read(ref announced.Value);
            if (await PingAsync(url, TimeSpan.FromSeconds(1), stopping).ConfigureAwait(false))
            {
                // An exposed instance never serves a page.
                if (exposureChecks == 0 || (exposureChecks == 1 && announcedNow))
                {
                    // Before the ready line, so an exposed server that never prints it is still stopped; again after it, before any render.
                    exposureChecks = announcedNow ? 2 : 1;
                    var inspection = await InspectNetworkAsync(instance.Port, stopping).ConfigureAwait(false);
                    if (!inspection.Completed)
                    {
                        if (options.Value.Ssr.StrictConfiguration)
                        {
                            LogStartupFailure(_logger, "Network inspection unavailable. Stopping the managed SSR process in strict mode.");
                            Kill(process);
                            await process.WaitForExitAsync(stopping).ConfigureAwait(false);
                            return "inspection";
                        }

                        LogInspectionUnavailable(_logger);
                    }
                    else if (inspection.Exposed is { } exposed)
                    {
                        if (!node.AllowNetworkExposure)
                        {
                            LogExposedStopped(_logger, options.Value.Ssr.ReduceLogDetails ? "[redacted]" : exposed.ToString(), instance.Port);
                            Kill(process);
                            await process.WaitForExitAsync(stopping).ConfigureAwait(false);
                            return "exposure";
                        }

                        LogExposed(_logger, options.Value.Ssr.ReduceLogDetails ? "[redacted]" : exposed.ToString(), instance.Port);
                    }
                }

                // Anything may answer on the port (another local user who bound it first); only our own process's start line counts.
                if (!announcedNow)
                {
                    unannounced ??= Stopwatch.GetTimestamp();
                    // Before a Required-mode startup can time out, so its failure is explained.
                    if (!warned && Stopwatch.GetElapsedTime(unannounced.Value) >= TimeSpan.FromTicks(Math.Min(UnannouncedWarning.Ticks, node.StartupTimeout.Ticks / 2)))
                    {
                        warned = true;
                        LogUnannounced(_logger, url, options.Value.Ssr.ReduceLogDetails ? "(omitted)" : node.ReadyOutput!);
                    }

                    await Task.Delay(100, stopping).ConfigureAwait(false);
                    continue;
                }

                bool warm;
                lock (_gate)
                {
                    if (!_disposed && !_stopRequested && !process.HasExited && ReferenceEquals(process, instance.Process))
                    {
                        instance.ReadyAt = Stopwatch.GetTimestamp();
                        instance.Ready = true;
                    }
                    warm = _warmRestarts;
                }

                if (IsInstanceReady(instance.Index))
                {
                    instance.ReportedReady = true;
                    SsrWorkerMetrics.State(options.Value.Ssr, "managed", "ready", 1);
                    LogHealthy(_logger, url);
                    InstanceReady?.Invoke(instance.Index);
                    if (warm && !await WarmManagedAsync([(instance, process)], stopping))
                        LogStartupFailure(_logger, "The new managed SSR instance could not be warmed.");
                }
            }

            if (!IsInstanceReady(instance.Index)) await Task.Delay(100, stopping).ConfigureAwait(false);
        }

        // Alive is not healthy: a blocked event loop keeps the process running but answers nothing.
        var exited = process.WaitForExitAsync(stopping);
        var failures = 0;
        while (!process.HasExited)
        {
            var completed = await Task.WhenAny(exited, Task.Delay(node.LivenessInterval, stopping)).ConfigureAwait(false);
            await completed.ConfigureAwait(false); // surfaces cancellation on stop
            if (completed == exited)
            {
                break;
            }

            if (await PingAsync(url, LivenessTimeout, stopping).ConfigureAwait(false))
            {
                failures = 0;
            }
            else if (++failures >= node.LivenessFailureThreshold && !process.HasExited)
            {
                LogUnresponsive(_logger, url, failures);
                lock (_gate) instance.Ready = false;
                Kill(process);

                await exited.ConfigureAwait(false);
                return "liveness";
            }
        }

        await exited.ConfigureAwait(false);
        return "exit";
    }

    // Starts the process outside the lifecycle gate (fork and exec can be slow), then publishes it unless the host began stopping.
    private bool TryStart(Instance instance)
    {
        lock (_gate)
        {
            if (_disposed || _stopRequested) return false;
        }
        var startInfo = instance.StartInfo;
        var process = new Process { StartInfo = startInfo };
        var announced = new StrongBox<bool>(); // per process, so a late line from an old process never vouches for a new one
        var readyOutput = options.Value.Ssr.NodeProcess?.ReadyOutput;
        var reduced = options.Value.Ssr.ReduceLogDetails;
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            if (reduced) LogStartupFailure(_logger, "The managed SSR process could not start.");
            else LogStartFailed(_logger, ex, startInfo.FileName);
            process.Dispose();
            return false;
        }

        _ = PumpLinesAsync(process.StandardOutput, line =>
        {
            if (readyOutput is { Length: > 0 } && IsReadyLine(line, readyOutput)) Volatile.Write(ref announced.Value, true);
            if (!reduced && _logger.IsEnabled(LogLevel.Information))
            {
                var text = SsrGateway.LogText(line)!;
                LogOutput(_logger, text);
            }
        });
        _ = PumpLinesAsync(process.StandardError, line =>
        {
            if (reduced) return;
            var text = SsrGateway.LogText(line)!;
            LogErrorOutput(_logger, text);
        });
        lock (_gate)
        {
            if (!_disposed && !_stopRequested)
            {
                instance.Process?.Dispose();
                instance.Process = process;
                instance.Announced = announced;
                instance.Ready = false;
                instance.Warm = false;
                if (!reduced && _logger.IsEnabled(LogLevel.Information))
                {
                    var arguments = string.Join(' ', startInfo.ArgumentList);
                    LogSpawned(_logger, process.Id, startInfo.FileName, arguments);
                }
                return true;
            }
        }

        Kill(process);
        process.Dispose();
        return false;
    }

    // Longer lines are cut, and the rest up to the next line break is skipped: a renderer that prints without line breaks cannot grow a
    // buffer here. The cut leaves room for the logged 2 KB and any ready line.
    internal const int MaxOutputLine = 4096;

    internal static async Task PumpLinesAsync(TextReader reader, Action<string> line)
    {
        var buffer = new char[4096];
        var current = new StringBuilder();
        var skipping = false;
        var afterReturn = false; // "\r\n" ends one line, as for ReadLine
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                var chunk = buffer.AsMemory(0, read);
                while (!chunk.IsEmpty)
                {
                    var end = chunk.Span.IndexOfAny('\n', '\r');
                    var part = end < 0 ? chunk : chunk[..end];
                    if (!part.IsEmpty) afterReturn = false;
                    if (!skipping)
                    {
                        var room = MaxOutputLine - current.Length;
                        current.Append(part.Span[..Math.Min(room, part.Length)]);
                        if (part.Length > room)
                        {
                            current.Append('…');
                            skipping = true;
                        }
                    }
                    if (end < 0) break;
                    var newline = chunk.Span[end] == '\n';
                    if (!(newline && afterReturn)) Emit();
                    afterReturn = !newline;
                    chunk = chunk[(end + 1)..];
                }
            }
            if (current.Length > 0 || skipping) Emit();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended or was disposed.
        }

        void Emit()
        {
            var text = current.ToString();
            current.Clear();
            skipping = false;
            line(text);
        }
    }

    // The whole line, optionally after the "[worker / pid] " prefix upstream's cluster mode adds; a line that only mentions it is not enough.
    internal static bool IsReadyLine(string line, string readyOutput)
    {
        var text = line.AsSpan().Trim();
        var expected = readyOutput.AsSpan().Trim();
        if (text.SequenceEqual(expected)) return true;
        return text.Length > 0 && text[0] == '[' && text.IndexOf("] ", StringComparison.Ordinal) is var close and > 0
            && IsWorkerPrefix(text[1..close]) && text[(close + 2)..].SequenceEqual(expected);

        // "{worker id} / {pid}", each a number or N/A, as @inertiajs/core prints in cluster mode.
        static bool IsWorkerPrefix(ReadOnlySpan<char> prefix) =>
            prefix.IndexOf(" / ", StringComparison.Ordinal) is var slash and > 0
            && IsPart(prefix[..slash]) && IsPart(prefix[(slash + 3)..]);

        static bool IsPart(ReadOnlySpan<char> part) =>
            part.SequenceEqual("N/A") || (part.Length > 0 && !part.ContainsAnyExceptInRange('0', '9'));
    }

    private void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                LogKilled(_logger, process.Id);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already exited, or never started.
        }
    }

    private async Task<bool> PingAsync(string url, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!SsrHttp.IsSupported) return false; // on its own, so the trimmer drops the rest; the validator refuses UseNodeProcess() without it
        if (httpClients is null) return false;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/health");
            // Use a dedicated pool and close the socket. The port can belong to another process while our renderer starts.
            request.Options.Set(SsrHttpTransport.OwnedHealthProbeKey, true);
            request.Headers.ConnectionClose = true;
            if (options.Value.Mount is { } mount) request.Options.Set(SsrHttpTransport.MountKey, mount);
            using var response = await httpClients.CreateClient(SsrGateway.HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or InvalidOperationException or FormatException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }

    // The v3 SSR server binds the host baked into the bundle (upstream default 0.0.0.0) and serves unauthenticated /render and
    // /shutdown. Once healthy, a connection attempt to each local non-loopback address tells whether it is reachable from the network.
    internal static async Task<(bool Completed, IPAddress? Exposed)> InspectNetworkAsync(
        int port, CancellationToken cancellationToken, Func<IPAddress[]>? snapshot = null)
    {
        snapshot ??= static () => NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a => a.Address))
            .Where(a => !IPAddress.IsLoopback(a) && !a.IsIPv6LinkLocal && (a.AddressFamily == AddressFamily.InterNetwork || Socket.OSSupportsIPv6))
            .Take(8).ToArray();

        IPAddress[] addresses;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                addresses = snapshot();
                break;
            }
            // Linux can report an invalid address while enumerating interfaces. Retry a fresh snapshot once.
            catch (Exception ex) when (ex is NetworkInformationException or ArgumentException)
            {
                if (attempt != 0) return (false, null);
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var address in addresses)
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(250));
            try
            {
                await socket.ConnectAsync(address, port, timeout.Token).ConfigureAwait(false);
                return (true, address);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Refused or timed out: the server is not reachable on this address; try the next one.
                continue;
            }
        }

        return (true, null);
    }

    private static bool IsOccupied(int port, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); }
        catch (SocketException) { return true; }
        return false;
    }

    private void StartupFailure(SsrOptions ssr, string message)
    {
        LogStartupFailure(_logger, message);
        Fail(ssr, message);
    }

    private static void Fail(SsrOptions ssr, string message)
    {
        if (ssr.Mode == SsrMode.Required)
        {
            throw new InertiaSsrException($"Inertia SSR failed (startup): {message}", "startup");
        }
    }

    private sealed class Instance(int index, int port, ProcessStartInfo startInfo)
    {
        public int Index { get; } = index;
        public int Port { get; } = port;
        public ProcessStartInfo StartInfo { get; } = startInfo;
        public Process? Process { get; set; }
        public bool Ready { get; set; }
        public long ReadyAt { get; set; }
        public bool ReportedReady { get; set; }
        public bool Warm { get; set; }
        public StrongBox<bool> Announced { get; set; } = new();
        public Task Supervisor { get; set; } = Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The Vite dev server is running: SSR goes through it and no Node SSR process is started.")]
    private static partial void LogDevServer(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "SSR bundle not found ({Bundle}, under {ContentRoot}); no Node SSR process is started and pages render on the client. Build it with `vite build --ssr`.")]
    private static partial void LogBundleMissing(ILogger logger, string bundle, string contentRoot);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start the Node SSR process '{Executable}'. Is Node installed and on PATH?")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string executable);

    [LoggerMessage(Level = LogLevel.Information, Message = "Started the Node SSR process {ProcessId}: {Executable} {Arguments}")]
    private static partial void LogSpawned(ILogger logger, int processId, string executable, string arguments);

    [LoggerMessage(Level = LogLevel.Information, Message = "The SSR server at {Url} is healthy.")]
    private static partial void LogHealthy(ILogger logger, string url);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The managed SSR server's network exposure could not be checked. Verify the loopback binding.")]
    private static partial void LogInspectionUnavailable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The SSR server also accepts connections on {Address}:{Port}. It serves unauthenticated /render and /shutdown endpoints; bind it to loopback with inertia({{ ssr: {{ host: '127.0.0.1' }} }}) in the Vite config.")]
    private static partial void LogExposed(ILogger logger, string address, int port);

    [LoggerMessage(Level = LogLevel.Error, Message = "Stopped the SSR server: it also accepts connections on {Address}:{Port} and serves unauthenticated /render and /shutdown endpoints. Bind it to loopback with inertia({{ ssr: {{ host: '127.0.0.1' }} }}) in the Vite config, or set NodeProcess.AllowNetworkExposure. Pages render on the client.")]
    private static partial void LogExposedStopped(ILogger logger, string address, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Something answers at {Url}/health, but the Node SSR process has not printed \"{ReadyOutput}\", so it takes no renders. A custom SSR server must print that line once it listens (or set NodeProcess.ReadyOutput to the line it prints); otherwise another process holds the port.")]
    private static partial void LogUnannounced(ILogger logger, string url, string readyOutput);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The SSR server at {Url} did not become healthy within {Timeout}; pages render on the client until it does.")]
    private static partial void LogStartupTimeout(ILogger logger, string url, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Error, Message = "The SSR servers at {Urls} did not become healthy within {Timeout}. With NodeProcess.Instances > 1 every instance needs its own port: the SSR entry must listen on process.env.INERTIA_SSR_PORT, e.g. createServer(render, {{ port: Number(process.env.INERTIA_SSR_PORT) }}).")]
    private static partial void LogInstancesNotHealthy(ILogger logger, string urls, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The SSR server at {Url} failed {Failures} health checks in a row; killing it so it can be restarted.")]
    private static partial void LogUnresponsive(ILogger logger, string url, int failures);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The SSR server {Url} is reached over plain HTTP: page props cross the network unencrypted. Use HTTPS or keep the renderer on a private network.")]
    private static partial void LogPlainHttpRemote(ILogger logger, string url);

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed SSR startup failed: {Reason}")]
    private static partial void LogStartupFailure(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping the owned Node SSR processes.")]
    private static partial void LogStopping(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void LogOutput(ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Line}")]
    private static partial void LogErrorOutput(ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Node SSR process exited unexpectedly with code {ExitCode}.")]
    private static partial void LogExited(ILogger logger, int exitCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restarting the Node SSR process in {Delay}.")]
    private static partial void LogRestarting(ILogger logger, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Information, Message = "The Node SSR process stopped.")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopped the owned Node SSR process tree {ProcessId}.")]
    private static partial void LogKilled(ILogger logger, int processId);
}
