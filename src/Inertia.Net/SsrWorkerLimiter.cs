using System.Diagnostics;
using System.Threading.RateLimiting;

namespace Inertia.Net;

internal readonly struct SsrWorkerWork : IDisposable
{
    private static readonly AsyncLocal<string?> BackgroundWork = new();
    private readonly string? _previous;
    private readonly bool _restore;
    internal static string? Class => BackgroundWork.Value;
    private SsrWorkerWork(string? previous) => (_previous, _restore) = (previous, true);

    internal static SsrWorkerWork Background(bool warmup = false)
    {
        var previous = BackgroundWork.Value;
        BackgroundWork.Value = warmup ? "warmup" : "refresh";
        return new(previous);
    }

    public void Dispose()
    {
        if (_restore) BackgroundWork.Value = _previous;
    }
}

// One queue per endpoint, with FIFO within each class. After eight consecutive foreground grants a queued refresh gets a turn.
// Visitors are bounded by queueLimit and background work by a small bound of its own, so neither class can reject the other.
// A cancelled waiter is unlinked immediately and never reserves a permit.
internal sealed class SsrWorkerLimiter(SsrOptions ssr, int limit, int queueLimit) : IDisposable
{
    // The refresh queue's workers and the prewarm passes are the background producers; warmups add a few.
    private readonly int _backgroundLimit = BackgroundQueueLimit(ssr);

    private readonly Lock _gate = new();
    private readonly LinkedList<Waiter> _visitors = [];
    private readonly LinkedList<Waiter> _background = [];
    private int _limit = limit;
    private int _recovering;
    private int _active;
    private int _streak;
    private bool _disposed;
    private static readonly Lease Rejected = new(null);

    internal bool Queued
    {
        get { lock (_gate) return _visitors.Count + _background.Count > 0; }
    }

    internal RateLimiterStatistics GetStatistics()
    {
        lock (_gate) return new() { CurrentAvailablePermits = Math.Max(0, _limit - _recovering - _active), CurrentQueuedCount = _visitors.Count + _background.Count };
    }

    // Withdraw the slot before completing the failed render, so a new visitor waits in the bounded gateway
    // queue (where it can time out) rather than behind a worker that is still rebuilding its isolate.
    internal void Recovering(int delta)
    {
        lock (_gate)
        {
            _recovering += delta;
            Dispatch();
        }
    }

    internal void Resize(int capacity)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _limit = capacity;
            Dispatch();
        }
    }

    internal RateLimitLease AttemptAcquire()
    {
        lock (_gate) return !_disposed && _active < _limit - _recovering ? Grant() : Rejected;
    }

    internal static int BackgroundQueueLimit(SsrOptions ssr) => Math.Max(16, InertiaRefreshQueue.Workers + ssr.Cache.PrewarmConcurrency);

    private Lease Grant()
    {
        _active++;
        return new Lease(this);
    }

    internal ValueTask<RateLimitLease> AcquireAsync(int permits, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(permits, 1);
        token.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed) return new(Rejected);
            if (_active < _limit - _recovering) return new(Grant());
            var work = SsrWorkerWork.Class;
            if (work is null ? _visitors.Count >= queueLimit : _background.Count >= _backgroundLimit) return new(Rejected);
            var waiter = new Waiter(this);
            waiter.Node = (work is null ? _visitors : _background).AddLast(waiter);
            return WaitAsync(waiter, work ?? "foreground", token);
        }
    }

    private async ValueTask<RateLimitLease> WaitAsync(Waiter waiter, string work, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        using var registration = token.UnsafeRegister(static state => ((Waiter)state!).Cancel(), waiter);
        try { return await waiter.Completion.Task.ConfigureAwait(false); }
        finally
        {
            SsrWorkerMetrics.Waited(ssr, work, start);
        }
    }

    private void Release()
    {
        lock (_gate)
        {
            _active--;
            Dispatch();
        }
    }

    private void Dispatch()
    {
        while (_active < _limit - _recovering && _visitors.Count + _background.Count > 0)
        {
            var visitor = _visitors.Count > 0 && (_background.Count == 0 || _streak < 8);
            var list = visitor ? _visitors : _background;
            _streak = visitor && _background.Count > 0 ? _streak + 1 : 0;
            var waiter = list.First!.Value;
            list.RemoveFirst();
            waiter.Completion.SetResult(Grant());
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var waiter in _visitors) waiter.Completion.SetResult(Rejected);
            foreach (var waiter in _background) waiter.Completion.SetResult(Rejected);
            _visitors.Clear();
            _background.Clear();
        }
    }

    private sealed class Waiter(SsrWorkerLimiter owner)
    {
        internal LinkedListNode<Waiter> Node = null!;
        internal readonly TaskCompletionSource<RateLimitLease> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Cancel()
        {
            lock (owner._gate)
            {
                if (Node.List is not { } list) return;
                list.Remove(Node);
                Completion.SetCanceled();
            }
        }
    }

    private sealed class Lease(SsrWorkerLimiter? owner) : RateLimitLease
    {
        private SsrWorkerLimiter? _owner = owner;
        public override bool IsAcquired => _owner is not null;
        public override IEnumerable<string> MetadataNames => [];
        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }
        protected override void Dispose(bool disposing)
        {
            Interlocked.Exchange(ref _owner, null)?.Release();
            base.Dispose(disposing);
        }
    }
}
