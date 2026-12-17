using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

// Lives only for one synthetic request. In particular, neither the publication closure nor its bytes are scheduler state.
internal sealed class SsrPrewarmAttempt(SsrPrewarmScheduler.Target target, long generation, ISsrPrewarmLease? lease)
{
    internal string Mount => target.Mount;
    internal bool IsCurrent => generation == Volatile.Read(ref target.Generation);
    internal ISsrPrewarmLease? Lease => lease;
    internal long PreviousDeadline => Lease is { FreshUntil: > 0 } peer ? peer.FreshUntil : target.FreshUntil;
    internal string Result { get; set; } = "non-ssr";
    internal long FreshUntil { get; set; }
    internal TimeSpan Duration { get; set; }
    internal Func<Task>? Publish { get; set; }
    internal Action? Release { get; set; }
}

internal sealed class SsrPrewarmScheduler
{
    internal sealed class Target(string mount, Uri origin, string path, SsrCacheOptions cache)
    {
        internal readonly string Mount = mount;
        internal readonly Uri Origin = origin;
        internal readonly string Path = path;
        internal readonly SsrCacheOptions Cache = cache;
        internal long Generation;
        internal long FreshUntil;
        internal int Failures;
        internal bool Confirmed;
        internal bool Running;
        internal bool Attempted;
        internal string Last = "pending";
        internal DateTimeOffset? Next;
    }

    private readonly TimeProvider _clock;
    private readonly InertiaCaching _cache;
    private readonly ISsrPrewarmCoordinator? _coordinator;
    private readonly Target[] _targets;
    private readonly int _limit;
    private readonly Func<Target, SsrPrewarmAttempt, CancellationToken, Task> _visit;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
    private readonly PriorityQueue<Target, DateTimeOffset> _due = new();
    private readonly Lock _gate = new();
    private readonly Counter<long> _events;
    private readonly Histogram<double> _lag;
    private readonly Histogram<double> _duration;
    private readonly UpDownCounter<long> _active;
    private int _running;
    private int _initial;
    internal readonly TaskCompletionSource InitialPass = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal SsrPrewarmScheduler(IServiceProvider services, Target[] targets, int limit,
        Func<Target, SsrPrewarmAttempt, CancellationToken, Task> visit)
    {
        _clock = services.GetRequiredService<TimeProvider>();
        _cache = services.GetRequiredService<InertiaCaching>();
        _coordinator = services.GetService<ISsrPrewarmCoordinator>();
        _targets = targets;
        _initial = targets.Length;
        _limit = limit;
        _visit = visit;
        var meter = services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        _events = meter.CreateCounter<long>("inertia.ssr.prewarm.events");
        _lag = meter.CreateHistogram<double>("inertia.ssr.prewarm.lag", "s");
        _duration = meter.CreateHistogram<double>("inertia.ssr.prewarm.duration", "s");
        _active = meter.CreateUpDownCounter<long>("inertia.ssr.prewarm.active");
        var now = _clock.GetUtcNow();
        foreach (var target in targets)
        {
            target.Next = now;
            _due.Enqueue(target, now);
        }
    }

    internal IReadOnlyList<SsrPrewarmStatus> GetStatus()
    {
        lock (_gate)
        {
            return _targets.Select(t => new SsrPrewarmStatus(t.Mount, t.Origin, t.Path, t.Last, t.Next, t.Confirmed)).ToArray();
        }
    }

    // Rebuild rather than accumulating abandoned heap entries on repeated clears. A running target has just one pending pass.
    private void Cleared()
    {
        lock (_gate)
        {
            _due.Clear();
            var now = _clock.GetUtcNow();
            foreach (var target in _targets)
            {
                Interlocked.Increment(ref target.Generation);
                target.Confirmed = false;
                target.FreshUntil = 0;
                if (target.Cache.RewarmAfterClear) target.Next = now;
                if (!target.Running && target.Next is { } next) _due.Enqueue(target, next);
            }
        }
        _wake.Writer.TryWrite(true);
    }

    internal async Task RunAsync(CancellationToken stopping)
    {
        _cache.SsrCleared += Cleared;
        using var timer = _clock.CreateTimer(_ => _wake.Writer.TryWrite(true), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                lock (_gate)
                {
                    while (_running < _limit && _due.TryPeek(out var target, out var due))
                    {
                        var now = _clock.GetUtcNow();
                        if (due > now)
                        {
                            var delay = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling((due - now).TotalMilliseconds), 1, int.MaxValue));
                            timer.Change(delay, Timeout.InfiniteTimeSpan);
                            // Time may have advanced between reading the clock and arming the timer.
                            if (_clock.GetUtcNow() >= due) continue;
                            break;
                        }
                        _due.Dequeue();
                        target.Next = null;
                        target.Running = true;
                        _running++;
                        var generation = target.Generation;
                        _ = Task.Run(() => ExecuteAsync(target, generation, due, stopping), CancellationToken.None);
                    }
                    if (_running == 0 && _due.Count == 0 && !_targets.Any(t => t.Cache.RewarmAfterClear)) return;
                }
                await _wake.Reader.ReadAsync(stopping);
            }
        }
        finally
        {
            _cache.SsrCleared -= Cleared;
            while (Volatile.Read(ref _running) != 0) await _wake.Reader.ReadAsync(CancellationToken.None);
        }
    }

    private async Task ExecuteAsync(Target target, long generation, DateTimeOffset due, CancellationToken stopping)
    {
        var start = _clock.GetTimestamp();
        var outcome = "failed";
        long freshUntil = 0;
        DateTimeOffset? next = null;
        try
        {
            _active.Add(1);
            _lag.Record(Math.Max(0, (_clock.GetUtcNow() - due).TotalSeconds));
            Record("attempt");
            if (target.Failures > 0) Record("retry");
            using var timeout = new CancellationTokenSource(InertiaRefreshQueue.RefreshTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stopping);
            var token = linked.Token;
            token.ThrowIfCancellationRequested();
            await using var lease = _coordinator is null ? null : await _coordinator.AcquireAsync(target.Mount, target.Origin, target.Path, token);
            if (_coordinator is not null && lease is null)
            {
                outcome = "contention";
                return;
            }
            if (lease?.NextAttempt is { } peer && peer > _clock.GetUtcNow())
            {
                outcome = "fresh";
                next = peer;
                freshUntil = lease.FreshUntil;
                return;
            }
            var attempt = new SsrPrewarmAttempt(target, generation, lease);
            try
            {
                if (!attempt.IsCurrent) return;
                // A page that ignores cancellation must not hold a PrewarmConcurrency slot (or shutdown) after the deadline.
                var visit = _visit(target, attempt, token);
                try { await visit.WaitAsync(token); }
                catch (OperationCanceledException) when (!visit.IsCompleted)
                {
                    _ = visit.ContinueWith(static abandoned => _ = abandoned.Exception, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    throw;
                }
                token.ThrowIfCancellationRequested();
                if (attempt.Result is "stored" or "fresh")
                {
                    freshUntil = attempt.FreshUntil;
                    next = Deadline(_clock.GetUtcNow(), freshUntil, attempt.Duration, target.Cache, Random.Shared);
                    if (lease is not null && attempt.IsCurrent) await lease.CompleteAsync(next.Value, token);
                }
                outcome = attempt.Result;
            }
            finally
            {
                attempt.Release?.Invoke();
            }
        }
        catch (OperationCanceledException)
        {
            outcome = stopping.IsCancellationRequested ? "cancelled" : "timeout";
        }
        catch (Exception ex)
        {
            outcome = "failed";
            _cache.LogRefreshFailure(ex, "an SSR prewarm");
        }
        finally
        {
            lock (_gate)
            {
                if (!target.Attempted && --_initial == 0) InitialPass.TrySetResult();
                target.Attempted = true;
                if (generation != target.Generation)
                {
                    outcome = "cleared";
                    if (target.Cache.AutoPrewarm) target.Next ??= _clock.GetUtcNow() + RetryDelay(1, Random.Shared);
                }
                else if (outcome is "fresh" or "stored")
                {
                    target.Failures = 0;
                    target.Confirmed = true;
                    target.FreshUntil = freshUntil;
                    if (target.Cache.AutoPrewarm) target.Next = next;
                }
                else if (outcome == "contention")
                {
                    // Another host (or a local refresh) holds the target: neither a failure nor a result. Look again after a local jitter,
                    // so the peers that lost the lease do not all ask together; by then the holder has usually published its deadline.
                    if (target.Cache.AutoPrewarm && !stopping.IsCancellationRequested) target.Next = _clock.GetUtcNow() + ContentionDelay(Random.Shared);
                }
                else if (target.Cache.AutoPrewarm && !stopping.IsCancellationRequested)
                {
                    var skipped = outcome is "redirect" or "disabled" or "skipped" or "non-ssr" or "wrong-mount";
                    target.Next = _clock.GetUtcNow() + (skipped ? TimeSpan.FromMinutes(5) : RetryDelay(++target.Failures, Random.Shared));
                }
                if (outcome != "contention") target.Last = outcome;
                target.Running = false;
                if (target.Next is { } scheduled) _due.Enqueue(target, scheduled);
                _running--;
            }
            _active.Add(-1);
            _duration.Record(_clock.GetElapsedTime(start).TotalSeconds);
            Record(outcome);
            _wake.Writer.TryWrite(true);
        }

        void Record(string result) => _events.Add(1, new KeyValuePair<string, object?>("inertia.ssr.prewarm.outcome", result));
    }

    internal static DateTimeOffset Deadline(DateTimeOffset now, long freshUntil, TimeSpan duration, SsrCacheOptions cache, Random random)
    {
        var fresh = DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(freshUntil, DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()));
        var early = cache.RefreshAhead == TimeSpan.Zero ? 0
            : Math.Min(duration.Ticks / 2d, cache.RefreshAhead.Ticks + random.NextDouble() * cache.RefreshJitter.Ticks);
        var minimum = now.AddMilliseconds(10);
        return (fresh - minimum).Ticks <= early ? minimum : fresh.AddMilliseconds(-Math.Floor(early / TimeSpan.TicksPerMillisecond));
    }

    internal static TimeSpan ContentionDelay(Random random) => TimeSpan.FromMilliseconds(random.Next(1000, 3001));

    internal static TimeSpan RetryDelay(int failures, Random random) =>
        TimeSpan.FromMilliseconds(Math.Min(60, 1 << Math.Clamp(failures - 1, 0, 6)) * random.Next(800, 1001));
}
