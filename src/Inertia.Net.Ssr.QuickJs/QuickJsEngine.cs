using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>
/// Renders on <see cref="QuickJsSsrOptions.Workers"/> dedicated threads, each owning one QuickJS runtime and context made from bytecode
/// compiled once at startup. A render's deadline and the request interrupt the script; a worker replaces its runtime after
/// about <see cref="QuickJsSsrOptions.RecycleAfterRenders"/> renders (each runtime draws its own count within ±25%, so workers do not
/// rebuild together), above <see cref="QuickJsSsrOptions.MaxHeapBytes"/>, or after an
/// interrupted, out-of-memory or stuck render, or a failed one that left jobs queued. A render's task completes once its worker is done
/// with the page buffer, before any runtime replacement; one cancelled while queued completes at once and is never read. Bundle loading at startup is bounded by <see cref="QuickJsSsrOptions.StartupTimeout"/>.
/// </summary>
internal sealed partial class QuickJsEngine : ISsrEngine
{
    private const int StackBytes = 8 * 1024 * 1024; // each worker thread's stack
    private const int ScriptStackBytes = 6 * 1024 * 1024; // the part QuickJS may use; the rest is for native frames
    private const int HeapCheckInterval = 50; // qb_memory walks the heap, so it is not read after every render
    private static readonly byte[] RenderFunction = "renderInertiaPage\0"u8.ToArray();

    private readonly QuickJsSsrOptions _options;
    private readonly SsrOptions _ssr;
    private readonly string _bundlePath;
    private readonly ILogger _logger;
    // The gateway bounds active calls by the worker count (at most 64). Cancelled calls release their
    // gateway slots before a recycling worker can dequeue them, so dispatch needs its own bound too.
    private readonly BlockingCollection<Job> _jobs = new(64);
    private Worker[] _workers = [];
    private SsrAdaptivePool<Worker>? _adaptive;
    private byte[]? _warmPage;
    internal int WarmWorkers => _workers.Count(w => w.Warm) + (_adaptive?.Snapshot().Count(w => w.Warm) ?? 0);
    private byte[]? _bytecode;
    private volatile bool _ready;
    private int _disposed;

    public QuickJsEngine(QuickJsSsrOptions options, SsrOptions ssr, string contentRoot, ILogger logger)
    {
        _options = options;
        _ssr = ssr;
        _bundlePath = Path.IsPathRooted(options.BundlePath) ? options.BundlePath : Path.Join(contentRoot, options.BundlePath);
        _logger = logger;
    }

    public string Name => "quickjs";

    public bool IsReady => _ready;

    /// <summary>Runtimes replaced so far (all workers); for tests.</summary>
    internal int Recycles;

    /// <summary>The renders a new runtime serves before it is replaced, from the configured count; a seam for exact counts in tests.</summary>
    internal Func<int, int> RecycleThreshold { get; init; } = static renders => Jitter(renders, Random.Shared.NextDouble());

    /// <summary>The configured count scaled by 0.75 + sample / 2, at least one: within ±25% for a sample in [0, 1).</summary>
    internal static int Jitter(int renders, double sample) => (int)Math.Clamp(Math.Round(renders * (0.75 + sample / 2)), 1, int.MaxValue);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_bundlePath))
        {
            LogBundleMissing(_logger, _bundlePath);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        // Workers of a deferred startup warm once the app has started, so their warmup is not part of the startup deadline.
        var deferred = _ssr.Warmup?.Deferred == true;
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(_ssr.Warmup is not null && !deferred && _ssr.WorkerWarmupTimeout < _options.StartupTimeout
            ? _ssr.WorkerWarmupTimeout : _options.StartupTimeout);
        try
        {
            var source = await File.ReadAllBytesAsync(_bundlePath, cancellationToken).ConfigureAwait(false);
            _bytecode = await OnScriptThread(() => Compile(source, _options.MemoryLimitBytes)).ConfigureAwait(false);
            if (_ssr.Warmup is { } warmup && !deferred)
            {
                _warmPage = await warmup.CaptureAsync(startup.Token).ConfigureAwait(false);
            }
            var workers = new Worker[_ssr.ExperimentalAdaptivePool?.MinWorkers ?? _options.Workers];
            if (deferred) _ssr.Warmup!.Expect(workers.Length);
            for (var i = 0; i < workers.Length; i++) workers[i] = new Worker(this, i, startup.Token, deferred);
            _workers = workers;
            await Task.WhenAll(workers.Select(worker => worker.Started)).ConfigureAwait(false);
            startup.Token.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            LogNativeMissing(_logger, ex);
            Dispose();
            return;
        }
        catch (Exception ex) when (ex is QuickJsException or OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            Dispose(); // startup was cancelled while the bundle ran
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex) when (ex is QuickJsException or OperationCanceledException && startup.IsCancellationRequested)
        {
            LogStartupTimeout(_logger, _bundlePath, _options.StartupTimeout);
            Dispose();
            return;
        }
        catch (Exception ex) when (ex is QuickJsException or InvalidOperationException)
        {
            LogLoadFailed(_logger, _bundlePath, ex.Message);
            Dispose();
            return;
        }
        finally { _warmPage = null; }

        if (Volatile.Read(ref _disposed) != 0) return;
        if (_ssr.ExperimentalAdaptivePool is not null)
            _adaptive = new(_ssr, Name, _options.StartupTimeout, token => new Worker(this, -1, token),
                static worker => worker.Started, () => _jobs.Count > 0);
        _ready = true;
        var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        LogReady(_logger, _workers.Length, _bundlePath, elapsed);
    }

    public ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
    {
        if (!_ready) return new(SsrEngineResult.Failed(SsrFailure.Unknown, "The QuickJS renderer is not running."));
        var job = new Job(pageJson, cancellationToken);
        // A job still queued when its render is cancelled (a worker busy or reloading its runtime) completes at once; no worker reads it.
        job.Cancellation = cancellationToken.UnsafeRegister(static state => ((Job)state!).CancelIfQueued(), job);
        var enqueued = false;
        try
        {
            enqueued = _jobs.TryAdd(job);
            if (!enqueued)
            {
                return new(SsrEngineResult.Failed(SsrFailure.Overloaded, "All QuickJS dispatch slots are occupied."));
            }
        }
        catch (InvalidOperationException)
        {
            return new(SsrEngineResult.Failed(SsrFailure.Unknown, "The QuickJS renderer has stopped."));
        }
        finally
        {
            if (!enqueued) job.Cancellation.Dispose();
        }

        return new(job.Completion.Task);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _ready = false;
        _adaptive?.Dispose();
        _jobs.CompleteAdding(); // the workers finish the renders already queued, then free their runtimes
        foreach (var worker in _workers.Concat(_adaptive?.Snapshot() ?? []))
        {
            if (!worker.Join(TimeSpan.FromSeconds(5)))
            {
                worker.Interrupt();
                worker.Join(TimeSpan.FromSeconds(5));
            }
        }

        _jobs.Dispose();
    }

    // QuickJS needs more stack than a thread-pool thread may have.
    private static Task<T> OnScriptThread<T>(Func<T> work)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try { result.SetResult(work()); }
            catch (Exception ex) { result.SetException(ex); }
        }, StackBytes) { IsBackground = true, Name = "Inertia QuickJS compile" }.Start();
        return result.Task;
    }

    private static unsafe byte[] Compile(byte[] source, long memoryLimit)
    {
        var runtime = NewRuntime(memoryLimit);
        try
        {
            var terminated = new byte[source.Length + 1]; // NUL-terminated, as the parser requires
            source.CopyTo(terminated, 0);
            nuint length;
            fixed (byte* text = terminated)
            {
                var bytecode = QuickJsNative.qb_compile(runtime, text, (nuint)source.Length, &length);
                if (bytecode is null) throw new QuickJsException(QuickJsNative.LastError(runtime));
                try { return new ReadOnlySpan<byte>(bytecode, checked((int)length)).ToArray(); }
                finally { QuickJsNative.qb_free(bytecode); }
            }
        }
        finally
        {
            QuickJsNative.qb_runtime_free(runtime);
        }
    }

    private static nint NewRuntime(long memoryLimit)
    {
        var runtime = QuickJsNative.qb_runtime_new((nuint)memoryLimit, ScriptStackBytes);
        return runtime != 0 ? runtime : throw new QuickJsException("QuickJS could not create a runtime.");
    }

    private sealed class Job(ReadOnlyMemory<byte> page, CancellationToken cancellationToken)
    {
        private int _state; // 0 queued, 1 taken by a worker, 2 cancelled while queued, 3 timed out while its worker rebuilt the runtime,
        // 4 rendered after that rebuild

        public ReadOnlyMemory<byte> Page { get; private set; } = page;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public TaskCompletionSource<SsrEngineResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Cancellation { get; set; }

        // The worker owns the page buffer only once it takes the job; false when the job was cancelled (and completed) first.
        public bool TryTake()
        {
            var taken = Interlocked.CompareExchange(ref _state, 1, 0) == 0;
            Cancellation.Dispose();
            return taken;
        }

        public void CancelIfQueued()
        {
            if (Interlocked.CompareExchange(ref _state, 2, 0) == 0)
            {
                Page = default; // release the page immediately, even while the cancelled job waits in the queue
                Completion.TrySetResult(SsrEngineResult.Failed(SsrFailure.Timeout, "The render was cancelled before a QuickJS worker took it."));
            }
        }

        // A rebuild never reads the page, so the deadline completes the job without waiting for the new runtime.
        public void Abandon()
        {
            if (Interlocked.CompareExchange(ref _state, 3, 1) == 1)
                Completion.TrySetResult(SsrEngineResult.Failed(SsrFailure.Timeout, "The render deadline passed while its QuickJS worker rebuilt the runtime."));
        }

        // False when Abandon completed the job first.
        public bool Resume() => Interlocked.CompareExchange(ref _state, 4, 1) == 1;
    }

    private sealed class Worker
    {
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);
        private readonly QuickJsEngine _engine;
        private readonly Thread _thread;
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationToken _startup;
        private readonly Lock _runtimeLock = new(); // Interrupt from other threads never reaches a runtime being freed
        private nint _runtime;
        private nint _context;
        private int _renders;
        private int _recycleAt;
        private bool _tainted; // the last render may have left state that another page's render would see
        private readonly bool _extra;
        private bool _batchPending; // warms with the startup batch once the app publishes it
        private int _failures;
        private long _retryAt;
        public volatile bool Warm;

        public Worker(QuickJsEngine engine, int index, CancellationToken startup, bool deferred = false)
        {
            _engine = engine;
            _extra = index < 0;
            _startup = startup;
            _batchPending = deferred && !_extra;
            _thread = new Thread(Run, StackBytes) { IsBackground = true, Name = $"Inertia QuickJS {index}" };
            _thread.Start();
        }

        public Task Started => _started.Task;

        public bool Join(TimeSpan timeout) => !_thread.IsAlive || _thread.Join(timeout);

        // From another thread: stops the running render (or bundle evaluation) at QuickJS's next interrupt check.
        public void Interrupt()
        {
            lock (_runtimeLock)
            {
                if (_runtime != 0) QuickJsNative.qb_interrupt(_runtime);
            }
        }

        private void Run()
        {
            var ssr = _engine._ssr;
            try
            {
                using var interrupt = _startup.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this);
                Create(_startup);
                if (!_batchPending)
                {
                    WarmGeneration(!_extra, _startup);
                    if (!_extra && !Warm && ssr is { Warmup: not null, Mode: SsrMode.Required })
                        throw new InvalidOperationException("SSR worker warmup failed.");
                }
            }
            catch (Exception ex)
            {
                Free();
                if (_batchPending)
                {
                    _batchPending = false;
                    ssr.Warmup!.Report(false);
                }
                _started.SetException(ex);
                return;
            }

            SsrWorkerMetrics.State(ssr, _engine.Name, "ready", 1);
            _started.SetResult();
            try
            {
                if (_batchPending)
                {
                    Serve(ssr.Warmup!.Published);
                    if (!_engine._jobs.IsAddingCompleted) WarmBatch();
                }
                Serve(CancellationToken.None);
            }
            catch (ObjectDisposedException)
            {
                // Disposed while waiting for work.
            }
            finally
            {
                if (_batchPending)
                {
                    _batchPending = false;
                    ssr.Warmup!.Report(false);
                }
                SsrWorkerMetrics.State(ssr, _engine.Name, "ready", -1);
                SsrWorkerMetrics.State(ssr, _engine.Name, "retiring", 1);
                Free();
                SsrWorkerMetrics.State(ssr, _engine.Name, "retiring", -1);
            }
        }

        private void Serve(CancellationToken until)
        {
            try
            {
                foreach (var job in _extra ? _engine._adaptive!.Consume(this, _engine._jobs) : _engine._jobs.GetConsumingEnumerable(until))
                {
                    Handle(job);
                    if (until.IsCancellationRequested) return;
                }
            }
            catch (OperationCanceledException) when (until.IsCancellationRequested) { }
        }

        private void Handle(Job job)
        {
            var ssr = _engine._ssr;
            if (!job.TryTake()) return;
            if (_context == 0 && !Recover(job)) return;
            SsrWorkerMetrics.State(ssr, _engine.Name, "busy", 1);
            SsrEngineResult result;
            bool recycle;
            try
            {
                result = Render(job, out recycle);
            }
            catch (Exception ex)
            {
                result = SsrEngineResult.Failed(SsrFailure.Unknown, "The QuickJS render failed: " + ex.Message);
                recycle = true;
            }

            // The page buffer is no longer read, so the request goes on before the runtime is rebuilt for the next job.
            SsrWorkerMetrics.State(ssr, _engine.Name, "busy", -1);
            var recovering = recycle && ssr.Warmup is not null ? ssr.WorkerLimiter : null;
            recovering?.Recovering(1);
            job.Completion.SetResult(result);
            if (recycle)
            {
                try { Recycle(warm: true); }
                finally { recovering?.Recovering(-1); }
            }
        }

        // A worker left without a runtime rebuilds it for the next job, at most once per backoff interval. The job's deadline still
        // applies: it completes as a timeout if the rebuild outlasts it.
        private bool Recover(Job job)
        {
            if (Stopwatch.GetTimestamp() >= _retryAt)
            {
                bool recycled;
                using (job.CancellationToken.UnsafeRegister(static state => ((Job)state!).Abandon(), job))
                    recycled = Recycle(warm: false);
                if (!job.Resume()) return false;
                if (recycled) return true;
            }
            job.Completion.SetResult(SsrEngineResult.Failed(SsrFailure.Unknown, "The QuickJS worker has no runtime."));
            return false;
        }

        private void WarmBatch()
        {
            _batchPending = false;
            var warm = false;
            try
            {
                if (_engine._ssr.Warmup!.Batch is not { } page) return;
                if (_context == 0 && !Recycle(warm: false)) return;
                using var timeout = new CancellationTokenSource(_engine._options.StartupTimeout);
                using var registration = timeout.Token.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this);
                WarmGeneration(true, timeout.Token, page);
                warm = Warm;
            }
            catch (Exception ex) when (ex is QuickJsException or InvalidOperationException or OperationCanceledException)
            {
                Free(); // the next job rebuilds it
            }
            finally { _engine._ssr.Warmup!.Report(warm); }
        }

        // A warmup that never reached the runtime, or a warm render that left nothing behind, keeps the loaded context.
        private void WarmGeneration(bool initial, CancellationToken token, byte[]? batch = null)
        {
            var ssr = _engine._ssr;
            if (ssr.Warmup is not { } warmup || (!initial && warmup.Deferred)) return;
            var tainted = false;
            Warm = warmup.Run(_engine.Name, batch ?? _engine._warmPage, initial, (bytes, ct) =>
            {
                var result = Render(new Job(bytes, ct), out _);
                tainted |= _tainted;
                return result;
            }, token, out _);
            _renders = 0; // the maintenance render is not a visitor, even with RecycleAfterRenders = 1
            if (tainted)
            {
                Free();
                Create(token); // never lend a possibly interrupted context to a visitor
            }
        }

        // Published before the bundle runs, so Interrupt reaches top-level code that does not finish; Free releases it on failure.
        private unsafe void Create(CancellationToken cancellationToken)
        {
            var runtime = NewRuntime(_engine._options.MemoryLimitBytes);
            lock (_runtimeLock) _runtime = runtime;
            if (_engine._options.LogJavaScriptConsole) QuickJsNative.qb_console_enable(runtime);
            if (cancellationToken.IsCancellationRequested) Interrupt(); // cancelled before the runtime could be reached
            fixed (byte* bytecode = _engine._bytecode)
            fixed (byte* function = RenderFunction)
            {
                var context = QuickJsNative.qb_context_new(runtime, bytecode, (nuint)_engine._bytecode!.Length, function);
                if (context == 0) throw new QuickJsException(QuickJsNative.LastError(runtime));
                _context = context;
            }

            _renders = 0;
            _recycleAt = _engine.RecycleThreshold(_engine._options.RecycleAfterRenders);
        }

        private void Free()
        {
            Warm = false;
            if (_context != 0) QuickJsNative.qb_context_free(_context);
            _context = 0;
            nint runtime;
            lock (_runtimeLock) (runtime, _runtime) = (_runtime, 0);
            if (runtime != 0) QuickJsNative.qb_runtime_free(runtime);
        }

        // Never throws: a failed or timed-out replacement leaves the next render to retry with a fresh runtime after a backoff.
        private bool Recycle(bool warm)
        {
            Free();
            Interlocked.Increment(ref _engine.Recycles);
            SsrWorkerMetrics.Event(_engine._ssr, _engine.Name, "replacement");
            try
            {
                using var timeout = new CancellationTokenSource(_engine._options.StartupTimeout);
                using var registration = timeout.Token.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this);
                Create(timeout.Token);
                if (warm) WarmGeneration(false, timeout.Token);
                _failures = 0;
                _retryAt = 0;
                return true;
            }
            catch (Exception ex) when (ex is QuickJsException or InvalidOperationException or OperationCanceledException)
            {
                Free();
                var delay = TimeSpan.FromSeconds(Math.Min(MaxRetryDelay.TotalSeconds, 1 << Math.Min(++_failures - 1, 5)));
                _retryAt = Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * Stopwatch.Frequency);
                LogLoadFailed(_engine._logger, _engine._bundlePath, ex.Message);
                return false;
            }
        }

        private unsafe SsrEngineResult Render(Job job, out bool recycle)
        {
            recycle = false;
            _tainted = false;
            QuickJsNative.qb_clear_interrupt(_runtime);
            byte* output;
            nuint length;
            int failure;
            using (job.CancellationToken.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this))
            {
                fixed (byte* json = job.Page.Span)
                {
                    output = QuickJsNative.qb_render(_context, json, (nuint)job.Page.Length, &length, &failure);
                }
            }

            recycle = ++_renders >= _recycleAt;
            SsrEngineResult result;
            try
            {
                if (_engine._options.LogJavaScriptConsole)
                {
                    var console = QuickJsNative.qb_console_read(_runtime, out var consoleLength);
                    if (console is not null && consoleLength > 0)
                        EmbeddedSsrConsole.Write(_engine._logger, _engine.Name, job.Page.Span, new ReadOnlySpan<byte>(console, consoleLength));
                }
                if (output is null)
                {
                    var error = QuickJsNative.LastError(_runtime);
                    // Jobs a failed render left behind would run in another request's render, so its context is discarded with them.
                    _tainted = failure is QuickJsNative.Interrupted or QuickJsNative.OutOfMemory or QuickJsNative.Stuck
                        || QuickJsNative.qb_jobs_pending(_runtime) != 0;
                    recycle |= _tainted;
                    result = failure switch
                    {
                        QuickJsNative.Interrupted => SsrEngineResult.Failed(SsrFailure.Timeout, "The QuickJS render was interrupted."),
                        QuickJsNative.OutOfMemory => SsrEngineResult.Failed(SsrFailure.RenderError,
                            $"The render needed more than QuickJsSsrOptions.MemoryLimitBytes ({_engine._options.MemoryLimitBytes} bytes)."),
                        _ => Failed(error),
                    };
                }
                else
                {
                    var bytes = new ReadOnlySpan<byte>(output, checked((int)length));
                    if (bytes.Length > _engine._ssr.MaxResponseBytes)
                    {
                        result = SsrEngineResult.Failed(SsrFailure.ResponseTooLarge,
                            $"The QuickJS render is larger than Ssr.MaxResponseBytes ({_engine._ssr.MaxResponseBytes} bytes).");
                    }
                    else
                    {
                        result = SsrGateway.ParseEmbeddedRender(bytes) is { } render
                            ? SsrEngineResult.Rendered(render)
                            : SsrEngineResult.Failed(SsrFailure.InvalidResponse, "renderInertiaPage did not return {\"head\": [...], \"body\": \"...\"}, as an object or as JSON text.");
                    }
                }
            }
            finally { if (output is not null) QuickJsNative.qb_release(_context, output); }

            if (!recycle && _renders % HeapCheckInterval == 0) recycle = QuickJsNative.qb_memory(_runtime) > _engine._options.MaxHeapBytes;
            return result;
        }

        // "render: <message>\n<stack>" from the bridge.
        private static SsrEngineResult Failed(string error)
        {
            if (error.StartsWith("render: ", StringComparison.Ordinal)) error = error["render: ".Length..];
            var newline = error.IndexOf('\n', StringComparison.Ordinal);
            return newline < 0
                ? SsrEngineResult.Failed(SsrFailure.RenderError, error)
                : SsrEngineResult.Failed(SsrFailure.RenderError, error[..newline], error[(newline + 1)..]);
        }
    }

    private sealed class QuickJsException(string message) : Exception(message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The QuickJS SSR bundle {Path} does not exist: pages render on the client. Build it, or set QuickJsSsrOptions.BundlePath.")]
    private static partial void LogBundleMissing(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "The QuickJS native library (inertia_quickjs) could not be loaded on this platform: pages render on the client.")]
    private static partial void LogNativeMissing(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The QuickJS SSR bundle {Path} could not be loaded: {Error}")]
    private static partial void LogLoadFailed(ILogger logger, string path, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The QuickJS SSR bundle {Path} did not finish loading within QuickJsSsrOptions.StartupTimeout ({Timeout}): pages render on the client.")]
    private static partial void LogStartupTimeout(ILogger logger, string path, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Information, Message = "QuickJS SSR started {Workers} workers with {Path} in {Milliseconds} ms.")]
    private static partial void LogReady(ILogger logger, int workers, string path, long milliseconds);
}
