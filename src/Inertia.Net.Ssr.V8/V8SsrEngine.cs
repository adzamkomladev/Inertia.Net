using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.InteropServices;
using System.Text;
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
    private readonly Lock _lifecycle = new();
    private Worker[] _workers = [];
    private byte[] _source = [];
    // The bundle's compiled code, from the first isolate that rendered: later isolates (replacements, a growing pool) load it instead of
    // compiling the source again. In memory only, so there is no file to trust or to match to the V8 version.
    private byte[]? _code;
    private int _codeTaken;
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

        // Workers of a deferred startup warm once the app has started, so their warmup is not part of the startup deadline.
        var deferred = ssr.Warmup?.Deferred == true;
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startup.CancelAfter(ssr.Warmup is not null && !deferred && ssr.WorkerWarmupTimeout < options.StartupTimeout
            ? ssr.WorkerWarmupTimeout : options.StartupTimeout);
        try
        {
            if (V8Native.AbiVersion() != V8Native.Abi)
                throw new InvalidOperationException("The embedded V8 native library has an incompatible ABI.");

            var bundle = await File.ReadAllBytesAsync(Path.GetFullPath(options.BundlePath, contentRoot), startup.Token)
                .ConfigureAwait(false);
            byte[] source = [.. bundle, .. RenderWrapper];
            if (ssr.Warmup is { } warmup && !deferred)
            {
                _warmPage = await warmup.CaptureAsync(startup.Token).ConfigureAwait(false);
            }
            lock (_lifecycle)
            {
                if (_stopping) return;
                _source = source;
                _workers = new Worker[ssr.ExperimentalAdaptivePool?.MinWorkers ?? options.Workers];
                if (deferred) ssr.Warmup!.Expect(_workers.Length);
                for (var i = 0; i < _workers.Length; i++) _workers[i] = new Worker(this, i, startup.Token, deferred);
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
        private int _held; // 0 held by a worker rebuilding its isolate, 1 resumed, 2 completed by its deadline meanwhile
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

        // The rebuild never reads the page, so the deadline can complete the job without waiting for the new isolate.
        public void Abandon()
        {
            if (Interlocked.CompareExchange(ref _held, 2, 0) == 0)
                Completion.SetResult(SsrEngineResult.Failed(SsrFailure.Timeout, "The V8 render deadline passed while its worker rebuilt the isolate."));
        }

        public bool Resume() => Interlocked.CompareExchange(ref _held, 1, 0) == 0;
    }

    private sealed class Worker
    {
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);
        private readonly V8SsrEngine _engine;
        private readonly Thread _thread;
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationToken _startup;
        private readonly Lock _nativeLock = new();
        private nint _native;
        private volatile bool _stopping;
        private readonly bool _extra;
        private bool _batchPending; // warms with the startup batch once the app publishes it
        private int _failures;
        private long _retryAt;
        public volatile bool Warm;

        public Worker(V8SsrEngine engine, int index, CancellationToken startup, bool deferred = false)
        {
            _engine = engine;
            _extra = index < 0;
            _startup = startup;
            _batchPending = deferred && !_extra;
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
                try
                {
                    Create(_startup);
                    if (!_batchPending)
                    {
                        WarmGeneration(!_extra, _startup);
                        if (!_extra && !Warm && ssr is { Warmup: not null, Mode: SsrMode.Required })
                            throw new InvalidOperationException("SSR worker warmup failed.");
                    }
                }
                catch (Exception error)
                {
                    Release();
                    _started.TrySetException(error);
                    return;
                }

                SsrWorkerMetrics.State(ssr, _engine.Name, "ready", 1);
                _started.SetResult();
                if (_batchPending)
                {
                    Serve(ssr.Warmup!.Published);
                    if (!_stopping) WarmBatch();
                }
                Serve(CancellationToken.None);
            }
            catch (Exception error)
            {
                if (!_stopping) LogWorkerFailure(_engine.Logger, error); // not the queue completed or disposed at shutdown
            }
            finally
            {
                if (_batchPending)
                {
                    _batchPending = false;
                    ssr.Warmup!.Report(false);
                }
                if (Started.IsCompletedSuccessfully) SsrWorkerMetrics.State(ssr, _engine.Name, "ready", -1);
                SsrWorkerMetrics.State(ssr, _engine.Name, "retiring", 1);
                Release();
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
            var ssr = _engine.Settings;
            if (!job.TryTake()) return;
            if (_stopping)
            {
                job.Completion.SetResult(Unavailable());
                return;
            }
            if (_native == 0 && !Recover(job)) return;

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
                if (replace && !_stopping) Replace(warm: true);
                else if (result.Render is not null) KeepCode();
            }
            finally { recovering?.Recovering(-1); }
        }

        // A worker left without an isolate rebuilds it for the next job, at most once per backoff interval. The job's deadline still
        // applies: it completes as a timeout if the rebuild outlasts it. A job that cannot be rendered fails as not ready.
        private bool Recover(Job job)
        {
            if (Stopwatch.GetTimestamp() < _retryAt)
            {
                job.Completion.SetResult(NoIsolate());
                return false;
            }

            bool replaced;
            using (job.Token.UnsafeRegister(static state => ((Job)state!).Abandon(), job))
                replaced = Replace(warm: false);
            if (!job.Resume()) return false;
            if (replaced) return true;
            job.Completion.SetResult(NoIsolate());
            return false;
        }

        private static SsrEngineResult NoIsolate() =>
            SsrEngineResult.Failed(SsrFailure.NotReady, "The V8 worker is rebuilding its isolate.");

        // Never throws: a failed rebuild leaves the worker without an isolate, and the next job retries after a backoff.
        private bool Replace(bool warm)
        {
            Release();
            try
            {
                using var timeout = new CancellationTokenSource(_engine.StartupTimeout);
                Create(timeout.Token);
                if (warm) WarmGeneration(false, timeout.Token);
                _failures = 0;
                _retryAt = 0;
                Replacements.Add(1);
                SsrWorkerMetrics.Event(_engine.Settings, _engine.Name, "replacement");
                return true;
            }
            catch (Exception error)
            {
                Release();
                if (_stopping) return false;
                var delay = TimeSpan.FromSeconds(Math.Min(MaxRetryDelay.TotalSeconds, 1 << Math.Min(++_failures - 1, 5)));
                _retryAt = Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * Stopwatch.Frequency);
                SsrWorkerMetrics.Event(_engine.Settings, _engine.Name, "replacement-failed");
                LogReplacementFailure(_engine.Logger, error, _failures, delay);
                return false;
            }
        }

        private void WarmBatch()
        {
            _batchPending = false;
            var warm = false;
            try
            {
                if (_stopping || _engine.Settings.Warmup!.Batch is not { } page) return;
                if (_native == 0 && !Replace(warm: false)) return;
                using var timeout = new CancellationTokenSource(_engine.StartupTimeout);
                WarmGeneration(true, timeout.Token, page);
                warm = Warm;
            }
            catch (Exception) when (!_stopping)
            {
                Release(); // the next job rebuilds it
            }
            finally { _engine.Settings.Warmup!.Report(warm); }
        }

        // A warmup that never reached the isolate, or a warm render that finished normally, keeps the loaded isolate.
        private void WarmGeneration(bool initial, CancellationToken token, byte[]? batch = null)
        {
            var ssr = _engine.Settings;
            if (ssr.Warmup is not { } warmup || (!initial && warmup.Deferred)) return;
            var replace = false;
            Warm = warmup.Run(_engine.Name, batch ?? _engine._warmPage, initial, (bytes, ct) =>
            {
                var result = Render(new Job(bytes, ct), out var again);
                replace |= again;
                return result;
            }, token, out _);
            if (replace)
            {
                Release();
                Create(token);
            }
            else if (Warm) KeepCode();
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
            var code = Volatile.Read(ref _engine._code);
            fixed (byte* source = _engine._source, cache = code)
            {
                var status = V8Native.Load(worker, source, _engine._source.Length, cache, code?.Length ?? 0);
                if (status != Status.Ok) throw new InvalidOperationException($"The V8 bundle load failed ({status}).");
            }
            cancellationToken.ThrowIfCancellationRequested();
        }

        // After a render, so the functions it ran are included. Taken once.
        private unsafe void KeepCode()
        {
            if (Volatile.Read(ref _engine._codeTaken) != 0 || _stopping || Interlocked.Exchange(ref _engine._codeTaken, 1) != 0) return;
            var code = V8Native.CodeCache(_native, out var length);
            if (code is not null) Volatile.Write(ref _engine._code, new ReadOnlySpan<byte>(code, length).ToArray());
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

            // The bridge keeps an interrupt or heap-limit stop until the isolate is freed, and a render whose promise is still pending
            // could resume inside another page's render. The appended wrapper turns a thrown or rejected render into an Ok error result,
            // which settles its microtasks first, so a script error keeps the isolate.
            replace = job.Token.IsCancellationRequested || status is not (Status.Ok or Status.ResponseTooLarge);
            if (job.Token.IsCancellationRequested || status == Status.Interrupted)
                return SsrEngineResult.Failed(SsrFailure.Timeout, "The V8 render was interrupted.");
            if (status == Status.HeapLimit)
                return SsrEngineResult.Failed(SsrFailure.RenderError, "The V8 isolate reached its heap limit.");
            if (status == Status.ScriptError)
                return SsrEngineResult.Failed(SsrFailure.RenderError, "The V8 render left its promise pending or failed outside the bundle.");
            if (status == Status.ResponseTooLarge || length > _engine.MaxResponseBytes)
                return SsrEngineResult.Failed(SsrFailure.ResponseTooLarge, "The V8 render exceeded Ssr.MaxResponseBytes.");
            if (status == Status.Ok && output != null && length > 0)
            {
                var bytes = new ReadOnlySpan<byte>(output, length);
                if (bytes[0] == RenderErrorMarker) return ScriptFailure(bytes[1..]);
                if (SsrGateway.ParseEmbeddedRender(bytes) is { } rendered) return SsrEngineResult.Rendered(rendered);
            }

            replace = true;
            return SsrEngineResult.Failed(SsrFailure.InvalidResponse, "renderInertiaPage did not return a valid SSR response.");
        }

        // "<error>\n<stack>" from the wrapper.
        private static SsrEngineResult ScriptFailure(ReadOnlySpan<byte> text)
        {
            var newline = text.IndexOf((byte)'\n');
            var message = Encoding.UTF8.GetString(newline < 0 ? text : text[..newline]);
            var stack = newline < 0 ? null : Encoding.UTF8.GetString(text[(newline + 1)..]);
            return SsrEngineResult.Failed(SsrFailure.RenderError, message.Length > 0 ? message : "renderInertiaPage threw.",
                string.IsNullOrEmpty(stack) ? null : stack);
        }
    }

    // Appended to the bundle. A thrown or rejected render resolves to 0x01, the error's text, a newline and its stack, so the bridge
    // reports it as Ok after its microtask checkpoint: nothing it queued is left for the next render. A render that never settles
    // still fails as a script error.
    internal const byte RenderErrorMarker = 1;

    internal static readonly byte[] RenderWrapper = """

        ;(() => {
          const render = globalThis.renderInertiaPage;
          if (typeof render !== 'function') return;
          globalThis.renderInertiaPage = async function (json) {
            try {
              return await render.call(this, json);
            } catch (error) {
              let message = 'renderInertiaPage threw.', stack = '';
              try { message = String(error); } catch {}
              try { if (error && typeof error.stack === 'string') stack = error.stack; } catch {}
              const first = stack.indexOf('\n');
              if (first >= 0 && stack.slice(0, first) === message) stack = stack.slice(first + 1);
              return '\u0001' + message.replace(/[\r\n]+/g, ' ').slice(0, 2048) + '\n' + stack.slice(0, 8192);
            }
          };
        })();

        """u8.ToArray();

    private TimeSpan StartupTimeout => options.StartupTimeout;
    private SsrOptions Settings => ssr;
    private long HeapLimitBytes => options.HeapLimitBytes;
    private int MaxResponseBytes => (int)Math.Min(ssr.MaxResponseBytes, int.MaxValue);
    private bool LogJavaScriptConsole => options.LogJavaScriptConsole;
    private ILogger Logger => logger;

    [LoggerMessage(Level = LogLevel.Error, Message = "V8 SSR startup failed. {Reason}")]
    private static partial void LogStartupFailure(ILogger logger, string reason, Exception? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A V8 SSR worker could not rebuild its isolate ({Failures} in a row). It retries with its next render after {Delay}.")]
    private static partial void LogReplacementFailure(ILogger logger, Exception error, int failures, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "A V8 SSR worker stopped unexpectedly.")]
    private static partial void LogWorkerFailure(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "A V8 SSR worker did not shut down within five seconds.")]
    private static partial void LogShutdownTimeout(ILogger logger);
}
