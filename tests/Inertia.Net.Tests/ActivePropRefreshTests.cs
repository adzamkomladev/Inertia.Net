using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

public sealed class ActivePropRefreshTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Lead = TimeSpan.FromSeconds(15);
    private readonly FakeTimeProvider _clock = new();
    private readonly Harness _app;
    private int _loads;

    public ActivePropRefreshTests() =>
        _app = new Harness(timeProvider: _clock, configureServices: services =>
        {
            services.AddScoped<ScopeMarker>();
            services.AddOutputCache();
            services.AddInertiaCacheDependency("catalog");
        });

    private sealed class ScopeMarker : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private async Task<(JsonNode? Value, CompletingResponseFeature Completion)> Visit(InertiaProp prop, Action<HttpContext>? arrange = null)
    {
        var context = _app.Context().AsInertia();
        arrange?.Invoke(context);
        var completion = CompletingResponseFeature.On(context);
        var page = Harness.ParsePage(await Harness.ExecuteAsync(context, Render("TestComponent", new InertiaProps { ["feed"] = prop })));
        return (page["props"]!["feed"], completion);
    }

    [Fact]
    public async Task Only_included_active_hits_claim_one_refresh_in_a_fresh_scope()
    {
        var scopes = new List<ScopeMarker>();
        InertiaProp Feed() => Prop<ScopeMarker, int>((service, _) =>
        {
            scopes.Add(service);
            return ValueTask.FromResult(++_loads);
        }).Cache("feed", Lifetime).RefreshAhead(Lead).Once();

        Assert.Equal(0, (await Visit(Feed())).Completion.Pending);
        _clock.Advance(TimeSpan.FromSeconds(40));
        Assert.Equal(0, (await Visit(Feed())).Completion.Pending);
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, (await Visit(Feed(), c => c.AsPartial(except: "feed"))).Completion.Pending);
        Assert.Equal(0, (await Visit(Feed(), c => c.WithHeader(InertiaHeaders.ExceptOnceProps, "feed"))).Completion.Pending);
        var (value, completion) = await Visit(Feed());
        Assert.Equal(1, (int?)value);
        Assert.Equal(1, completion.Pending);
        Assert.Equal(0, (await Visit(Feed())).Completion.Pending);
        Assert.Single(scopes);
        await _app.CompleteRefreshAsync(completion);
        Assert.Equal(2, scopes.Count);
        Assert.NotSame(scopes[0], scopes[1]);
        Assert.True(scopes[1].Disposed);
        _clock.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(2, (int?)(await Visit(Feed())).Value);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public void Replacing_a_recipe_cannot_bypass_existing_refresh_constraints()
    {
        var feed = Prop(() => ++_loads).Cache("original", Lifetime).RefreshAhead(Lead)
            .RefreshIfChanged("revision", (_, _) => ValueTask.FromResult<string?>("a"), ["dependent"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => feed.Cache("short", Lead));
        Assert.Throws<ArgumentException>(() => feed.Cache(new InertiaPropCache("overlap", Lifetime, tags: ["dependent"])));
        Assert.Equal("original", feed.Caching!.Key);
    }

    [Fact]
    public async Task Dynamic_refresh_checks_each_included_recipe_before_loading_and_leaves_the_factory_intact()
    {
        var calls = 0;
        var recipe = new InertiaPropCache("short", Lead);
        var feed = Prop(() => new { revision = "a", count = ++_loads })
            .Cache(() => { calls++; return recipe; })
            .RefreshAhead(Lead)
            .RefreshIfChanged("revision", (_, _) => ValueTask.FromResult<string?>("a"), ["dependent"]);

        await Visit(feed, c => c.AsPartial(except: "feed"));
        Assert.Equal(0, calls);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Visit(feed));
        recipe = new InertiaPropCache("overlap", Lifetime, tags: ["dependent"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Visit(feed));
        Assert.Equal(0, _loads);

        recipe = new InertiaPropCache("first", Lifetime);
        Assert.Equal(1, (int?)(await Visit(feed)).Value!["count"]);
        _clock.Advance(TimeSpan.FromSeconds(50));
        var (_, pending) = await Visit(feed);
        recipe = new InertiaPropCache("second", Lifetime);
        Assert.Equal(2, (int?)(await Visit(feed)).Value!["count"]);
        await _app.CompleteRefreshAsync(pending);
        _clock.Advance(TimeSpan.FromSeconds(11));
        recipe = new InertiaPropCache("first", Lifetime);
        Assert.Equal(1, (int?)(await Visit(feed)).Value!["count"]);
        Assert.Equal(6, calls);
        Assert.IsType<PropCaching.Factory>(feed.Caching);
    }

    [Fact]
    public async Task Hard_expiry_before_completion_discards_the_queued_refresh()
    {
        InertiaProp Feed() => Prop(() => ++_loads).Cache("feed", Lifetime).RefreshAhead(Lead);
        await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(51));
        var (_, pending) = await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(10));
        await _app.CompleteRefreshAsync(pending);
        Assert.Equal(1, _loads);
        Assert.Equal(2, (int?)(await Visit(Feed())).Value);
    }

    [Fact]
    public async Task Unchanged_renews_without_loading_or_serializing_and_changed_evicts_only_dependents()
    {
        var revision = "a";
        var probes = 0;
        var writes = 0;
        InertiaProp Feed() => Prop(() => new Versioned(revision, ++_loads, () => writes++))
            .Cache("feed", Lifetime).RefreshAhead(Lead)
            .RefreshIfChanged("revision", (_, _) => { probes++; return ValueTask.FromResult<string?>(revision); }, ["dependent", "catalog"]);
        var group = _app.Services.GetRequiredService<CacheDependency>();
        var generation = group.Generation;
        var cache = _app.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("other", 42, Lifetime * 10, tags: ["dependent"], cancellationToken: TestContext.Current.CancellationToken);
        InertiaProp Other() => Prop(() => 43).Cache("other", Lifetime * 10, tags: ["dependent"]);
        await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(50));
        await _app.CompleteRefreshAsync((await Visit(Feed())).Completion);
        _clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal("a", (string?)(await Visit(Feed())).Value!["revision"]);
        Assert.Equal((1, 1, 1), (probes, _loads, writes));
        Assert.Equal(generation, group.Generation);
        Assert.Equal(42, (int?)(await Visit(Other())).Value);
        revision = "b";
        _clock.Advance(TimeSpan.FromSeconds(35));
        await _app.CompleteRefreshAsync((await Visit(Feed())).Completion);
        Assert.Equal("b", (string?)(await Visit(Feed())).Value!["revision"]);
        Assert.Equal((2, 2, 2), (probes, _loads, writes));
        Assert.NotEqual(generation, group.Generation);
        Assert.Equal(43, (int?)(await Visit(Other())).Value);
    }

    private sealed class Versioned(string revision, int count, Action serialized)
    {
        public string Revision => revision;
        public int Count { get { serialized(); return count; } }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("timeout")]
    [InlineData("mismatch")]
    [InlineData("failure")]
    public async Task Failed_confirmation_backs_off_without_extending_expiration(string failure)
    {
        InertiaProp Feed() => Prop(() => new { revision = "a", count = ++_loads }).Cache("feed", Lifetime).RefreshAhead(Lead)
            .RefreshIfChanged("revision", (_, _) => failure switch
            {
                "missing" => ValueTask.FromResult<string?>(null),
                "timeout" => throw new TimeoutException(),
                "mismatch" => ValueTask.FromResult<string?>("b"),
                _ => throw new InvalidOperationException(),
            });
        await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(50));
        await _app.CompleteRefreshAsync((await Visit(Feed())).Completion);
        Assert.Equal(0, (await Visit(Feed())).Completion.Pending);
        var before = _loads;
        _clock.Advance(TimeSpan.FromSeconds(11));
        await Visit(Feed());
        Assert.Equal(before + 1, _loads);
    }

    [Fact]
    public async Task Confirmation_cannot_renew_a_concurrent_replacement()
    {
        var cache = _app.Services.GetRequiredService<IInertiaCache>();
        InertiaProp Feed() => Prop(() => new { revision = "a" }).Cache("feed", Lifetime).RefreshAhead(Lead)
            .RefreshIfChanged("revision", async (_, ct) =>
            {
                await cache.SetPropAsync("feed", new { revision = "saved" }, Lifetime, cancellationToken: ct);
                return "a";
            });
        await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(50));
        await _app.CompleteRefreshAsync((await Visit(Feed())).Completion);
        Assert.Equal("saved", (string?)(await Visit(Feed())).Value!["revision"]);
    }

    [Fact]
    public async Task Host_cancellation_during_validation_leaves_the_original_deadline()
    {
        var worker = _app.Services.GetRequiredService<InertiaRefreshQueue>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Feed() => Prop(() => new { revision = "a", count = ++_loads }).Cache("feed", Lifetime).RefreshAhead(Lead)
            .RefreshIfChanged("revision", async (_, ct) =>
            {
                started.SetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
                catch (OperationCanceledException) { cancelled.SetResult(); }
                return "a";
            });
        var token = TestContext.Current.CancellationToken;
        await worker.StartAsync(token);
        try
        {
            await Visit(Feed());
            _clock.Advance(TimeSpan.FromSeconds(50));
            await (await Visit(Feed())).Completion.CompleteAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        _clock.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(2, (int?)(await Visit(Feed())).Value!["count"]);
    }

    [Fact]
    public async Task Conditional_stale_refresh_also_works_without_a_lead_window()
    {
        InertiaProp Feed() => Prop(() => new { revision = 25, count = ++_loads }).Cache("feed", Lifetime, staleFor: Lifetime)
            .RefreshIfChanged("revision", (_, _) => ValueTask.FromResult<string?>("25"));
        await Visit(Feed());
        _clock.Advance(TimeSpan.FromSeconds(55));
        Assert.Equal(0, (await Visit(Feed())).Completion.Pending);
        _clock.Advance(TimeSpan.FromSeconds(15));
        await _app.CompleteRefreshAsync((await Visit(Feed())).Completion);
        _clock.Advance(TimeSpan.FromSeconds(51));
        Assert.Equal(1, (int?)(await Visit(Feed())).Value!["count"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task One_response_cannot_hold_unbounded_claims()
    {
        var props = new InertiaProps();
        for (var i = 0; i < InertiaRefreshQueue.Capacity + 10; i++)
        {
            var key = $"feed{i}";
            props[key] = Prop(() => ++_loads).Cache(key, Lifetime).RefreshAhead(Lead);
        }
        await _app.PageAsync(props);
        _clock.Advance(TimeSpan.FromSeconds(50));
        var context = _app.Context().AsInertia();
        var completion = CompletingResponseFeature.On(context);
        await Harness.ExecuteAsync(context, Render("TestComponent", props));
        await _app.CompleteRefreshAsync(completion);
        Assert.Equal(props.Count + InertiaRefreshQueue.Capacity, _loads);
    }

    [Theory]
    [InlineData("prop", "ssr")]
    [InlineData("ssr", "prop")]
    public async Task A_saturated_kind_shares_admission_and_workers(string flood, string other)
    {
        var worker = _app.Services.GetRequiredService<InertiaRefreshQueue>();
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = 0;
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < InertiaRefreshQueue.Capacity; i++)
            worker.Enqueue(new RefreshWork(token => Task.Delay(Timeout.InfiniteTimeSpan, token), () => Interlocked.Increment(ref released), flood));
        worker.Enqueue(new RefreshWork(_ => { ran.SetResult(); return Task.CompletedTask; }, () => Interlocked.Increment(ref released), other));
        Assert.Equal(1, released);
        Assert.Equal(InertiaRefreshQueue.Capacity, worker.PendingCount);
        await worker.StartAsync(ct);
        try
        {
            await ran.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
        Assert.Equal(1 + InertiaRefreshQueue.Capacity, released);
    }
}
