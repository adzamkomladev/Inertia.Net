using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

public sealed class NestedCachedPropsTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Only_the_included_inner_value_is_cached()
    {
        var harness = new Harness();
        var wrappers = 0;
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["feed"] = Prop(() =>
            {
                wrappers++;
                return Defer(() => ++loads, "posts").Once("news").Cache("feed", Lifetime, tags: ["posts"]);
            }),
        };

        await harness.PageAsync(Props(), c => c.AsPartial(only: "other"));
        Assert.Equal(0, wrappers);
        var initial = await harness.PageAsync(Props());
        JsonAssert.Missing(initial["props"], "feed");
        JsonAssert.Equal("""{"posts":["feed"]}""", initial["deferredProps"]);
        JsonAssert.Equal("""{"news":{"prop":"feed","expiresAt":null}}""", initial["onceProps"]);
        Assert.Equal(0, loads);

        for (var visit = 0; visit < 3; visit++)
        {
            var page = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed").WithHeader(InertiaHeaders.ExceptOnceProps, "news"));
            Assert.Equal(1, (int?)page["props"]!["feed"]);
            JsonAssert.Equal("""{"news":{"prop":"feed","expiresAt":null}}""", page["onceProps"]);
        }

        Assert.Equal(4, wrappers);
        Assert.Equal(1, loads);
        var loaded = await harness.PageAsync(Props(), c => c.AsInertia().WithHeader(InertiaHeaders.ExceptOnceProps, "news"));
        JsonAssert.Missing(loaded["props"], "feed");
        JsonAssert.Missing(loaded, "deferredProps");

        await harness.Services.GetRequiredService<IInertiaCache>().RemoveByTagAsync("posts", TestContext.Current.CancellationToken);
        var next = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        Assert.Equal(2, (int?)next["props"]!["feed"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_inner_fill_can_be_retried(bool rescue)
    {
        var harness = new Harness();
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["feed"] = Prop(() =>
            {
                var inner = Defer(() => ++loads == 1 ? throw new InvalidOperationException("down") : loads).Cache("feed", Lifetime);
                return rescue ? inner.Rescue() : inner;
            }),
        };

        if (rescue)
        {
            var failed = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
            JsonAssert.Missing(failed["props"], "feed");
            JsonAssert.Equal("""["feed"]""", failed["rescuedProps"]);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => harness.PageAsync(Props(), c => c.AsPartial(only: "feed")));
        }

        var retry = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        var hit = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        Assert.Equal(2, (int?)retry["props"]!["feed"]);
        Assert.Equal(2, (int?)hit["props"]!["feed"]);
    }

    [Fact]
    public async Task Nested_scroll_hits_keep_paging_metadata()
    {
        var harness = new Harness();
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["feed"] = Prop(() => Scroll(() => new PagedUsers([new User("Ann")], ++loads, HasMore: true)).Defer().Cache("feed", Lifetime)),
        };

        await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        var hit = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        JsonAssert.Equal("""["feed.data"]""", hit["mergeProps"]);
        Assert.Equal(2, (int?)hit["scrollProps"]!["feed"]!["nextPage"]);
        Assert.Equal(1, loads);
    }

    [Fact]
    public async Task Concurrent_parallel_wrappers_share_the_inner_fill()
    {
        var harness = new Harness();
        var loads = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Inner() => Defer(async ct =>
        {
            var value = Interlocked.Increment(ref loads);
            await release.Task.WaitAsync(ct);
            return value;
        }).Parallel().Cache("feed", Lifetime);

        var requests = Enumerable.Range(0, 8).Select(_ => harness.PageAsync(new InertiaProps
        {
            ["feed"] = Prop(() => Task.FromResult(Inner())).Parallel(),
        }, c => c.AsPartial(only: "feed"))).ToArray();
        try
        {
            Assert.All(requests, request => Assert.False(request.IsCompleted));
        }
        finally
        {
            release.SetResult();
        }

        var pages = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.All(pages, page => Assert.Equal(1, (int?)page["props"]!["feed"]));
        Assert.Equal(1, loads);
    }

    [Fact]
    public async Task A_stale_hit_refreshes_only_the_inner_loader_after_completion()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        var wrappers = 0;
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["feed"] = Prop(() =>
            {
                wrappers++;
                return Defer(() => ++loads).Cache("feed", Lifetime, staleFor: TimeSpan.FromMinutes(5));
            }),
        };

        await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        time.Advance(TimeSpan.FromMinutes(2));
        var context = harness.Context().AsPartial(only: "feed");
        var completion = CompletingResponseFeature.On(context);
        var stale = Harness.ParsePage(await Harness.ExecuteAsync(context, Render("TestComponent", Props())));
        Assert.Equal(1, (int?)stale["props"]!["feed"]);
        Assert.Equal(1, loads);

        await harness.CompleteRefreshAsync(completion);
        Assert.Equal(2, wrappers);
        Assert.Equal(2, loads);
        var fresh = await harness.PageAsync(Props(), c => c.AsPartial(only: "feed"));
        Assert.Equal(2, (int?)fresh["props"]!["feed"]);
    }
}
