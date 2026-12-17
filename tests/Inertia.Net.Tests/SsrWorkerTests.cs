using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

public sealed class SsrWorkerTests
{
    [Fact]
    public async Task Cancelling_one_warmup_waiter_preserves_the_shared_capture_until_expiry()
    {
        var clock = new FakeTimeProvider();
        var token = TestContext.Current.CancellationToken;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(token);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var captures = 0;
        using var warmup = new SsrWorkerWarmup(new(), async ct =>
        {
            var number = Interlocked.Increment(ref captures);
            await release.Task.WaitAsync(ct);
            return BitConverter.GetBytes(number);
        }, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, clock);
        var abandoned = warmup.CaptureAsync(caller.Token);
        var replacement = warmup.CaptureAsync(token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        release.SetResult();
        var page = await replacement;
        Assert.NotNull(page);
        Assert.Same(page, await warmup.CaptureAsync(token));
        Assert.Equal(1, captures);
        clock.Advance(SsrWorkerWarmup.CaptureLifetime);
        Assert.Equal(BitConverter.GetBytes(2), await warmup.CaptureAsync(token));
    }

    [Fact]
    public void Sustained_pressure_grows_only_to_max_active_and_retirement_drains_before_cooldown()
    {
        var clock = new FakeTimeProvider();
        var ssr = new SsrOptions
        {
            ExperimentalAdaptivePool = new() { MinWorkers = 1, MaxWorkers = 3, IdleTimeout = TimeSpan.FromSeconds(1), Cooldown = TimeSpan.FromSeconds(2) },
        };
        ssr.Concurrency.MaxActive = 2;
        var queued = true;
        var spare = false;
        using var pool = new SsrAdaptivePool<object>(ssr, "test", TimeSpan.FromSeconds(5), _ => new object(),
            _ => Task.CompletedTask, () => queued, clock, (_, _) => spare);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Empty(pool.Snapshot());
        clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Empty(pool.Snapshot());
        spare = true;
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var extra = Assert.Single(pool.Snapshot());
        using var jobs = new BlockingCollection<int>();
        jobs.Add(1, TestContext.Current.CancellationToken);
        using var work = pool.Consume(extra, jobs).GetEnumerator();
        Assert.True(work.MoveNext());
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Same(extra, Assert.Single(pool.Snapshot()));
        queued = false;
        work.Dispose();
        var idle = clock.GetTimestamp();
        Assert.False(pool.TryRetire(extra, idle));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(pool.TryRetire(extra, idle));
        Assert.Empty(pool.Snapshot());
        queued = true;
        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Empty(pool.Snapshot());
    }

    [Fact]
    public async Task One_slot_prioritizes_visitors_but_guarantees_a_refresh_turn()
    {
        var token = TestContext.Current.CancellationToken;
        using var limiter = new SsrWorkerLimiter(new(), 1, 9);
        using var running = limiter.AttemptAcquire();
        var visitors = Enumerable.Range(0, 9).Select(_ => limiter.AcquireAsync(1, token).AsTask()).ToArray();
        Task<System.Threading.RateLimiting.RateLimitLease> refresh;
        using (SsrWorkerWork.Background()) refresh = limiter.AcquireAsync(1, token).AsTask();
        using var full = await limiter.AcquireAsync(1, token);
        Assert.False(full.IsAcquired);
        Assert.False(refresh.IsCompleted);
        running.Dispose();
        foreach (var visitor in visitors.Take(8))
        {
            using var lease = await visitor.WaitAsync(token);
            Assert.True(lease.IsAcquired);
            Assert.False(refresh.IsCompleted);
        }
        using (var lease = await refresh.WaitAsync(token))
        {
            Assert.True(lease.IsAcquired);
            Assert.False(visitors[^1].IsCompleted);
        }
        (await visitors[^1]).Dispose();
        Assert.Equal(1, limiter.GetStatistics().CurrentAvailablePermits);
    }

    [Fact]
    public async Task Rebuilding_isolate_withdraws_its_slot_before_handoff()
    {
        using var limiter = new SsrWorkerLimiter(new(), 1, 1);
        using var running = limiter.AttemptAcquire();
        var next = limiter.AcquireAsync(1, TestContext.Current.CancellationToken).AsTask();
        limiter.Recovering(1);
        running.Dispose();
        Assert.False(next.IsCompleted);
        Assert.Equal(0, limiter.GetStatistics().CurrentAvailablePermits);
        limiter.Recovering(-1);
        using var lease = await next;
        Assert.True(lease.IsAcquired);
    }

    [Fact]
    public async Task Cancelled_waiters_leave_immediately_and_shutdown_releases_the_queue()
    {
        using var limiter = new SsrWorkerLimiter(new(), 1, 1);
        using var running = limiter.AttemptAcquire();
        using var stop = new CancellationTokenSource();
        var cancelled = limiter.AcquireAsync(1, stop.Token).AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        var pending = limiter.AcquireAsync(1, TestContext.Current.CancellationToken).AsTask();
        Assert.True(limiter.Queued);
        limiter.Dispose();
        using var result = await pending;
        Assert.False(result.IsAcquired);
    }

    [Fact]
    public void Growth_requires_both_cpu_and_memory_headroom()
    {
        static bool Allowed(double cpu, int load, int rss) => SsrAdaptivePool<object>.HasHeadroom(
            TimeSpan.FromSeconds(cpu), TimeSpan.FromSeconds(1), 2, load, 100, rss, 100);
        Assert.True(Allowed(1, 50, 50));
        Assert.False(Allowed(1.9, 50, 50));
        Assert.False(Allowed(1, 95, 50));
        Assert.False(Allowed(1, 50, 85));
    }

    [Fact]
    public async Task Required_external_targeting_is_rejected_while_disabled_ssr_is_inert()
    {
        foreach (var mode in new[] { SsrMode.Required, SsrMode.Disabled })
        {
            var harness = new Harness(o =>
            {
                o.Ssr.Mode = mode;
                o.Ssr.WorkerWarmupPath = "/warm";
            });
            using var process = harness.Services.GetRequiredService<SsrNodeProcess>();
            if (mode == SsrMode.Required)
                await Assert.ThrowsAsync<InertiaSsrException>(() => process.StartAsync(TestContext.Current.CancellationToken));
            else
            {
                await process.StartAsync(TestContext.Current.CancellationToken);
                await process.StartedAsync(TestContext.Current.CancellationToken);
                Assert.Null(process.Engine);
                Assert.False(process.IsReady);
            }
        }
    }
}
