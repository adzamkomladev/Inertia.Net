using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>
/// Renders on <see cref="QuickJsSsrOptions.Workers"/> dedicated threads, each owning one QuickJS runtime and context made from bytecode
/// compiled once at startup. A render's deadline and the request interrupt the script; a worker replaces its runtime after
/// <see cref="QuickJsSsrOptions.RecycleAfterRenders"/> renders, above <see cref="QuickJsSsrOptions.MaxHeapBytes"/>, or after an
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

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_bundlePath))
        {
            LogBundleMissing(_logger, _bundlePath);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(_options.StartupTimeout);
        try
        {
            var source = await File.ReadAllBytesAsync(_bundlePath, cancellationToken).ConfigureAwait(false);
            _bytecode = await OnScriptThread(() => Compile(source, _options.MemoryLimitBytes)).ConfigureAwait(false);
            var workers = new Worker[_options.Workers];
            for (var i = 0; i < workers.Length; i++) workers[i] = new Worker(this, i, startup.Token);
            _workers = workers;
            // A bundle whose top-level code does not finish is interrupted when startup is cancelled or takes too long.
            using (startup.Token.UnsafeRegister(static state => { foreach (var worker in (Worker[])state!) worker.Interrupt(); }, workers))
            {
                await Task.WhenAll(workers.Select(worker => worker.Started)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            LogNativeMissing(_logger, ex);
            Dispose();
            return;
        }
        catch (QuickJsException) when (cancellationToken.IsCancellationRequested)
        {
            Dispose(); // startup was cancelled while the bundle ran
            throw new OperationCanceledException(cancellationToken);
        }
        catch (QuickJsException) when (startup.IsCancellationRequested)
        {
            LogStartupTimeout(_logger, _bundlePath, _options.StartupTimeout);
            Dispose();
            return;
        }
        catch (QuickJsException ex)
        {
            LogLoadFailed(_logger, _bundlePath, ex.Message);
            Dispose();
            return;
        }

        if (Volatile.Read(ref _disposed) != 0) return;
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
        _jobs.CompleteAdding(); // the workers finish the renders already queued, then free their runtimes
        foreach (var worker in _workers)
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
        private int _state; // 0 queued, 1 taken by a worker, 2 cancelled while queued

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
    }

    private sealed class Worker
    {
        private readonly QuickJsEngine _engine;
        private readonly Thread _thread;
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationToken _startup;
        private readonly Lock _runtimeLock = new(); // Interrupt from other threads never reaches a runtime being freed
        private nint _runtime;
        private nint _context;
        private int _renders;

        public Worker(QuickJsEngine engine, int index, CancellationToken startup)
        {
            _engine = engine;
            _startup = startup;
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
            try
            {
                Create(_startup);
            }
            catch (Exception ex)
            {
                Free();
                _started.SetException(ex);
                return;
            }

            _started.SetResult();
            try
            {
                foreach (var job in _engine._jobs.GetConsumingEnumerable())
                {
                    if (!job.TryTake()) continue;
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
                    job.Completion.SetResult(result);
                    if (recycle) Recycle();
                }
            }
            catch (ObjectDisposedException)
            {
                // Disposed while waiting for work.
            }
            finally
            {
                Free();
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
        }

        private void Free()
        {
            if (_context != 0) QuickJsNative.qb_context_free(_context);
            _context = 0;
            nint runtime;
            lock (_runtimeLock) (runtime, _runtime) = (_runtime, 0);
            if (runtime != 0) QuickJsNative.qb_runtime_free(runtime);
        }

        private void Recycle()
        {
            Free();
            Interlocked.Increment(ref _engine.Recycles);
            try
            {
                using var timeout = new CancellationTokenSource(_engine._options.StartupTimeout);
                using var registration = timeout.Token.UnsafeRegister(static state => ((Worker)state!).Interrupt(), this);
                Create(timeout.Token);
            }
            catch (QuickJsException ex)
            {
                Free();
                // A failed or timed-out replacement leaves the next render to retry with a fresh runtime.
                LogLoadFailed(_engine._logger, _engine._bundlePath, ex.Message);
            }
        }

        private unsafe SsrEngineResult Render(Job job, out bool recycle)
        {
            recycle = false;
            if (_context == 0) Recycle();
            if (_context == 0) return SsrEngineResult.Failed(SsrFailure.Unknown, "The QuickJS worker has no runtime.");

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

            recycle = ++_renders >= _engine._options.RecycleAfterRenders;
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
                    recycle |= failure is QuickJsNative.Interrupted or QuickJsNative.OutOfMemory or QuickJsNative.Stuck
                        || QuickJsNative.qb_jobs_pending(_runtime) != 0;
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
