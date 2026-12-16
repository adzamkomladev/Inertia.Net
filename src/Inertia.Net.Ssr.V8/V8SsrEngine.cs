using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Status = Inertia.Net.V8Native.Status;

namespace Inertia.Net;

internal sealed partial class V8SsrEngine(V8SsrOptions options, SsrOptions ssr, string contentRoot, ILogger logger) : ISsrEngine
{
    private static readonly Meter Meter = new("Inertia.Net.Ssr.V8");
    private static readonly Counter<long> Replacements = Meter.CreateCounter<long>("inertia.ssr.v8.worker.replacements");
    private readonly BlockingCollection<Job> _jobs = new(ssr.ExperimentalAdaptivePool?.MaxWorkers ?? options.Workers);
    private SsrAdaptivePool<Worker>? _adaptive;
    private byte[]? _warmPage;
    internal int WarmWorkers => _workers.Count(w => w.Warm) + (_adaptive?.Snapshot().Count(w => w.Warm) ?? 0);
    private readonly Lock _lifecycle = new();
    private Worker[] _workers = [];
    private byte[] _source = [];
    private volatile bool _ready;
    private bool _stopping;
    private int _disposed;

    public string Name => "v8";
    public bool IsReady => _ready;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!(OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.X64) &&
            !(OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64))
        {
            LogStartupFailure(logger, "The embedded V8 engine requires Linux x64 with glibc 2.39 or newer, or Windows x64 or arm64.", null);
            return;
        }

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(ssr.Warmup is not null && ssr.WorkerWarmupTimeout < options.StartupTimeout
            ? ssr.WorkerWarmupTimeout : options.StartupTimeout);
        try
        {
            if (V8Native.AbiVersion() != V8Native.Abi)
                throw new InvalidOperationException("The embedded V8 native library has an incompatible ABI.");

            var source = await File.ReadAllBytesAsync(Path.GetFullPath(options.BundlePath, contentRoot), startup.Token)
                .ConfigureAwait(false);
            if (ssr.Warmup is { } warmup)
            {
                _warmPage = await warmup.CaptureAsync(startup.Token).ConfigureAwait(false);
            }
            lock (_lifecycle)
            {
                if (_stopping) return;
                _source = source;
                _workers = new Worker[ssr.ExperimentalAdaptivePool?.MinWorkers ?? options.Workers];
                for (var i = 0; i < _workers.Length; i++) _workers[i] = new Worker(this, i, startup.Token);
                foreach (var worker in _workers) worker.Start();
            }

            await Task.WhenAll(_workers.Select(static worker => worker.Started)).WaitAsync(startup.Token).ConfigureAwait(false);
            startup.Token.ThrowIfCancellationRequested();
            lock (_lifecycle)
            {
                if (_stopping) return;
                if (ssr.ExperimentalAdaptivePool is not null)
                    _adaptive = new(ssr, Name, options.StartupTimeout, token =>
                    {
                        var worker = new Worker(this, -1, token);
                        worker.Start();
                        return worker;
                    }, static worker => worker.Started, () => _jobs.Count > 0);
                _ready = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            StopAccepting();
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or OperationCanceledException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            StopAccepting();
            cancellationToken.ThrowIfCancellationRequested();
            LogStartupFailure(logger, startup.IsCancellationRequested ? "The V8 bundle startup deadline elapsed."
                : "The V8 native library or bundle could not be initialized.", error);
        }
        finally { _warmPage = null; }
    }

    public ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
    {
        if (!_ready) return new(Unavailable());

        var job = new Job(pageJson, cancellationToken);
        job.Registration = cancellationToken.UnsafeRegister(static state => ((Job)state!).CancelWaiting(), job);
        bool ready;
        lock (_lifecycle)
        {
            ready = _ready;
            if (ready && _jobs.TryAdd(job)) return new(job.Completion.Task);
        }

        job.Registration.Dispose();
        if (!ready) return new(Unavailable());
        return new(SsrEngineResult.Failed(SsrFailure.Overloaded, "All V8 workers and dispatch slots are occupied."));
    }

    private static SsrEngineResult Unavailable() =>
        SsrEngineResult.Failed(SsrFailure.NotReady, "The V8 renderer is unavailable.");

    private void StopAccepting()
    {
        lock (_lifecycle)
        {
            if (_stopping) return;
            _ready = false;
            _stopping = true;
            _adaptive?.Dispose();
            if (_adaptive is not null) _workers = [.. _workers, .. _adaptive.Snapshot()];
            _jobs.CompleteAdding();
            foreach (var worker in _workers) worker.Stop();
            while (_jobs.TryTake(out var job))
            {
                if (job.TryTake()) job.Completion.SetResult(Unavailable());
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        StopAccepting();
        var stopped = true;
        var shutdownStarted = Stopwatch.GetTimestamp();
        foreach (var worker in _workers)
        {
            var remaining = TimeSpan.FromSeconds(5) - Stopwatch.GetElapsedTime(shutdownStarted);
            if (worker.Join(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero)) continue;
            stopped = false;
            LogShutdownTimeout(logger);
        }
        if (stopped) _jobs.Dispose();
    }

    private sealed class Job(ReadOnlyMemory<byte> page, CancellationToken token)
    {
        private int _claimed;
        public ReadOnlyMemory<byte> Page { get; } = page;
        public CancellationToken Token { get; } = token;
        public TaskCompletionSource<SsrEngineResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Registration { get; set; }

        public bool TryTake()
        {
            var taken = Interlocked.Exchange(ref _claimed, 1) == 0;
            Registration.Dispose();
            return taken;
        }

        public void CancelWaiting()
        {
            if (Interlocked.Exchange(ref _claimed, 1) == 0)
                Completion.SetResult(SsrEngineResult.Failed(SsrFailure.Timeout, "The V8 render was cancelled while waiting for a worker."));
        }
    }

    private sealed class Worker
    {
        private readonly V8SsrEngine _engine;
        private readonly Thread _thread;
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationToken _startup;
        private readonly Lock _nativeLock = new();
        private nint _native;
        private volatile bool _stopping;
        private readonly bool _extra;
        public volatile bool Warm;

        public Worker(V8SsrEngine engine, int index, CancellationToken startup)
        {
            _engine = engine;
            _extra = index < 0;
            _startup = startup;
            _thread = new Thread(Run, 8 * 1024 * 1024) { Name = $"Inertia V8 {index}", IsBackground = true };
        }

        public Task Started => _started.Task;
        public void Start() => _thread.Start();
        public bool Join(TimeSpan timeout) => !_thread.IsAlive || _thread.Join(timeout);

        public void Stop()
        {
            lock (_nativeLock)
            {
                _stopping = true;
                if (_native != 0) V8Native.Interrupt(_native);
            }
        }

        private void Interrupt()
        {
            lock (_nativeLock)
            {
                if (_native != 0) V8Native.Interrupt(_native);
            }
        }

        private void Run()
        {
            var ssr = _engine.Settings;
            try
            {
                Create(_startup);
                WarmGeneration(!_extra, _startup);
                SsrWorkerMetrics.State(ssr, _engine.Name, "ready", 1);
                _started.SetResult();

                foreach (var job in _extra ? _engine._adaptive!.Consume(this, _engine._jobs) : _engine._jobs.GetConsumingEnumerable())
                {
                    if (!job.TryTake()) continue;
                    if (_stopping)
                    {
                        job.Completion.SetResult(Unavailable());
                        continue;
                    }

                    SsrEngineResult result;
                    bool replace;
                    SsrWorkerMetrics.State(ssr, _engine.Name, "busy", 1);
                    try
                    {
                        result = Render(job, out replace);
                    }
                    catch (Exception)
                    {
                        replace = true;
                        result = SsrEngineResult.Failed(SsrFailure.Unknown, "The V8 bridge failed during rendering.");
                    }

                    // Native code no longer uses the input buffer or the render's cancellation callback.
                    SsrWorkerMetrics.State(ssr, _engine.Name, "busy", -1);
                    var recovering = replace && ssr.Warmup is not null ? ssr.WorkerLimiter : null;
                    recovering?.Recovering(1);
                    job.Completion.SetResult(result);
                    try
                    {
                        if (!replace || _stopping) continue;
                        Release();
                        using var timeout = new CancellationTokenSource(_engine.StartupTimeout);
                        Create(timeout.Token);
                        WarmGeneration(false, timeout.Token);
                        Replacements.Add(1);
                        SsrWorkerMetrics.Event(ssr, _engine.Name, "replacement");
                    }
                    finally { recovering?.Recovering(-1); }
                }
            }
            catch (Exception error)
            {
                if (!_started.TrySetException(error) && !_stopping)
                {
                    LogRecoveryFailure(_engine.Logger, error);
                    _engine.StopAccepting();
                }
            }
            finally
            {
                if (Started.IsCompletedSuccessfully) SsrWorkerMetrics.State(ssr, _engine.Name, "ready", -1);
                SsrWorkerMetrics.State(ssr, _engine.Name, "retiring", 1);
                Release();
                SsrWorkerMetrics.State(ssr, _engine.Name, "retiring", -1);
            }
        }

        private void WarmGeneration(bool initial, CancellationToken token)
        {
            var ssr = _engine.Settings;
            if (ssr.Warmup is not { } warmup) return;
            Warm = warmup.Run(_engine.Name, _engine._warmPage, initial, (bytes, ct) => Render(new Job(bytes, ct), out _), token);
            if (!Warm)
            {
                Release();
                Create(token);
            }
        }

        private unsafe void Create(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worker = V8Native.Create((ulong)_engine.HeapLimitBytes);
            if (worker == 0) throw new InvalidOperationException("V8 could not create an isolate.");

            lock (_nativeLock)
            {
                _native = worker;
                if (_stopping) throw new OperationCanceledException();
            }

            using var cancellation = cancellationToken.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this);
            if (_engine.LogJavaScriptConsole) V8Native.EnableConsole(worker);
            fixed (byte* source = _engine._source)
            {
                var status = V8Native.Load(worker, source, _engine._source.Length);
                if (status != Status.Ok) throw new InvalidOperationException($"The V8 bundle load failed ({status}).");
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        private void Release()
        {
            Warm = false;
            nint worker;
            lock (_nativeLock)
            {
                worker = _native;
                _native = 0;
            }
            if (worker != 0) V8Native.Free(worker);
        }

        private unsafe SsrEngineResult Render(Job job, out bool replace)
        {
            // Dispose the registration before testing cancellation or reusing the isolate.
            byte* output;
            int length;
            Status status;
            using (job.Token.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this))
            {
                fixed (byte* input = job.Page.Span)
                    output = V8Native.Render(_native, input, job.Page.Length, _engine.MaxResponseBytes, out length, out status);
            }

            if (_engine.LogJavaScriptConsole)
            {
                var console = V8Native.ReadConsole(_native, out var consoleLength);
                if (console is not null && consoleLength > 0)
                    EmbeddedSsrConsole.Write(_engine.Logger, _engine.Name, job.Page.Span, new ReadOnlySpan<byte>(console, consoleLength));
            }

            replace = status != Status.Ok;
            if (job.Token.IsCancellationRequested || status == Status.Interrupted)
            {
                replace = true;
                return SsrEngineResult.Failed(SsrFailure.Timeout, "The V8 render was interrupted.");
            }
            if (status == Status.HeapLimit)
                return SsrEngineResult.Failed(SsrFailure.RenderError, "The V8 isolate reached its heap limit.");
            if (status == Status.ScriptError)
                return SsrEngineResult.Failed(SsrFailure.RenderError, "The V8 script threw, rejected, or left the render pending.");
            if (status == Status.ResponseTooLarge || length > _engine.MaxResponseBytes)
                return SsrEngineResult.Failed(SsrFailure.ResponseTooLarge, "The V8 render exceeded Ssr.MaxResponseBytes.");
            if (status == Status.Ok && output != null && length > 0 &&
                SsrGateway.ParseEmbeddedRender(new ReadOnlySpan<byte>(output, length)) is { } rendered)
                return SsrEngineResult.Rendered(rendered);

            replace = true;
            return SsrEngineResult.Failed(SsrFailure.InvalidResponse, "renderInertiaPage did not return a valid SSR response.");
        }
    }

    private TimeSpan StartupTimeout => options.StartupTimeout;
    private SsrOptions Settings => ssr;
    private long HeapLimitBytes => options.HeapLimitBytes;
    private int MaxResponseBytes => (int)Math.Min(ssr.MaxResponseBytes, int.MaxValue);
    private bool LogJavaScriptConsole => options.LogJavaScriptConsole;
    private ILogger Logger => logger;

    [LoggerMessage(Level = LogLevel.Error, Message = "V8 SSR startup failed. {Reason}")]
    private static partial void LogStartupFailure(ILogger logger, string reason, Exception? error);

    [LoggerMessage(Level = LogLevel.Error, Message = "A V8 SSR worker could not recover. The renderer is unavailable.")]
    private static partial void LogRecoveryFailure(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "A V8 SSR worker did not shut down within five seconds.")]
    private static partial void LogShutdownTimeout(ILogger logger);
}
