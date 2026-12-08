using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>Development-only reload of a trusted embedded bundle. In-flight renders keep their original engine.</summary>
internal sealed partial class ReloadingSsrEngine : ISsrEngine
{
    private readonly Lock _gate = new();
    private readonly string _bundlePath;
    private readonly Func<ISsrEngine> _create;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _shutdown = new();
    private Generation? _current;
    private BundleStamp? _lastAttempt;
    private Task _reload = Task.CompletedTask;
    private CancellationTokenSource? _reloadCancellation;
    private bool _initialAttempted;

    private ReloadingSsrEngine(string path, Func<ISsrEngine> create, ILogger logger)
    {
        _bundlePath = path;
        _create = create;
        _logger = logger;
        var initial = create();
        Name = initial.Name;
        _current = new Generation(initial);
    }

    public string Name { get; }
    public bool ReloadsBundle => true;

    public bool IsReady
    {
        get
        {
            lock (_gate)
            {
                if (_current?.Engine.IsReady == true) return true;
                // A Preferred mount can start without a valid bundle. The gateway checks readiness
                // before calling RenderAsync, so a later bundle creation must be noticed here too.
                if (_current is not null && _initialAttempted) ScheduleReload();
                return false;
            }
        }
    }

    internal static ISsrEngine Create(string path, string contentRoot, bool reload, Func<ISsrEngine> create, ILogger logger) =>
        reload ? new ReloadingSsrEngine(Path.GetFullPath(path, contentRoot), create, logger) : create();

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Generation? initial;
        CancellationTokenSource linked;
        lock (_gate)
        {
            initial = Borrow();
            if (initial is null) return;
            _lastAttempt = ReadStamp();
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        }
        using var lifetime = linked;
        try { await initial.Engine.StartAsync(lifetime.Token).ConfigureAwait(false); }
        finally
        {
            lock (_gate) _initialAttempted = true;
            initial.Release();
        }
    }

    public async ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
    {
        Task pending;
        CancellationTokenSource linked;
        lock (_gate)
        {
            if (_current is null) return Stopped();
            ScheduleReload();
            pending = _reload;
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        }

        // Cancelling a particular request does not cancel the shared reload.
        using var lifetime = linked;
        await pending.WaitAsync(lifetime.Token).ConfigureAwait(false);
        Generation? selected;
        lock (_gate) selected = Borrow();
        if (selected is null) return Stopped();
        try { return await selected.Engine.RenderAsync(pageJson, lifetime.Token).ConfigureAwait(false); }
        finally { selected.Release(); }
    }

    private Generation? Borrow()
    {
        _current?.Retain();
        return _current;
    }

    // Called under the gate. Waiters share the load, but do not wait for a retired pool to shut down.
    private void ScheduleReload()
    {
        if (!_reload.IsCompleted || ReadStamp() is not { } stamp || stamp == _lastAttempt) return;
        _lastAttempt = stamp;
        var stop = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _reloadCancellation = stop;
        _reload = ready.Task;
        _ = Task.Run(() => ReloadAsync(stop, ready), CancellationToken.None);
    }

    private async Task ReloadAsync(CancellationTokenSource stop, TaskCompletionSource ready)
    {
        ISsrEngine? candidate = null;
        Generation? retired = null;
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            candidate = _create();
            await candidate.StartAsync(stop.Token).ConfigureAwait(false);
            if (!candidate.IsReady)
            {
                LogRejected(_logger, Name, _bundlePath, null);
                return;
            }
            lock (_gate)
            {
                if (_current is null) return;
                retired = _current;
                _current = new Generation(candidate);
                candidate = null;
            }
            LogReloaded(_logger, Name, _bundlePath);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            LogRejected(_logger, Name, _bundlePath, error);
        }
        finally
        {
            lock (_gate)
            {
                _reloadCancellation = null;
                stop.Dispose();
                ready.SetResult();
            }
            try
            {
                retired?.Release();
                candidate?.Dispose();
            }
            catch (Exception error) { LogDisposeFailed(_logger, Name, error); }
        }
    }

    private BundleStamp? ReadStamp()
    {
        try
        {
            var bundle = new FileInfo(_bundlePath);
            return bundle.Exists ? new BundleStamp(bundle.LastWriteTimeUtc, bundle.Length) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        Generation? retired;
        lock (_gate)
        {
            retired = _current;
            if (retired is null) return;
            _current = null;
            _reloadCancellation?.Cancel();
        }
        try { _shutdown.Cancel(); }
        finally
        {
            _shutdown.Dispose();
            retired.Release();
        }
    }

    private static SsrEngineResult Stopped() =>
        SsrEngineResult.Failed(SsrFailure.NotReady, "The embedded renderer has stopped.");

    private readonly record struct BundleStamp(DateTime Modified, long Length);

    private sealed class Generation(ISsrEngine engine)
    {
        private int _references = 1; // The active engine owns one reference, and every in-flight render owns another.
        public ISsrEngine Engine { get; } = engine;
        public void Retain() => Interlocked.Increment(ref _references);
        public void Release()
        {
            if (Interlocked.Decrement(ref _references) == 0) Engine.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reloaded the {Engine} SSR bundle {Path}.")]
    private static partial void LogReloaded(ILogger logger, string engine, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The updated {Engine} SSR bundle {Path} could not be loaded. Keeping the previous bundle.")]
    private static partial void LogRejected(ILogger logger, string engine, string path, Exception? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A retired {Engine} SSR renderer could not be disposed.")]
    private static partial void LogDisposeFailed(ILogger logger, string engine, Exception error);
}
