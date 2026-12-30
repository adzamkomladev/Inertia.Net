using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

public sealed class WorkMetricsTests
{
    [Fact]
    public async Task Page_budget_reports_without_rejecting_or_recording_user_data()
    {
        var harness = new Harness(o => o.PageSizeBudgetBytes = 256);
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter == meter && instrument.Name == "inertia.page.over_budget")
                current.EnableMeasurementEvents(instrument);
        };
        var labels = new List<string>();
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            labels.Add(string.Join(",", tags.ToArray().Select(t => t.Value))));
        listener.Start();
        await harness.PageAsync(new InertiaProps());
        var value = new string('a', 1000);
        var page = await harness.PageAsync(new InertiaProps { ["secret"] = value });
        Assert.Equal(value, (string?)page["props"]!["secret"]);
        await harness.PageAsync(new InertiaProps { ["secret"] = value }, c => c.AsInertia());
        Assert.Equal(["html,False", "json,False"], labels);
    }

    [Fact]
    public async Task Queue_lag_and_active_workers_follow_the_clock_and_balance_on_failure()
    {
        var clock = new FakeTimeProvider();
        var harness = new Harness(timeProvider: clock);
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        var active = new ConcurrentQueue<long>();
        var lag = new ConcurrentQueue<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter == meter && instrument.Name is "inertia.cache.refresh.active" or "inertia.cache.refresh.lag")
                current.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, delta, _, _) => active.Enqueue(delta));
        listener.SetMeasurementEventCallback<double>((_, seconds, _, _) => lag.Enqueue(seconds));
        listener.Start();
        var queue = harness.Services.GetRequiredService<InertiaRefreshQueue>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Enqueue(new RefreshWork(_ => throw new InvalidOperationException(), () => done.TrySetResult(), "prop"));
        clock.Advance(TimeSpan.FromSeconds(3));
        var token = TestContext.Current.CancellationToken;
        await queue.StartAsync(token);
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(10), token); }
        finally { await queue.StopAsync(CancellationToken.None); }
        Assert.Equal(3d, Assert.Single(lag));
        Assert.Equal(new long[] { 1, -1 }, active);
    }

    [Fact]
    public async Task Prop_measurements_work_without_devtools_and_omit_names()
    {
        var harness = new Harness();
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        var samples = new ConcurrentQueue<(string Name, long Amount, string Labels)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter == meter && instrument.Name.StartsWith("inertia.props.", StringComparison.Ordinal))
                current.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            samples.Enqueue((instrument.Name, value, string.Join(",", tags.ToArray().Select(t => t.Value)))));
        listener.Start();
        await Harness.ExecuteAsync(harness.Context().AsPartial("privateName"), Inertia.Render("TestComponent", new InertiaProps
        {
            ["privateName"] = Inertia.Prop(() => 12345),
            ["privateIgnored"] = Inertia.Optional(() => 1),
        }));
        Assert.Single(samples, s => s.Name == "inertia.props.loaders" && s.Amount == 1);
        Assert.Contains(samples, s => s.Name == "inertia.props.size" && s.Amount == 5);
        Assert.Contains(samples, s => s.Name == "inertia.props.decisions" && s.Labels.Contains("only", StringComparison.Ordinal));
        Assert.DoesNotContain(samples, s => s.Labels.Contains("private", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Prop_measurements_are_per_top_level_prop_and_decisions_are_added_once_per_tag_set()
    {
        var harness = new Harness(o => o.Share("shared", _ => "value"));
        var samples = Listen(harness, out var listener);
        using var _ = listener;
        var body = await Harness.ExecuteAsync(harness.Context().AsInertia(), Inertia.Render("TestComponent", new InertiaProps
        {
            ["count"] = 12345,
            ["nested"] = new InertiaProps { ["a"] = 1, ["b"] = new InertiaProps { ["c"] = Inertia.Prop(() => "xy") } },
            ["rows"] = Enumerable.Range(0, 100).Select(i => new InertiaProps { ["id"] = i }).ToList(),
            ["later"] = Inertia.Defer(() => 1),
        }));
        var props = Harness.ParsePage(body)["props"]!.AsObject();
        var included = samples.Where(s => s.Name == "inertia.props.decisions" && s.Labels.Contains("included", StringComparison.Ordinal)).ToList();
        // errors, shared, count, nested, rows: one addition per tag set (eager and loader inputs).
        Assert.Equal(props.Count, included.Sum(s => s.Amount));
        Assert.Equal(2, included.Count);
        Assert.Single(samples, s => s.Name == "inertia.props.decisions" && s.Labels.Contains("deferred", StringComparison.Ordinal) && s.Amount == 1);
        // The nested loader and the shared factory are counted with their top-level props.
        Assert.Equal(2, samples.Where(s => s.Name == "inertia.props.loaders").Sum(s => s.Amount));
        var sizes = samples.Where(s => s.Name == "inertia.props.size").Select(s => s.Amount).ToList();
        Assert.Equal(props.Count, sizes.Count);
        Assert.Contains(5L, sizes);
        Assert.Contains((long)props["nested"]!.ToJsonString().Length, sizes);
        Assert.Contains((long)props["rows"]!.ToJsonString().Length, sizes);
    }

    [Fact]
    public async Task Prop_metrics_leave_the_page_unchanged()
    {
        var harness = new Harness(o => o.Share("shared", _ => "value"));
        InertiaProps Props() => new()
        {
            ["count"] = 1,
            ["text"] = "<b>&",
            ["list"] = new[] { 1, 2, 3 },
            ["nested"] = new InertiaProps { ["a"] = Inertia.Prop(() => 2), ["b"] = Inertia.Optional(() => 3) },
            ["once"] = Inertia.Once(() => 4),
        };
        var off = await Harness.ExecuteAsync(harness.Context(), Inertia.Render("TestComponent", Props()));
        var samples = Listen(harness, out var listener);
        using var _ = listener;
        var on = await Harness.ExecuteAsync(harness.Context(), Inertia.Render("TestComponent", Props()));
        Assert.Equal(off, on);
        Assert.NotEmpty(samples);
    }

    private static ConcurrentQueue<(string Name, long Amount, string Labels)> Listen(Harness harness, out MeterListener listener)
    {
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        var samples = new ConcurrentQueue<(string Name, long Amount, string Labels)>();
        listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter == meter && instrument.Name.StartsWith("inertia.props.", StringComparison.Ordinal))
                current.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            samples.Enqueue((instrument.Name, value, string.Join(",", tags.ToArray().Select(t => t.Value)))));
        listener.Start();
        return samples;
    }

    [Fact]
    public async Task Store_admission_rejection_retention_and_joins_have_only_bounded_dimensions()
    {
        var harness = new Harness(o => o.Props.CacheMaxBytes = 512);
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        var events = new ConcurrentQueue<(string Name, long Amount, string? Outcome, string Labels)>();
        var evicted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter == meter && instrument.Name.StartsWith("inertia.cache.", StringComparison.Ordinal))
                current.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var labels = tags.ToArray();
            events.Enqueue((instrument.Name, value, labels.FirstOrDefault(t => t.Key == "outcome").Value as string, string.Join(",", labels.Select(t => t.Value))));
            if (instrument.Name == "inertia.cache.evicted.unused") evicted.TrySetResult();
        });
        listener.Start();
        var store = harness.Services.GetRequiredService<IInertiaCacheStore>();
        var token = TestContext.Current.CancellationToken;
        var key = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "tenant:private");
        var options = new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["private-tag"]);
        await store.SetAsync(key, new byte[16], options, token);
        await store.SetAsync(key with { Value = "oversize" }, new byte[513], options, token);
        await store.RemoveByTagAsync("private-tag", token);
        Assert.Null(await store.GetAsync(key, token));
        var metrics = harness.Services.GetRequiredService<InertiaMetrics>();
        var pending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiter = metrics.WaitAsync(pending.Task, "prop", token);
        pending.SetResult(null);
        await waiter;
        metrics.Transfer(key.Kind, "redis", 19, 201);
        metrics.Retry("prop");
        await evicted.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.Equal(2, events.Count(e => e.Outcome == "attempt"));
        Assert.Single(events, e => e.Name == "inertia.cache.stores" && e.Outcome == "admitted");
        Assert.Single(events, e => e.Name == "inertia.cache.rejected" && e.Amount == 513);
        Assert.Contains(events, e => e.Name == "inertia.cache.retained" && e.Amount > 16);
        Assert.Equal(0, events.Where(e => e.Name == "inertia.cache.retained").Sum(e => e.Amount));
        Assert.Contains(events, e => e.Name == "inertia.cache.transferred" && e.Amount == 19);
        Assert.Contains(events, e => e.Name == "inertia.cache.decoded" && e.Amount == 201);
        Assert.Contains(events, e => e.Name == "inertia.cache.producer.retries");
        Assert.Contains(events, e => e.Name == "inertia.cache.joined");
        Assert.Equal(new long[] { 1, -1 }, events.Where(e => e.Name == "inertia.cache.waiters").Select(e => e.Amount));
        Assert.DoesNotContain(events, e => e.Labels.Contains("private", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_work_instruments_do_not_allocate()
    {
        var metrics = new Harness().Services.GetRequiredService<InertiaMetrics>();
        var completed = Task.FromResult<byte[]?>(null);
        Record();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) Record();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Record()
        {
            metrics.Store(InertiaCacheEntryKind.Prop, "local", "rejected", 10);
            metrics.Retain(InertiaCacheEntryKind.Prop, "local", -10, unused: true);
            metrics.Transfer(InertiaCacheEntryKind.Prop, "redis", 10, 20);
            _ = metrics.WaitAsync(completed, "prop", CancellationToken.None);
            metrics.Retry("prop");
            metrics.RefreshActive("ssr", 1);
            metrics.RefreshLag("ssr", TimeSpan.Zero);
        }
    }
}
