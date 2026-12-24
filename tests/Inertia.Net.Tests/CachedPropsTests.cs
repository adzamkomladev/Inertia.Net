using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Diagnostics.Metrics;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

/// <summary><see cref="InertiaProp.Cache"/>: values kept as JSON in the app's memory cache.</summary>
public sealed class CachedPropsTests
{
    private readonly Harness _harness = new();
    private int _loads;

    private InertiaProp Stats(string key = "stats") => Prop(() => new User($"load {++_loads}")).Cache(key, TimeSpan.FromMinutes(5));

    // An outage costs a timeout or two per page, not one per cached prop: after a failure the store is skipped for a short while,
    // then probed once.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_store_failure_the_render_skips_the_store_for_a_short_while(bool bulk)
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var store = new FailingStore();
        IInertiaCacheStore registered = bulk ? new FailingBulkStore(store) : store;
        var harness = new Harness(timeProvider: time, configureServices: s => s.AddSingleton(registered));
        InertiaProps Props()
        {
            var props = new InertiaProps();
            for (var i = 0; i < 8; i++)
            {
                var index = i;
                props[$"p{i}"] = Prop(() => index).Cache($"p{i}", TimeSpan.FromMinutes(1));
            }
            return props;
        }

        var page = await harness.PageAsync(Props());
        Assert.Equal(7, (int?)page["props"]!["p7"]);
        Assert.InRange(store.Calls, 1, 2);
        var first = store.Calls;
        await harness.PageAsync(Props());
        Assert.Equal(first, store.Calls);
        time.Advance(TimeSpan.FromSeconds(3));
        page = await harness.PageAsync(Props());
        Assert.Equal(3, (int?)page["props"]!["p3"]);
        Assert.Equal(first + 1, store.Calls);
    }

    private class FailingStore : IInertiaCacheStore
    {
        public int Calls;

        private ValueTask Fail()
        {
            Interlocked.Increment(ref Calls);
            return ValueTask.FromException(new IOException("down"));
        }

        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            await Fail();
            return null;
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) => Fail();

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => Fail();

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => Fail();
    }

    private sealed class FailingBulkStore(FailingStore inner) : IInertiaCacheStore, IInertiaBulkPropStore
    {
        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) => inner.GetAsync(key, cancellationToken);
        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) => inner.SetAsync(key, value, options, cancellationToken);
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => inner.RemoveAsync(key, cancellationToken);
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => inner.RemoveByTagAsync(tag, cancellationToken);

        public async ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken)
        {
            await inner.GetAsync(keys[0], cancellationToken);
            return new ReadOnlyMemory<byte>?[keys.Length];
        }
    }

    [Fact]
    public Task A_removal_of_another_prop_does_not_reject_a_fill_under_way() =>
        CacheRemovalContract.VerifyAsync(share => (ServiceProvider)new Harness(o => o.Props.ShareCacheRecovery = share).Services,
            TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cached_dot_parents_keep_the_value_and_load_only_once(bool parallel)
    {
        InertiaProps Props() => new()
        {
            ["auth"] = (parallel ? Prop(_ => ValueTask.FromResult(new InertiaProps { ["name"] = $"load {++_loads}" })).Parallel()
                : Prop(() => new InertiaProps { ["name"] = $"load {++_loads}" })).Cache("auth", TimeSpan.FromMinutes(1)),
            ["auth.role"] = "admin",
            ["other"] = 1,
        };
        await _harness.PageAsync(Props(), c => c.AsPartial(only: "other"));
        Assert.Equal(0, _loads);
        var first = await _harness.PageAsync(Props());
        var second = await _harness.PageAsync(Props());
        JsonAssert.Equal("""{"name":"load 1","role":"admin"}""", first["props"]!["auth"]);
        JsonAssert.Equal("""{"name":"load 1","role":"admin"}""", second["props"]!["auth"]);
        Assert.Equal(1, _loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cached_dot_parent_keeps_overrides_when_another_child_is_filtered(bool except)
    {
        var source = Prop(() => new InertiaProps
        {
            ["details"] = new InertiaProps { ["old"] = 1 },
            ["role"] = new InertiaProps { ["label"] = "old", ["hidden"] = "unchanged" },
        }).Cache("catalog", TimeSpan.FromMinutes(1));
        var props = new InertiaProps
        {
            ["catalog"] = source,
            ["catalog.role.label"] = "new",
            ["catalog.role.extra"] = Always(42),
        };
        var partial = await _harness.PageAsync(props, c =>
        {
            if (except) c.AsPartial(except: "catalog.details");
            else c.AsPartial(only: "catalog.role");
        });
        JsonAssert.Equal("""{"role":{"label":"new","hidden":"unchanged","extra":42}}""", partial["props"]!["catalog"]);
        var original = await _harness.PageAsync(new InertiaProps { ["catalog"] = source });
        JsonAssert.Equal("""{"details":{"old":1},"role":{"label":"old","hidden":"unchanged"}}""", original["props"]!["catalog"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cached_dot_parent_leaves_survive_an_awaited_override(bool inertia)
    {
        InertiaProp Auth() => Prop(() => new InertiaProps
        {
            ["role"] = $"original {++_loads}",
            ["values"] = new object[] { 9_007_199_254_740_992L, "</script>" },
        }).Cache("auth", TimeSpan.FromMinutes(1));

        await _harness.PageAsync(new InertiaProps { ["auth"] = Auth() });
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = _harness.Context();
        if (inertia) context.AsInertia();
        var result = Render("TestComponent", new InertiaProps
        {
            ["auth"] = Auth(),
            ["auth.role"] = Prop(() => release.Task),
        }).PreserveBigIntegers();
        var response = Harness.ExecuteAsync(context, result);
        Assert.False(response.IsCompleted);
        release.SetResult("updated");
        var body = await response;
        var auth = Harness.ParsePage(body)["props"]!["auth"];
        JsonAssert.Equal("""{"role":"updated","values":[{"$bigint":"9007199254740992"},"</script>"]}""", auth);
        if (!inertia) Assert.DoesNotContain("</script>", Harness.ExtractPageJson(body), StringComparison.Ordinal);

        var original = await _harness.PageAsync(new InertiaProps { ["auth"] = Auth() });
        Assert.Equal("original 1", (string?)original["props"]!["auth"]!["role"]);
        Assert.Equal(1, _loads);
    }

    [Theory]
    [InlineData(InertiaCacheEntryKind.Prop)]
    [InlineData(InertiaCacheEntryKind.Ssr)]
    public async Task A_rejected_replacement_does_not_break_tag_invalidation(InertiaCacheEntryKind kind)
    {
        using var memory = new MemoryCache(new MemoryCacheOptions { SizeLimit = 10 });
        var options = new InertiaOptions();
        options.Ssr.Cache.MaxBytes = 10;
        using var store = new MemoryInertiaCacheStore(memory, Options.Create(options), TimeProvider.System);
        var key = new InertiaCacheKey(kind, "replacement");
        byte[] original = [1];
        var entry = new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["tag"]);
        await store.SetAsync(key, original, entry, TestContext.Current.CancellationToken);
        await store.SetAsync(key, new byte[11], entry, TestContext.Current.CancellationToken);
        // MemoryCache implementations may remove the old entry on replacement rejection; if retained it must stay tagged.
        await store.RemoveByTagAsync("tag", TestContext.Current.CancellationToken);
        Assert.Null(await store.GetAsync(key, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(InertiaCacheEntryKind.Prop, true)]
    [InlineData(InertiaCacheEntryKind.Ssr, true)]
    [InlineData(InertiaCacheEntryKind.Prop, false)]
    [InlineData(InertiaCacheEntryKind.Ssr, false)]
    public async Task Clearing_a_kind_removes_entries_written_with_only_the_kind_tag(InertiaCacheEntryKind kind, bool listable)
    {
        using var inner = new MemoryCache(new MemoryCacheOptions());
        IMemoryCache memory = listable ? inner : new OpaqueMemoryCache(inner);
        using var store = new MemoryInertiaCacheStore(memory, Options.Create(new InertiaOptions()), TimeProvider.System);
        var ct = TestContext.Current.CancellationToken;
        var kindTag = kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        var other = kind == InertiaCacheEntryKind.Ssr ? InertiaCacheEntryKind.Prop : InertiaCacheEntryKind.Ssr;
        var untagged = new InertiaCacheKey(kind, "untagged");
        var tagged = new InertiaCacheKey(kind, "tagged");
        var otherKind = new InertiaCacheKey(other, "other");
        inner.Set("app-entry", "kept");
        await store.SetAsync(untagged, [1], new(TimeSpan.FromMinutes(1), [kindTag]), ct);
        await store.SetAsync(tagged, [2], new(TimeSpan.FromMinutes(1), [kindTag, "user:1"]), ct);
        await store.SetAsync(otherKind, [3], new(TimeSpan.FromMinutes(1), [other == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props]), ct);

        await store.RemoveByTagAsync(kindTag, ct);

        Assert.Null(await store.GetAsync(untagged, ct));
        Assert.Null(await store.GetAsync(tagged, ct));
        Assert.NotNull(await store.GetAsync(otherKind, ct));
        Assert.Equal("kept", inner.Get<string>("app-entry"));
    }

    // An IMemoryCache whose keys cannot be listed: the store must keep indexing the kind tag.
    private sealed class OpaqueMemoryCache(IMemoryCache inner) : IMemoryCache
    {
        public ICacheEntry CreateEntry(object key) => inner.CreateEntry(key);
        public void Remove(object key) => inner.Remove(key);
        public bool TryGetValue(object key, out object? value) => inner.TryGetValue(key, out value);
        public void Dispose() { }
    }

    [Fact]
    public async Task A_byte_cap_keeps_props_in_a_bounded_cache_of_their_own_and_evicts_past_it()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var options = new InertiaOptions();
        options.Props.CacheMaxBytes = 10;
        using var store = new MemoryInertiaCacheStore(memory, Options.Create(options), TimeProvider.System);
        var entry = new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["tag"]);
        var kept = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "kept");
        var refused = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "refused");
        await store.SetAsync(kept, new byte[6], entry, TestContext.Current.CancellationToken);
        await store.SetAsync(refused, new byte[6], entry, TestContext.Current.CancellationToken);

        Assert.Equal(0, memory.Count); // not in the app's cache
        Assert.NotNull(await store.GetAsync(kept, TestContext.Current.CancellationToken));
        Assert.Null(await store.GetAsync(refused, TestContext.Current.CancellationToken)); // past the cap
        await store.RemoveByTagAsync("tag", TestContext.Current.CancellationToken);
        Assert.Null(await store.GetAsync(kept, TestContext.Current.CancellationToken));

        options.Props.CacheMaxBytes = 0;
        Assert.Contains("Props.CacheMaxBytes must be positive.", new InertiaOptionsValidator().Validate(null, options).Failures!);
    }

    [Fact]
    public async Task The_loader_runs_once_and_the_json_is_reused()
    {
        var first = await _harness.PageAsync(new InertiaProps { ["stats"] = Stats() });
        var second = await _harness.PageAsync(new InertiaProps { ["stats"] = Stats() });

        JsonAssert.Equal("""{"name":"load 1","email":null}""", first["props"]!["stats"]);
        JsonAssert.Equal("""{"name":"load 1","email":null}""", second["props"]!["stats"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Large_cached_values_own_their_bytes_after_the_serialization_buffer_is_reused()
    {
        var first = new string('a', 1024 * 1024) + "</script>\u2028";
        var second = new string('b', first.Length);
        InertiaProp Value(string key, string value) => Prop(() => value).Cache(key, TimeSpan.FromMinutes(1));

        await _harness.PageAsync(new InertiaProps { ["value"] = Value("first", first) });
        await _harness.PageAsync(new InertiaProps { ["value"] = Value("second", second) });
        var page = await _harness.PageAsync(new InertiaProps { ["value"] = Value("first", "must not load") });

        Assert.Equal(first, (string?)page["props"]!["value"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concurrent_misses_share_one_fill_including_after_expiration(bool parallel)
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        for (var round = 1; round <= 2; round++)
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            InertiaProp Value() => Prop(async ct =>
            {
                Interlocked.Increment(ref _loads);
                await release.Task.WaitAsync(ct);
                return round;
            }).Cache("shared", TimeSpan.FromMinutes(1));
            var requests = Enumerable.Range(0, 32).Select(_ =>
            {
                var prop = Value();
                return harness.PageAsync(new InertiaProps { ["value"] = parallel ? prop.Parallel() : prop });
            }).ToArray();
            try
            {
                Assert.Equal(round, _loads);
                Assert.All(requests, request => Assert.False(request.IsCompleted));
            }
            finally
            {
                release.TrySetResult();
            }

            var pages = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.All(pages, page => Assert.Equal(round, (int?)page["props"]!["value"]));
            Assert.Equal(round, _loads);
            time.Advance(TimeSpan.FromMinutes(2));
        }
    }

    [Fact]
    public async Task Cancelling_a_waiter_does_not_cancel_the_fill()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelled = new CancellationTokenSource();
        InertiaProps Props() => new()
        {
            ["value"] = Prop(async ct =>
            {
                Interlocked.Increment(ref _loads);
                await release.Task.WaitAsync(ct);
                return 42;
            }).Cache("shared", TimeSpan.FromMinutes(1)),
        };
        var first = _harness.PageAsync(Props());
        var waiter = _harness.PageAsync(Props(), c => c.RequestAborted = cancelled.Token);
        try
        {
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
            Assert.False(first.IsCompleted);
            Assert.Equal(1, _loads);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(42, (int?)(await first)["props"]!["value"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Concurrent_misses_share_success_even_when_the_store_cannot_keep_it(bool reject, bool parallel)
    {
        var harness = new Harness(configureServices: s =>
        {
            if (reject) s.AddMemoryCache(o => o.SizeLimit = 1);
            else s.AddSingleton<IInertiaCacheStore>(new RecordingStore { FailWrites = true });
        });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Value() => Prop(async ct =>
        {
            Interlocked.Increment(ref _loads);
            await release.Task.WaitAsync(ct);
            return 42;
        }).Cache("shared", TimeSpan.FromMinutes(1));
        var requests = Enumerable.Range(0, 16).Select(_ =>
        {
            var prop = Value();
            return harness.PageAsync(new InertiaProps { ["value"] = parallel ? prop.Parallel() : prop });
        }).ToArray();
        release.SetResult();

        var pages = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.All(pages, page => Assert.Equal(42, (int?)page["props"]!["value"]));
        Assert.Equal(1, _loads);
        await harness.PageAsync(new InertiaProps { ["value"] = Value() });
        Assert.Equal(2, _loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_fill_is_retried_with_the_waiters_own_loader(bool parallel)
    {
        using var cancelled = new CancellationTokenSource();
        var leader = Prop(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return "cancelled";
        }).Rescue().Cache("shared", TimeSpan.FromMinutes(1));
        if (parallel) leader.Parallel();
        var first = _harness.PageAsync(new InertiaProps { ["value"] = leader }, c => c.RequestAborted = cancelled.Token);
        var second = _harness.PageAsync(new InertiaProps { ["value"] = Prop(() => "retry").Cache("shared", TimeSpan.FromMinutes(1)) });

        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal("retry", (string?)(await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_failed_fill_releases_its_claim_for_the_next_loader(bool parallel, bool rescue)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = Prop<int>(async ct =>
        {
            await release.Task.WaitAsync(ct);
            throw new InvalidOperationException("failed fill");
        }).Cache("shared", TimeSpan.FromMinutes(1));
        if (rescue) failed.Rescue();
        if (parallel) failed.Parallel();
        var first = _harness.PageAsync(new InertiaProps { ["value"] = failed });
        var second = _harness.PageAsync(new InertiaProps { ["value"] = Prop(() => 42).Cache("shared", TimeSpan.FromMinutes(1)) });

        release.SetResult();
        if (rescue)
        {
            var rescued = await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            JsonAssert.Missing(rescued["props"], "value");
            JsonAssert.Equal("""["value"]""", rescued["rescuedProps"]);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            Assert.Equal("failed fill", error.Message);
        }
        Assert.Equal(42, (int?)(await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Waiters_of_a_failed_fill_load_at_the_same_time(bool rescue)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = Prop<int>(async ct =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
            throw new InvalidOperationException("failed fill");
        }).Cache("shared", TimeSpan.FromMinutes(1));
        if (rescue) failed.Rescue();
        var first = _harness.PageAsync(new InertiaProps { ["value"] = failed });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Each waiter's loader finishes only once both run: waiters that took the claim one after another would time out here.
        var running = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Waiter() => Prop(async ct =>
        {
            if (Interlocked.Increment(ref running) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return 42;
        }).Cache("shared", TimeSpan.FromMinutes(1));
        var second = _harness.PageAsync(new InertiaProps { ["value"] = Waiter() });
        var third = _harness.PageAsync(new InertiaProps { ["value"] = Waiter() });
        await Task.Delay(100, TestContext.Current.CancellationToken); // both wait on the failing fill

        release.SetResult();
        if (rescue) await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(42, (int?)(await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(42, (int?)(await third.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("key")]
    [InlineData("clear")]
    public async Task A_value_loaded_before_an_invalidation_is_not_stored_after_it(string invalidation)
    {
        var cache = _harness.Services.GetRequiredService<IInertiaCache>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Orders(bool slow) => Prop(async ct =>
        {
            var load = ++_loads;
            if (slow)
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
            }

            return $"orders {load}";
        }).Cache("orders", TimeSpan.FromMinutes(5), tags: ["user:ann"]);

        var loading = _harness.PageAsync(new InertiaProps { ["orders"] = Orders(slow: true) });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await (invalidation switch
        {
            "tag" => cache.RemoveByTagAsync("user:ann", TestContext.Current.CancellationToken),
            "key" => cache.RemovePropAsync("orders", TestContext.Current.CancellationToken),
            _ => cache.ClearPropsAsync(TestContext.Current.CancellationToken),
        });
        release.SetResult();
        Assert.Equal("orders 1", (string?)(await loading)["props"]!["orders"]); // the request still gets its value

        var next = await _harness.PageAsync(new InertiaProps { ["orders"] = Orders(slow: false) });
        Assert.Equal("orders 2", (string?)next["props"]!["orders"]);
    }

    [Fact]
    public async Task Parallel_cached_props_publish_before_releasing_the_loader_slot()
    {
        var harness = new Harness(o => o.Props.MaxConcurrency = 1);
        InertiaProp Value() => Prop(_ => ValueTask.FromResult(++_loads)).Parallel().Cache("shared", TimeSpan.FromMinutes(1));
        var page = await harness.PageAsync(new InertiaProps { ["a"] = Value(), ["b"] = Value() }).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, _loads);
        Assert.Equal(1, (int?)page["props"]!["a"]);
        Assert.Equal(1, (int?)page["props"]!["b"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pages_missing_props_are_stored_together(bool parallel)
    {
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page()
        {
            var props = new InertiaProps();
            for (var i = 0; i < 4; i++)
            {
                var index = i;
                var prop = Prop(_ => { Interlocked.Increment(ref _loads); return ValueTask.FromResult(index); }).Cache($"w{i}", TimeSpan.FromMinutes(1));
                props[$"w{i}"] = parallel ? prop.Parallel() : prop;
            }

            return props;
        }

        // The page does not wait for its stores.
        var rendered = await harness.PageAsync(Page()).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        for (var i = 0; i < 4; i++) Assert.Equal(i, (int?)rendered["props"]![$"w{i}"]);
        await store.WaitForWritesAsync(4);
        Assert.Equal(4, store.MaxWritesInFlight);

        var next = harness.PageAsync(Page()); // reads the values once they are stored
        Assert.False(next.IsCompleted);
        store.Release();
        await next.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(4, _loads);
    }

    [Fact]
    public async Task A_store_that_outlives_its_page_survives_the_request_and_holds_back_removals_and_shutdown()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        using var request = new CancellationTokenSource();
        InertiaProps Page(string key, string tag) => new() { ["value"] = Prop(() => 1).Cache(key, TimeSpan.FromMinutes(1), tags: [tag]) };
        await harness.PageAsync(Page("kept", "dash"), c => c.RequestAborted = request.Token).WaitAsync(TimeSpan.FromSeconds(10), ct);
        await store.WaitForWritesAsync(1);
        await request.CancelAsync(); // the visitor is gone: the value is stored all the same

        var removal = harness.Services.GetRequiredService<IInertiaCache>().RemoveByTagAsync("dash", ct).AsTask();
        var stopping = harness.Services.GetRequiredService<DeferredStores>().StopAsync(ct);
        await Task.Delay(50, ct);
        Assert.False(removal.IsCompleted); // or the write would land after it
        Assert.False(stopping.IsCompleted);

        // Shutting down: a page waits for its stores again.
        var late = harness.PageAsync(Page("late", "other"));
        await store.WaitForWritesAsync(2);
        Assert.False(late.IsCompleted);
        store.Release();
        await Task.WhenAll(removal, stopping, late).WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Prop, "kept"), ct));
    }

    [Fact]
    public async Task Pages_wait_for_their_stores_when_too_many_are_under_way()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page(string name, int count)
        {
            var props = new InertiaProps();
            for (var i = 0; i < count; i++) props[$"w{i}"] = Prop(() => 1).Cache($"{name}-{i}", TimeSpan.FromMinutes(1));
            return props;
        }

        var large = harness.PageAsync(Page("large", DeferredStores.MaxPerPage + 1)); // by itself
        await store.WaitForWritesAsync(DeferredStores.MaxPerPage + 1);
        Assert.False(large.IsCompleted);

        const int pages = DeferredStores.MaxStores / DeferredStores.MaxPerPage;
        for (var i = 0; i < pages; i++) await harness.PageAsync(Page($"p{i}", DeferredStores.MaxPerPage)).WaitAsync(TimeSpan.FromSeconds(10), ct);
        using var request = new CancellationTokenSource();
        var full = harness.PageAsync(Page("full", 1), c => c.RequestAborted = request.Token);
        await store.WaitForWritesAsync(DeferredStores.MaxStores + DeferredStores.MaxPerPage + 2);
        Assert.False(full.IsCompleted);
        await request.CancelAsync(); // and is cancelled with its request, as before
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => full);

        store.Release();
        await large.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await harness.Services.GetRequiredService<DeferredStores>().StopAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.NotNull(await store.GetAsync(new(InertiaCacheEntryKind.Prop, "p0-0"), ct));
        Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Prop, "full-0"), ct));
    }

    [Fact]
    public async Task A_request_that_joins_a_fill_gets_its_value_once_the_store_finishes()
    {
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page() => new() { ["value"] = Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1)) };
        var first = harness.PageAsync(Page());
        await store.WaitForWritesAsync(1);
        var second = harness.PageAsync(Page());
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);
        store.Release();

        Assert.Equal(1, (int?)(await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(1, (int?)(await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_miss_looked_up_before_another_fill_ended_reads_again_instead_of_loading()
    {
        var store = new HeldMissStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page() => new() { ["value"] = Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1)) };

        var late = harness.PageAsync(Page()); // its lookup misses and is held there
        await store.Held.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, (int?)(await harness.PageAsync(Page()))["props"]!["value"]); // fills and ends meanwhile
        store.Release.SetResult();

        Assert.Equal(1, (int?)(await late.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_miss_looked_up_before_a_set_value_was_written_reads_it_instead_of_loading()
    {
        var store = new HeldMissStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var late = harness.PageAsync(new InertiaProps { ["value"] = Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1)) });
        await store.Held.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await harness.Services.GetRequiredService<IInertiaCache>().SetPropAsync("shared", 7, TimeSpan.FromMinutes(1), cancellationToken: TestContext.Current.CancellationToken);
        store.Release.SetResult();

        Assert.Equal(7, (int?)(await late.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(0, _loads);
    }

    [Fact]
    public async Task A_value_another_app_instance_wrote_after_a_miss_is_not_overwritten()
    {
        var store = new HeldMissStore();
        var first = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var second = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page() => new() { ["value"] = Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1)) };
        var late = first.PageAsync(Page());
        await store.Held.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await second.Services.GetRequiredService<IInertiaCache>().SetPropAsync("shared", 7, TimeSpan.FromMinutes(1), cancellationToken: TestContext.Current.CancellationToken);
        store.Release.SetResult();

        // This instance cannot know of the other's write: it loads, but its store finds the value and keeps it.
        Assert.Equal(1, (int?)(await late.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
        Assert.Equal(7, (int?)(await first.PageAsync(Page()))["props"]!["value"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Props_with_one_key_show_one_value_when_another_app_instance_wrote_it_after_a_miss()
    {
        var store = new HeldMissStore();
        var first = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var second = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProp Value() => Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1));
        var late = first.PageAsync(new InertiaProps { ["a"] = Value(), ["b"] = Value() });
        await store.Held.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await second.Services.GetRequiredService<IInertiaCache>().SetPropAsync("shared", 7, TimeSpan.FromMinutes(1), cancellationToken: TestContext.Current.CancellationToken);
        store.Release.SetResult();

        var page = await late.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal((int?)page["props"]!["a"], (int?)page["props"]!["b"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_retry_after_a_failed_fill_stores_before_the_next_prop_with_its_key()
    {
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failing = harness.PageAsync(new InertiaProps
        {
            ["value"] = Prop<int>(async ct =>
            {
                started.TrySetResult();
                await fail.Task.WaitAsync(ct);
                throw new InvalidOperationException("failed fill");
            }).Rescue().Cache("shared", TimeSpan.FromMinutes(1)),
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        InertiaProp Value() => Prop(() => Interlocked.Increment(ref _loads)).Cache("shared", TimeSpan.FromMinutes(1));
        var page = harness.PageAsync(new InertiaProps { ["a"] = Value(), ["b"] = Value() });
        await Task.Delay(50, TestContext.Current.CancellationToken); // "a" waits on the failing fill
        fail.SetResult();
        await failing.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await store.WaitForWritesAsync(1); // the retry's store, without a claim
        store.Release();

        var rendered = await page.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(1, (int?)rendered["props"]!["a"]);
        Assert.Equal(1, (int?)rendered["props"]!["b"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Missing_props_load_without_waiting_for_the_read_before_their_store()
    {
        var loaded = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        var heldReads = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var counting = new CountingStore(new RecordingStore(), async key =>
        {
            // Lookups answer; a read after the key's load (the one before its store) waits.
            if (loaded.ContainsKey(key.Value))
            {
                Interlocked.Increment(ref heldReads);
                await release.Task;
            }
        });
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(counting));
        InertiaProp Value(string key) => Prop(() => { loaded[key] = true; return Interlocked.Increment(ref _loads); }).Cache(key, TimeSpan.FromMinutes(1));
        var page = harness.PageAsync(new InertiaProps { ["a"] = Value("a"), ["b"] = Value("b") });
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref _loads) < 2 && DateTime.UtcNow < deadline) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Equal(2, _loads); // "b" loaded while the read before "a"'s store was still waiting
        await page.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        release.SetResult();
        await harness.Services.GetRequiredService<DeferredStores>().WhenIdleAsync();
        Assert.Equal(2, heldReads);
        await harness.PageAsync(new InertiaProps { ["a"] = Value("a"), ["b"] = Value("b") });
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task A_store_that_adds_in_one_call_is_not_read_before_a_fill_and_keeps_an_entry_stored_meanwhile()
    {
        var store = new AddingStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page() => new() { ["value"] = Prop(() => { Volatile.Write(ref store.Loaded, true); return Interlocked.Increment(ref _loads); }).Cache("stats", TimeSpan.FromMinutes(1)) };
        Assert.Equal(1, (int?)(await harness.PageAsync(Page()))["props"]!["value"]);
        Assert.Equal((0, 1), (store.ReadsAfterLoad, store.Adds)); // no read between the load and the fill's add

        // Another instance stores the key between this instance's lookup and its fill's store: the page shows what it loaded, and the
        // stored entry wins.
        byte[] other;
        lock (store.Inner.Values) { other = store.Inner.Values[PropKey("stats")]; store.Inner.Values.Clear(); }
        store.Meanwhile = other;
        Assert.Equal(2, (int?)(await harness.PageAsync(Page()))["props"]!["value"]);
        Assert.Equal(1, (int?)(await harness.PageAsync(Page()))["props"]!["value"]);
        Assert.Equal(2, _loads);
    }

    private sealed class AddingStore : IInertiaCacheStore, IInertiaAddStore
    {
        public RecordingStore Inner { get; } = new();
        public int ReadsAfterLoad, Adds;
        public byte[]? Meanwhile;
        public bool Loaded;

        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref Loaded)) Interlocked.Increment(ref ReadsAfterLoad);
            return Inner.GetAsync(key, cancellationToken);
        }

        public ValueTask<bool> AddAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Adds);
            lock (Inner.Values)
            {
                if (Interlocked.Exchange(ref Meanwhile, null) is { } other) Inner.Values[key] = other;
                if (!Inner.Values.TryAdd(key, value)) return new(false);
                Inner.Sets.Add((key, options));
            }

            return new(true);
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) => Inner.SetAsync(key, value, options, cancellationToken);
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => Inner.RemoveAsync(key, cancellationToken);
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => Inner.RemoveByTagAsync(tag, cancellationToken);
    }

    [Fact]
    public async Task A_tag_removal_waits_for_a_store_still_under_way()
    {
        var store = new GatedStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProps Page() => new() { ["value"] = Prop(() => Interlocked.Increment(ref _loads)).Cache("orders", TimeSpan.FromMinutes(1), tags: ["user:ann"]) };
        var page = harness.PageAsync(Page());
        await store.WaitForWritesAsync(1);
        var removal = harness.Services.GetRequiredService<IInertiaCache>().RemoveByTagAsync("user:ann", TestContext.Current.CancellationToken).AsTask();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(removal.IsCompleted);
        store.Release();
        await removal.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await page;

        Assert.Equal(2, (int?)(await harness.PageAsync(Page()))["props"]!["value"]);
    }

    [Fact]
    public async Task A_store_that_fails_later_is_logged_and_the_next_request_loads_again()
    {
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(new RecordingStore { FailWrites = true, Yield = true }));
        InertiaProps Page() => new() { ["a"] = Stats("a"), ["b"] = Stats("b") };
        var page = await harness.PageAsync(Page());
        Assert.Equal("load 1", (string?)page["props"]!["a"]!["name"]);
        await harness.Services.GetRequiredService<DeferredStores>().WhenIdleAsync();
        await harness.PageAsync(Page());
        Assert.Equal(4, _loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_aborted_request_fails_and_releases_its_claims_without_unobserved_failures(bool parallel)
    {
        var unobserved = 0;
        void Count(object? sender, UnobservedTaskExceptionEventArgs e) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            var store = new GatedStore();
            var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
            InertiaProps Page()
            {
                var prop = Prop(_ => ValueTask.FromResult(Interlocked.Increment(ref _loads))).Cache("shared", TimeSpan.FromMinutes(1));
                return new() { ["value"] = parallel ? prop.Parallel() : prop };
            }

            using var aborted = new CancellationTokenSource();
            // Broadcast props write no response, so only the store's cancellation can fail them.
            var context = harness.Context();
            context.RequestAborted = aborted.Token;
            var first = Inertia.BroadcastPropsAsync(context, Page()).AsTask();
            await store.WaitForWritesAsync(1);
            await aborted.CancelAsync();
            // As before stores ran together: a request gone while its store was under way fails rather than ending as a success.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            store.Release();
            Assert.Equal(2, (int?)(await harness.PageAsync(Page()).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))["props"]!["value"]);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Count;
        }
    }

    [Fact]
    public async Task Keys_are_separate_and_a_removed_key_reloads()
    {
        await _harness.PageAsync(new InertiaProps { ["a"] = Stats("a"), ["b"] = Stats("b") });
        Assert.Equal(2, _loads);

        await _harness.Services.GetRequiredService<IInertiaCache>().RemovePropAsync("a", TestContext.Current.CancellationToken);
        var page = await _harness.PageAsync(new InertiaProps { ["a"] = Stats("a"), ["b"] = Stats("b") });
        Assert.Equal("load 3", (string?)page["props"]!["a"]!["name"]);
        Assert.Equal("load 2", (string?)page["props"]!["b"]!["name"]);
    }

    [Fact]
    public async Task Cached_json_is_html_safe_in_both_responses()
    {
        InertiaProp Script() => Prop(() => "</script><b>&").Cache("script", TimeSpan.FromMinutes(1));
        var json = await Harness.ExecuteAsync(_harness.Context().AsInertia(), Render("TestComponent", new InertiaProps { ["s"] = Script() }));
        var html = await Harness.ExecuteAsync(_harness.Context(), Render("TestComponent", new InertiaProps { ["s"] = Script() }));

        Assert.Equal("</script><b>&", (string?)Harness.ParsePage(json)["props"]!["s"]);
        Assert.DoesNotContain("</script><b>", Harness.ExtractPageJson(html), StringComparison.Ordinal);
        Assert.Equal("</script><b>&", (string?)Harness.ParsePage(html)["props"]!["s"]);
    }

    [Fact]
    public async Task Deferred_cached_props_stay_deferred_and_are_cached_when_loaded()
    {
        InertiaProp Feed() => Defer(() => new List<string> { $"post {++_loads}" }).Cache("feed", TimeSpan.FromMinutes(1));

        var initial = await _harness.PageAsync(new InertiaProps { ["feed"] = Feed() });
        JsonAssert.Missing(initial["props"], "feed");
        JsonAssert.Equal("""{"default":["feed"]}""", initial["deferredProps"]);
        Assert.Equal(0, _loads);

        var loaded = await _harness.PageAsync(new InertiaProps { ["feed"] = Feed() }, c => c.AsPartial(only: "feed"));
        var again = await _harness.PageAsync(new InertiaProps { ["feed"] = Feed() }, c => c.AsPartial(only: "feed"));
        JsonAssert.Equal("""["post 1"]""", loaded["props"]!["feed"]);
        JsonAssert.Equal("""["post 1"]""", again["props"]!["feed"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Merge_and_scroll_metadata_survive_a_cache_hit()
    {
        InertiaProp Posts() => Scroll(() => new PagedUsers([new User($"u{++_loads}")], 1, HasMore: true)).Cache("posts", TimeSpan.FromMinutes(1));

        await _harness.PageAsync(new InertiaProps { ["posts"] = Posts() });
        var hit = await _harness.PageAsync(new InertiaProps { ["posts"] = Posts() });

        Assert.Equal(1, _loads);
        JsonAssert.Equal("""["posts.data"]""", hit["mergeProps"]);
        Assert.Equal(2, (int?)hit["scrollProps"]!["posts"]!["nextPage"]);
    }

    [Fact]
    public async Task A_rescued_failure_is_not_cached()
    {
        var calls = 0;
        InertiaProp Flaky() => Prop<int>(() => ++calls == 1 ? throw new InvalidOperationException("down") : 42).Rescue().Cache("flaky", TimeSpan.FromMinutes(1));

        var failed = await _harness.PageAsync(new InertiaProps { ["n"] = Flaky() });
        JsonAssert.Equal("""["n"]""", failed["rescuedProps"]);
        var recovered = await _harness.PageAsync(new InertiaProps { ["n"] = Flaky() });
        Assert.Equal(42, (int?)recovered["props"]!["n"]);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Parallel_cached_props_do_not_start_their_loader_on_a_hit()
    {
        InertiaProp Slow() => Prop(async ct =>
        {
            await Task.Yield();
            return ++_loads;
        }).Parallel().Cache("slow", TimeSpan.FromMinutes(1));

        await _harness.PageAsync(new InertiaProps { ["slow"] = Slow() });
        var hit = await _harness.PageAsync(new InertiaProps { ["slow"] = Slow() });
        Assert.Equal(1, (int?)hit["props"]!["slow"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_loader_that_returns_a_prop_cannot_be_cached()
    {
        var page = new InertiaProps { ["p"] = Prop(() => (object)Prop(() => 1)).Cache("nested", TimeSpan.FromMinutes(1)) };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _harness.PageAsync(page));
        Assert.Contains("Cache() needs a plain value", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_uncached_loader_can_still_return_a_cached_wrapper()
    {
        var page = await _harness.PageAsync(new InertiaProps
        {
            ["value"] = Prop(() => Prop(() => 42).Cache("inner", TimeSpan.FromMinutes(1)).Append()),
        });
        Assert.Equal(42, (int?)page["props"]!["value"]);
        JsonAssert.Equal("""["value"]""", page["mergeProps"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cache_serialization_errors_are_not_rescued_and_release_the_claim(bool parallel)
    {
        var invalid = Prop(() => Task.FromResult<object>(Prop(() => 1))).Rescue().Cache("invalid", TimeSpan.FromMinutes(1));
        if (parallel) invalid.Parallel();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _harness.PageAsync(new InertiaProps { ["value"] = invalid }));
        var retry = await _harness.PageAsync(new InertiaProps { ["value"] = Prop(() => 42).Cache("invalid", TimeSpan.FromMinutes(1)) });
        Assert.Equal(42, (int?)retry["props"]!["value"]);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        Assert.Throws<ArgumentException>(() => Prop(() => 1).Cache("", TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Prop(() => 1).Cache("k", TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => Prop(() => 1).Cache("k", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentException>(() => Prop(() => 1).Cache("k", TimeSpan.FromMinutes(1), tags: [""]));
    }

    [Fact]
    public async Task Entries_have_a_size_so_a_size_limited_app_cache_accepts_them()
    {
        var harness = new Harness(configureServices: s => s.AddMemoryCache(o => o.SizeLimit = 1024));
        var page = await harness.PageAsync(new InertiaProps { ["n"] = Prop(() => 7).Cache("sized", TimeSpan.FromMinutes(1)) });
        Assert.Equal(7, (int?)page["props"]!["n"]);
        Assert.NotNull(await harness.Services.GetRequiredService<IInertiaCacheStore>().GetAsync(PropKey("sized"), TestContext.Current.CancellationToken));
        Assert.Equal(1024, harness.Services.GetRequiredService<IOptions<MemoryCacheOptions>>().Value.SizeLimit);
    }

    [Fact]
    public async Task Tags_remove_only_the_props_that_carry_them()
    {
        InertiaProp Orders(string user) => Prop(() => $"{user} {++_loads}").Cache($"orders:{user}", TimeSpan.FromMinutes(5), tags: [$"user:{user}", "orders"]);
        InertiaProps Page() => new() { ["ann"] = Orders("ann"), ["bob"] = Orders("bob"), ["stats"] = Stats() };
        var cache = _harness.Services.GetRequiredService<IInertiaCache>();

        await _harness.PageAsync(Page());
        await cache.RemoveByTagAsync("user:ann", TestContext.Current.CancellationToken);
        var page = await _harness.PageAsync(Page());
        Assert.Equal("ann 4", (string?)page["props"]!["ann"]);
        Assert.Equal("bob 2", (string?)page["props"]!["bob"]);

        await cache.RemoveByTagAsync("orders", TestContext.Current.CancellationToken);
        page = await _harness.PageAsync(Page());
        Assert.Equal("ann 5", (string?)page["props"]!["ann"]);
        Assert.Equal("bob 6", (string?)page["props"]!["bob"]);
        Assert.Equal("load 3", (string?)page["props"]!["stats"]!["name"]);
    }

    [Fact]
    public async Task Clearing_the_props_removes_every_cached_prop()
    {
        await _harness.PageAsync(new InertiaProps { ["a"] = Stats("a"), ["b"] = Stats("b") });
        await _harness.Services.GetRequiredService<IInertiaCache>().ClearPropsAsync(TestContext.Current.CancellationToken);
        await _harness.PageAsync(new InertiaProps { ["a"] = Stats("a"), ["b"] = Stats("b") });
        Assert.Equal(4, _loads);
    }

    [Fact]
    public async Task A_value_can_be_set_without_its_loader()
    {
        var cache = _harness.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("stats", new User("saved", "s@example.com"), TimeSpan.FromMinutes(5), cancellationToken: TestContext.Current.CancellationToken);
        var page = await _harness.PageAsync(new InertiaProps { ["stats"] = Stats() });
        JsonAssert.Equal("""{"name":"saved","email":"s@example.com"}""", page["props"]!["stats"]);
        Assert.Equal(0, _loads);

        // A set value carries tags like a loaded one, and the scroll metadata of a value that provides it.
        await cache.SetPropAsync("posts", new PagedUsers([new User("set")], 2, HasMore: false), TimeSpan.FromMinutes(5), tags: ["feed"], cancellationToken: TestContext.Current.CancellationToken);
        InertiaProp Posts() => Scroll(() => new PagedUsers([new User($"u{++_loads}")], 1, HasMore: true)).Cache("posts", TimeSpan.FromMinutes(1));
        page = await _harness.PageAsync(new InertiaProps { ["posts"] = Posts() });
        Assert.Equal("set", (string?)page["props"]!["posts"]!["data"]![0]!["name"]);
        Assert.Equal(1, (int?)page["scrollProps"]!["posts"]!["previousPage"]);
        await cache.RemoveByTagAsync("feed", TestContext.Current.CancellationToken);
        page = await _harness.PageAsync(new InertiaProps { ["posts"] = Posts() });
        Assert.Equal("u1", (string?)page["props"]!["posts"]!["data"]![0]!["name"]);
    }

    [Fact]
    public async Task A_stale_value_is_served_and_refreshed_after_the_response()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        InertiaProp Feed() => Prop(() => $"load {++_loads}").Cache("feed", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5));

        var (first, completion) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 1", (string?)first["props"]!["feed"]);
        Assert.Equal(0, completion.Pending); // a fresh or loaded value schedules nothing

        time.Advance(TimeSpan.FromMinutes(2));
        var (stale, refresh) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 1", (string?)stale["props"]!["feed"]);
        Assert.Equal(1, _loads); // the loader waits for the response to be sent

        // Another request meanwhile serves the stale value too, without a second refresh.
        var (again, other) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 1", (string?)again["props"]!["feed"]);
        Assert.Equal(0, other.Pending);

        await harness.CompleteRefreshAsync(refresh);
        Assert.Equal(2, _loads);
        var (fresh, _) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 2", (string?)fresh["props"]!["feed"]);

        // Past the stale time too, the loader runs during the request again.
        time.Advance(TimeSpan.FromMinutes(10));
        var (expired, _) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 3", (string?)expired["props"]!["feed"]);
    }

    [Fact]
    public async Task A_slow_prop_refresh_does_not_hold_the_response_completion_callback()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        var worker = harness.Services.GetRequiredService<InertiaRefreshQueue>();
        await worker.StartAsync(TestContext.Current.CancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Feed() => Prop(async ct =>
        {
            var count = Interlocked.Increment(ref _loads);
            if (count > 1)
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
            }

            return count;
        }).Cache("feed", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5));
        try
        {
            await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
            time.Advance(TimeSpan.FromMinutes(2));
            var (page, completion) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
            Assert.Equal(1, (int?)page["props"]!["feed"]);
            Assert.False(started.Task.IsCompleted);
            await completion.CompleteAsync().WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var (again, other) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
            Assert.Equal(1, (int?)again["props"]!["feed"]);
            Assert.Equal(0, other.Pending);
            Assert.Equal(2, _loads);
            release.TrySetResult();
            await harness.CompleteRefreshAsync(completion);
            var (fresh, _) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
            Assert.Equal(2, (int?)fresh["props"]!["feed"]);
        }
        finally
        {
            release.TrySetResult();
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_queued_prop_refresh_respects_invalidation(bool byTag)
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        InertiaProps Page() => new()
        {
            ["feed"] = Prop(() => ++_loads).Cache("feed", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5), tags: ["feed-tag"]),
        };

        await RenderAsync(harness, Page());
        time.Advance(TimeSpan.FromMinutes(2));
        var (_, refresh) = await RenderAsync(harness, Page());
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        if (byTag) await cache.RemoveByTagAsync("feed-tag", TestContext.Current.CancellationToken);
        else await cache.RemovePropAsync("feed", TestContext.Current.CancellationToken);

        await harness.CompleteRefreshAsync(refresh);
        Assert.Equal(1, _loads);
        await RenderAsync(harness, Page());
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task A_refresh_skips_its_loader_when_a_fresh_value_was_stored_since()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        InertiaProp Feed() => Prop(() => $"load {++_loads}").Cache("feed", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5));

        await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        time.Advance(TimeSpan.FromMinutes(2));
        var (_, refresh) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });

        // Another refresh (or another app instance sharing the store) stores a fresh value before this response's refresh runs.
        await harness.Services.GetRequiredService<IInertiaCache>().SetPropAsync("feed", "saved", TimeSpan.FromMinutes(1), cancellationToken: TestContext.Current.CancellationToken);
        await harness.CompleteRefreshAsync(refresh);
        Assert.Equal(1, _loads);
        var (page, _) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("saved", (string?)page["props"]!["feed"]);
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_stale_value_and_is_logged()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        var fail = false;
        InertiaProp Feed() => Prop(() => fail ? throw new InvalidOperationException("db down") : $"load {++_loads}")
            .Cache("feed", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5));

        await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        time.Advance(TimeSpan.FromMinutes(2));
        fail = true;
        var (_, refresh) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        await harness.CompleteRefreshAsync(refresh);
        Assert.Contains(harness.Logs.Entries, e => e.Level == LogLevel.Warning && e.Exception?.Message == "db down");

        // The next stale read tries again.
        fail = false;
        var (page, retry) = await RenderAsync(harness, new InertiaProps { ["feed"] = Feed() });
        Assert.Equal("load 1", (string?)page["props"]!["feed"]);
        await harness.CompleteRefreshAsync(retry);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task Stale_props_of_one_response_refresh_one_after_another()
    {
        var time = new FakeTimeProvider();
        var harness = new Harness(timeProvider: time);
        var running = 0;
        var overlapped = false;
        InertiaProp Slow(string key) => Prop(async ct =>
        {
            overlapped |= Interlocked.Increment(ref running) > 1;
            await Task.Delay(10, ct);
            Interlocked.Decrement(ref running);
            return ++_loads;
        }).Parallel().Cache(key, TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5));

        await RenderAsync(harness, new InertiaProps { ["a"] = Slow("a"), ["b"] = Slow("b") });
        time.Advance(TimeSpan.FromMinutes(2));
        var (_, refresh) = await RenderAsync(harness, new InertiaProps { ["a"] = Slow("a"), ["b"] = Slow("b") });
        Assert.Equal(1, refresh.Pending);
        Assert.Equal(2, _loads);
        overlapped = false;
        await harness.CompleteRefreshAsync(refresh);
        Assert.Equal(4, _loads);
        Assert.False(overlapped);
    }

    [Fact]
    public async Task A_removal_and_replacement_wait_for_a_store_under_way_and_land_after_it()
    {
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new RecordingStore { AfterFirstWrite = async () => { written.TrySetResult(); await release.Task; } };
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        InertiaProps Page() => new() { ["orders"] = Prop(() => $"load {++_loads}").Cache("orders", TimeSpan.FromMinutes(5)) };

        // The fill's store has written its bytes but not returned when the key is removed and a new value is set.
        var filling = harness.PageAsync(Page());
        await written.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Task mutations;
        try
        {
            await cache.RemovePropAsync("unrelated", TestContext.Current.CancellationToken).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await cache.ClearSsrAsync(TestContext.Current.CancellationToken).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            var removal = cache.RemovePropAsync("orders", TestContext.Current.CancellationToken).AsTask();
            Assert.False(removal.IsCompleted);
            mutations = ReplaceAfterRemovalAsync(removal);
        }
        finally
        {
            release.SetResult();
        }

        async Task ReplaceAfterRemovalAsync(Task removal)
        {
            await removal;
            await cache.SetPropAsync("orders", "seeded", TimeSpan.FromMinutes(5), cancellationToken: TestContext.Current.CancellationToken);
        }

        await mutations.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal("load 1", (string?)(await filling)["props"]!["orders"]);

        Assert.Equal("seeded", (string?)(await harness.PageAsync(Page()))["props"]!["orders"]);
        Assert.Equal(1, _loads);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("replace")]
    public async Task A_reader_after_a_mutation_does_not_join_or_receive_an_older_fill(string mutation)
    {
        var cache = _harness.Services.GetRequiredService<IInertiaCache>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProp Orders(bool slow) => Prop(async ct =>
        {
            var load = ++_loads;
            if (slow)
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
            }

            return $"orders {load}";
        }).Cache("orders", TimeSpan.FromMinutes(5));

        var old = _harness.PageAsync(new InertiaProps { ["orders"] = Orders(slow: true) });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        if (mutation == "remove") await cache.RemovePropAsync("orders", TestContext.Current.CancellationToken);
        else await cache.SetPropAsync("orders", "replaced", TimeSpan.FromMinutes(5), cancellationToken: TestContext.Current.CancellationToken);

        // Started after the mutation, before the old fill finishes: it must not wait for, or be handed, the old value.
        var reader = await _harness.PageAsync(new InertiaProps { ["orders"] = Orders(slow: false) });
        Assert.Equal(mutation == "remove" ? "orders 2" : "replaced", (string?)reader["props"]!["orders"]);

        release.SetResult();
        Assert.Equal("orders 1", (string?)(await old)["props"]!["orders"]); // the initiating request keeps its own value
        var after = await _harness.PageAsync(new InertiaProps { ["orders"] = Orders(slow: false) });
        Assert.Equal(mutation == "remove" ? "orders 2" : "replaced", (string?)after["props"]!["orders"]); // a hit, not the old bytes
        Assert.Equal(mutation == "remove" ? 2 : 1, _loads);
    }

    [Theory]
    [InlineData("other key", 1)]
    [InlineData("other tag", 1)]
    [InlineData("clear ssr", 1)]
    [InlineData("own tag", 2)]
    [InlineData("clear props", 2)]
    public async Task A_mutation_discards_only_the_loads_of_its_own_key_or_tag(string mutation, int loads)
    {
        var cache = _harness.Services.GetRequiredService<IInertiaCache>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProps Page() => new()
        {
            ["orders"] = Prop(async ct =>
            {
                var load = ++_loads;
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
                return $"orders {load}";
            }).Cache("orders", TimeSpan.FromMinutes(5), tags: ["user:1"]),
        };

        var filling = _harness.PageAsync(Page());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await (mutation switch
        {
            "other key" => cache.RemovePropAsync("customers", TestContext.Current.CancellationToken),
            "other tag" => cache.RemoveByTagAsync("user:2", TestContext.Current.CancellationToken),
            "clear ssr" => cache.ClearSsrAsync(TestContext.Current.CancellationToken),
            "own tag" => cache.RemoveByTagAsync("user:1", TestContext.Current.CancellationToken),
            _ => cache.ClearPropsAsync(TestContext.Current.CancellationToken),
        });

        // Joins the fill that is still loading unless the mutation reached it; then it loads afresh.
        var reader = _harness.PageAsync(Page());
        release.SetResult();
        Assert.Equal("orders 1", (string?)(await filling)["props"]!["orders"]);
        Assert.Equal($"orders {loads}", (string?)(await reader)["props"]!["orders"]);
        Assert.Equal($"orders {loads}", (string?)(await _harness.PageAsync(Page()))["props"]!["orders"]); // what the store kept
        Assert.Equal(loads, _loads);
    }

    [Fact]
    public async Task A_store_that_does_not_answer_at_once_gets_a_pages_reads_together_and_loaders_still_run_in_turn()
    {
        var store = new RecordingStore { ReadDelay = TimeSpan.FromMilliseconds(50) };
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var running = 0;
        var overlapped = false;
        InertiaProp Cached(string key) => Prop(async ct =>
        {
            overlapped |= Interlocked.Increment(ref running) > 1;
            await Task.Yield();
            Interlocked.Decrement(ref running);
            return $"{key} {++_loads}";
        }).Cache(key, TimeSpan.FromMinutes(5));
        InertiaProps Page() => new() { ["a"] = Cached("a"), ["b"] = Cached("b"), ["nested"] = new Dictionary<string, object?> { ["c"] = Cached("c") } };

        // The first render finds out that the store is not local (unless a Parallel() prop already made renders plan).
        var first = await harness.PageAsync(Page());
        Assert.Equal("a 1", (string?)first["props"]!["a"]);
        Assert.Equal("b 2", (string?)first["props"]!["b"]);
        Assert.Equal("c 3", (string?)first["props"]!["nested"]!["c"]);
        var stores = harness.Services.GetRequiredService<DeferredStores>();
        await stores.WhenIdleAsync(); // a custom store is read once more before each store

        store.MaxReadsInFlight = 0;
        var hits = await harness.PageAsync(Page());
        Assert.Equal(3, store.MaxReadsInFlight);
        Assert.Equal(first["props"]!.ToJsonString(), hits["props"]!.ToJsonString());
        Assert.Equal(3, _loads);

        // Misses: the reads still go out together, and each loader runs when the walk reaches its prop.
        store.Values.Clear();
        var misses = await harness.PageAsync(Page());
        Assert.Equal("a 4", (string?)misses["props"]!["a"]);
        Assert.Equal("b 5", (string?)misses["props"]!["b"]);
        Assert.Equal("c 6", (string?)misses["props"]!["nested"]!["c"]);
        Assert.False(overlapped);
        await stores.WhenIdleAsync();

        // A partial reload only reads what it returns.
        store.MaxReadsInFlight = 0;
        var partial = await harness.PageAsync(Page(), c => c.AsPartial(only: "b"));
        Assert.Equal(1, store.MaxReadsInFlight);
        Assert.Equal("b 5", (string?)partial["props"]!["b"]);
        Assert.Null(partial["props"]!["a"]);
    }

    [Fact]
    public async Task A_custom_store_gets_prefixed_keys_and_the_tags()
    {
        var store = new RecordingStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var props = new InertiaProps { ["n"] = Prop(() => ++_loads).Cache("n", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(2), tags: ["t"]) };

        await harness.PageAsync(props);
        var page = await harness.PageAsync(props);
        Assert.Equal(1, (int?)page["props"]!["n"]);
        var (key, options) = Assert.Single(store.Sets);
        Assert.Equal(PropKey("n"), key);
        Assert.Equal("inertia:prop:n", key.ToString());
        Assert.Equal(TimeSpan.FromMinutes(3), options.Expiration);
        Assert.Equal(new[] { "t", InertiaCacheTags.Props }, options.Tags);
    }

    [Fact]
    public async Task A_failing_store_renders_without_the_cache_and_logs_once()
    {
        var store = new RecordingStore { Fail = true };
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        for (var i = 0; i < 3; i++)
        {
            var page = await harness.PageAsync(new InertiaProps { ["stats"] = Stats() });
            Assert.Equal($"load {i + 1}", (string?)page["props"]!["stats"]!["name"]);
        }

        Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("cache store failed", StringComparison.Ordinal));
        var api = harness.Services.GetRequiredService<IInertiaCache>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.RemovePropAsync("stats", TestContext.Current.CancellationToken).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.ClearPropsAsync(TestContext.Current.CancellationToken).AsTask());
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.ClearSsrAsync(TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public async Task Values_from_another_format_read_as_a_miss()
    {
        var store = new RecordingStore();
        store.Values[PropKey("stats")] = [9, 0, 1, 2, 3];
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var page = await harness.PageAsync(new InertiaProps { ["stats"] = Stats() });
        Assert.Equal("load 1", (string?)page["props"]!["stats"]!["name"]);
    }

    [Fact]
    public async Task Bulk_planning_reads_only_selected_keys_and_counts_each_key_once()
    {
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var props = new InertiaProps { ["a"] = Stats("a"), ["b"] = Stats("b"), ["c"] = Stats("c") };
        await harness.PageAsync(props);
        Assert.Equal(3, _loads);
        store.Batches.Clear();

        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        using var listener = new MeterListener();
        var outcomes = new List<string>();
        listener.InstrumentPublished = (instrument, active) =>
        {
            if (ReferenceEquals(instrument.Meter, meter) && instrument.Name == "inertia.cache.prop.lookups")
                active.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            Assert.Equal(1, value);
            foreach (var tag in tags)
                if (tag.Key == "outcome") outcomes.Add((string)tag.Value!);
        });
        listener.Start();

        var hit = await harness.PageAsync(props, c => c.AsPartial(only: "a,b"));
        Assert.Equal(["a", "b"], Assert.Single(store.Batches).Select(key => key.Value).Order());
        JsonAssert.Missing(hit["props"]!, "c");
        Assert.Equal(["fresh", "fresh"], outcomes);
        Assert.Equal(3, _loads);

        store.Batches.Clear();
        await harness.PageAsync(props, c => c.AsPartial(only: "b"));
        Assert.Empty(store.Batches);
        Assert.Equal(3, _loads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Repeated_keys_are_admitted_once_only_when_tags_agree(bool matching)
    {
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var local = harness.Services.GetRequiredService<InertiaLocalCache>();
        var duration = TimeSpan.FromMinutes(5);
        await harness.Services.GetRequiredService<IInertiaCache>().SetPropAsync("k", 17, duration, tags: ["x"],
            cancellationToken: TestContext.Current.CancellationToken);
        InertiaProp Cached(string tag) => Prop(() => 99).Cache("k", duration, tags: [tag]);
        InertiaProps Props() => new() { ["a"] = Cached("x"), ["b"] = Cached(matching ? "x" : "y") };

        var before = store.IndividualReads;
        for (var i = 0; i < 2; i++)
        {
            var page = await harness.PageAsync(Props());
            Assert.Equal(17, (int)page["props"]!["a"]!);
            Assert.Equal(17, (int)page["props"]!["b"]!);
        }
        Assert.Equal(matching ? 1 : 0, local.Count);
        Assert.Equal(before + (matching ? 1 : 2), store.IndividualReads);
        local.InvalidateTag("x");
        Assert.Equal(0, local.Count);
        var reads = store.IndividualReads;
        await harness.PageAsync(Props(), c => c.AsPartial(only: "a,b"));
        Assert.Equal(reads + 1, store.IndividualReads);
        Assert.Empty(store.Batches);
    }

    private static (MeterListener Listener, List<string> Outcomes) ListenToPropLookups(Harness harness)
    {
        var meter = harness.Services.GetRequiredService<IMeterFactory>().Create(InertiaDiagnostics.MeterName);
        var listener = new MeterListener();
        var outcomes = new List<string>();
        listener.InstrumentPublished = (instrument, active) =>
        {
            if (ReferenceEquals(instrument.Meter, meter) && instrument.Name == "inertia.cache.prop.lookups")
                active.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            Assert.Equal(1, value);
            foreach (var tag in tags)
                if (tag.Key == "outcome") outcomes.Add((string)tag.Value!);
        });
        listener.Start();
        return (listener, outcomes);
    }

    [Fact]
    public async Task Batch_admission_checks_the_stored_tag_set_even_when_duplicate_readers_agree()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var duration = TimeSpan.FromMinutes(5);
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("k", 1, duration, tags: ["tenant:7", "feed", "feed"], cancellationToken: ct);
        await cache.SetPropAsync("m", 2, duration, tags: ["tenant:8", "feed"], cancellationToken: ct);
        InertiaProps Props() => new()
        {
            ["a"] = Prop(() => 99).Cache("k", duration, tags: ["feed"]),
            ["b"] = Prop(() => 99).Cache("k", duration, tags: ["feed"]),
            ["c"] = Prop(() => 99).Cache("m", duration, tags: ["feed", "tenant:8", InertiaCacheTags.Props]),
            ["d"] = Prop(() => 99).Cache("m", duration, tags: ["tenant:8", "feed", "feed"]),
        };
        var page = await harness.PageAsync(Props());
        Assert.Equal([1, 1, 2, 2], new[] { "a", "b", "c", "d" }.Select(name => (int)page["props"]![name]!));
        Assert.Single(store.Batches);
        var local = harness.Services.GetRequiredService<InertiaLocalCache>();
        Assert.Null(local.TryGet(PropKey("k"), local.Now()));
        Assert.NotNull(local.TryGet(PropKey("m"), local.Now()));
        await cache.RemoveByTagAsync("tenant:7", ct);
        page = await harness.PageAsync(Props());
        Assert.Equal(99, (int)page["props"]!["a"]!);
        Assert.Equal(2, (int)page["props"]!["c"]!);
    }

    [Fact]
    public async Task A_duplicate_key_page_served_entirely_from_the_local_layer_records_one_lookup_per_distinct_key()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var duration = TimeSpan.FromMinutes(5);
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("k", 1, duration, cancellationToken: ct);
        await cache.SetPropAsync("m", 2, duration, cancellationToken: ct);
        InertiaProps Props() => new()
        {
            ["a"] = Prop(() => 99).Cache("k", duration),
            ["b"] = Prop(() => 99).Cache("k", duration),
            ["c"] = Prop(() => 99).Cache("m", duration),
            ["d"] = Prop(() => 99).Cache("k", duration),
        };

        var warm = await harness.PageAsync(Props()); // reads the store once, offers each distinct key to the local layer
        Assert.Equal([1, 1, 2, 1], new[] { "a", "b", "c", "d" }.Select(name => (int)warm["props"]![name]!));
        Assert.Equal(2, harness.Services.GetRequiredService<InertiaLocalCache>().Count);
        store.Batches.Clear();
        var reads = store.IndividualReads;

        var (listener, outcomes) = ListenToPropLookups(harness);
        using (listener)
        {
            var page = await harness.PageAsync(Props());
            Assert.Equal([1, 1, 2, 1], new[] { "a", "b", "c", "d" }.Select(name => (int)page["props"]![name]!));
        }

        Assert.Empty(store.Batches);
        Assert.Equal(reads, store.IndividualReads);
        Assert.Equal(["fresh", "fresh"], outcomes); // keys k and m, once each, not four
    }

    [Theory]
    [InlineData("a", "b,c")]
    [InlineData("b", "a,c")]
    [InlineData("c", "a,b")]
    public async Task A_partly_local_page_reads_only_the_rest_from_the_store_by_position(string warmed, string asked)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var duration = TimeSpan.FromMinutes(5);
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        var values = new Dictionary<string, int> { ["a"] = 10, ["b"] = 20, ["c"] = 30 };
        foreach (var (name, value) in values) await cache.SetPropAsync("key-" + name, value, duration, cancellationToken: ct);
        InertiaProps Props() => new()
        {
            ["a"] = Prop(() => -1).Cache("key-a", duration),
            ["b"] = Prop(() => -1).Cache("key-b", duration),
            ["c"] = Prop(() => -1).Cache("key-c", duration),
        };

        var local = harness.Services.GetRequiredService<InertiaLocalCache>();
        await harness.PageAsync(Props()); // one batch read for all three, kept locally (and the component learns that it plans reads)
        foreach (var name in values.Keys.Where(name => name != warmed)) local.Drop(PropKey("key-" + name));
        Assert.Equal(1, local.Count);
        store.Batches.Clear();

        var (listener, outcomes) = ListenToPropLookups(harness);
        using (listener)
        {
            var page = await harness.PageAsync(Props());
            foreach (var (name, value) in values) Assert.Equal(value, (int)page["props"]![name]!);
        }

        var batch = Assert.Single(store.Batches);
        Assert.Equal(asked.Split(',').Select(name => "key-" + name), batch.Select(key => key.Value)); // the unwarmed ones, in prop order
        Assert.Equal(["fresh", "fresh", "fresh"], outcomes);
        Assert.Equal(3, harness.Services.GetRequiredService<InertiaLocalCache>().Count);

        store.Batches.Clear();
        var again = await harness.PageAsync(Props());
        Assert.Empty(store.Batches);
        foreach (var (name, value) in values) Assert.Equal(value, (int)again["props"]![name]!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_remote_read_preserves_duplicate_local_hits_without_running_their_loader(bool batch)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new BulkRecordingStore();
        var harness = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var duration = TimeSpan.FromMinutes(5);
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("local", 42, duration, cancellationToken: ct);
        InertiaProp Local() => Prop(() => { _loads++; return 71; }).Cache("local", duration);
        var props = new InertiaProps
        {
            ["first"] = Local(),
            ["remote"] = Prop(() => 11).Cache("remote", duration),
            ["again"] = Local(),
        };
        if (batch) props["other"] = Prop(() => 12).Cache("other", duration);
        await harness.Services.GetRequiredService<InertiaCaching>().GetPropAsync(Local().Caching!, ct);
        store.ReadGate = Task.FromException(new InvalidOperationException("store down"));
        var page = await harness.PageAsync(props);
        Assert.Equal(42, (int)page["props"]!["first"]!);
        Assert.Equal(42, (int)page["props"]!["again"]!);
        Assert.Equal(11, (int)page["props"]!["remote"]!);
        if (batch) Assert.Equal(12, (int)page["props"]!["other"]!);
        Assert.Equal(0, _loads);
    }

    [Theory]
    [InlineData("expiry")]
    [InlineData("max-age")]
    [InlineData("replace")]
    [InlineData("remove")]
    [InlineData("unrelated")]
    [InlineData("single")]
    [InlineData("cancel")]
    public async Task A_mixed_batch_rechecks_local_slots_when_the_store_fails(string change)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var ct = cancellation.Token;
        var time = new FakeTimeProvider();
        var store = new BulkRecordingStore();
        var harness = new Harness(timeProvider: time, configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var cache = harness.Services.GetRequiredService<IInertiaCache>();
        var reader = harness.Services.GetRequiredService<InertiaCaching>();
        var metrics = harness.Services.GetRequiredService<InertiaMetrics>();
        var duration = change == "expiry" ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(5);
        InertiaProp Cached(string key) => Prop(() => 71).Cache(key, duration);
        var local = Cached("local");
        await cache.SetPropAsync("local", 42, duration, staleFor: duration, cancellationToken: ct);
        Assert.NotNull(await reader.GetPropAsync(local.Caching!, ct));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.ReadGate = gate.Task;
        var single = change == "single";
        var pending = reader.GetPropsAsync(store, [Cached("z"), local, Cached(single ? "z" : "a"), local, Cached("z")], metrics, null, ct);
        Assert.False(pending.IsCompleted);
        store.ReadGate = Task.CompletedTask;
        switch (change)
        {
            case "expiry":
                time.Advance(duration);
                break;
            case "max-age":
                time.Advance(TimeSpan.FromMinutes(1));
                break;
            case "single":
                break;
            case "replace":
                await cache.SetPropAsync("local", 99, duration, cancellationToken: ct);
                var newer = await reader.GetPropsAsync(store, [Cached("a"), local, Cached("z")], metrics, null, ct);
                Assert.True(newer[1]!.Value.Json.Span.SequenceEqual("99"u8));
                break;
            case "cancel":
                await cancellation.CancelAsync();
                break;
            default:
                await cache.RemovePropAsync(change == "remove" ? "local" : "other", ct);
                break;
        }
        var (listener, outcomes) = ListenToPropLookups(harness);
        using (listener)
        {
            gate.SetException(new InvalidOperationException("store down"));
            if (change == "cancel")
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                Assert.Empty(outcomes);
                return;
            }
            var hits = await pending;
            Assert.Null(hits[0]);
            Assert.Null(hits[2]);
            Assert.Null(hits[4]);
            Assert.Equal(hits[1], hits[3]);
            if (change == "replace") Assert.True(hits[1]!.Value.Json.Span.SequenceEqual("99"u8));
            else if (change is "unrelated" or "single") Assert.True(hits[1]!.Value.Json.Span.SequenceEqual("42"u8));
            else Assert.Null(hits[1]);
            if (single) Assert.Equal(["error", "fresh"], outcomes);
            else Assert.Equal(["error", hits[1] is null ? "miss" : "fresh", "error"], outcomes);
        }
    }

    private sealed class BulkRecordingStore : IInertiaCacheStore, IInertiaBulkPropStore
    {
        private readonly RecordingStore _inner = new();
        public List<InertiaCacheKey[]> Batches { get; } = [];
        public bool WaitForCancellation { get; init; }
        public bool BatchCancelled { get; private set; }
        public int IndividualReads { get; private set; }
        public Task ReadGate { get; set; } = Task.CompletedTask;

        public async ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken)
        {
            if (WaitForCancellation)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
                finally { BatchCancelled = cancellationToken.IsCancellationRequested; }
            }
            await ReadGate;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            Batches.Add(keys);
            return keys.Select(key => _inner.Values.TryGetValue(key, out var value) ? (ReadOnlyMemory<byte>?)value : null).ToArray();
        }

        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            IndividualReads++;
            await ReadGate;
            return await _inner.GetAsync(key, cancellationToken);
        }
        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
            _inner.SetAsync(key, value, options, cancellationToken);
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => _inner.RemoveAsync(key, cancellationToken);
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => _inner.RemoveByTagAsync(tag, cancellationToken);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(65, true)]
    public async Task Earlier_prop_failure_cancels_the_batch_and_does_not_start_individual_reads(int count, bool batch)
    {
        var store = new BulkRecordingStore { WaitForCancellation = true };
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var props = new InertiaProps
        {
            ["failure"] = Prop<int>(static () => throw new InvalidOperationException("prop failed")),
        };
        for (var i = 0; i < count; i++)
        {
            var name = $"prop{i}";
            props[name] = Stats(name);
        }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await harness.PageAsync(props).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal("prop failed", error.Message);
        Assert.Equal(batch, store.BatchCancelled);
        Assert.Equal(0, store.IndividualReads);
    }

    [Fact]
    public async Task Parallel_cached_props_wait_for_a_slow_store_before_their_loader()
    {
        var store = new RecordingStore { Yield = true };
        var harness = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        InertiaProp Slow() => Prop(async ct =>
        {
            await Task.Yield();
            return ++_loads;
        }).Parallel().Cache("slow", TimeSpan.FromMinutes(1));

        await harness.PageAsync(new InertiaProps { ["slow"] = Slow(), ["other"] = Prop(async ct => await Task.FromResult(0)).Parallel() });
        var hit = await harness.PageAsync(new InertiaProps { ["slow"] = Slow(), ["other"] = Prop(async ct => await Task.FromResult(0)).Parallel() });
        Assert.Equal(1, (int?)hit["props"]!["slow"]);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_replaced_value_is_only_removed_by_its_own_tags()
    {
        var store = _harness.Services.GetRequiredService<IInertiaCacheStore>();
        await store.SetAsync(PropKey("k"), [1], new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["x"]), TestContext.Current.CancellationToken);
        byte[] replaced = [2];
        await store.SetAsync(PropKey("k"), replaced, new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["y"]), TestContext.Current.CancellationToken);

        await store.RemoveByTagAsync("x", TestContext.Current.CancellationToken);
        Assert.Same(replaced, await store.GetAsync(PropKey("k"), TestContext.Current.CancellationToken));
        await store.RemoveByTagAsync("y", TestContext.Current.CancellationToken);
        Assert.Null(await store.GetAsync(PropKey("k"), TestContext.Current.CancellationToken));
    }

    private static InertiaCacheKey PropKey(string key) => new(InertiaCacheEntryKind.Prop, key);

    [Fact]
    public async Task Tag_invalidation_waits_for_entry_publication()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var invalidating = new ManualResetEventSlim();
        using var memory = new MemoryCache(new MemoryCacheOptions());
        using var intercepted = new PublicationCache(memory, () =>
        {
            entered.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        });
        using var store = new MemoryInertiaCacheStore(intercepted, Options.Create(new InertiaOptions()), TimeProvider.System);
        var key = PropKey("publishing");
        // Both block on events: dedicated threads, so a busy thread pool cannot delay their start past the waits below.
        var writer = Dedicated(async () => await store.SetAsync(key, [1], new InertiaCacheEntryOptions(TimeSpan.FromMinutes(1), ["tag"]), default));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var invalidation = Dedicated(async () =>
        {
            invalidating.Set();
            await store.RemoveByTagAsync("tag", TestContext.Current.CancellationToken);
        });
        try
        {
            Assert.True(invalidating.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            await Task.WhenAny(invalidation, Task.Delay(100, TestContext.Current.CancellationToken));
            Assert.False(invalidation.IsCompleted);
        }
        finally
        {
            release.Set();
            await Task.WhenAll(writer, invalidation).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }

        Assert.Null(await store.GetAsync(key, TestContext.Current.CancellationToken));

        static Task Dedicated(Func<Task> work) =>
            Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
    }

    private sealed class PublicationCache(IMemoryCache inner, Action beforeCreate) : IMemoryCache
    {
        public ICacheEntry CreateEntry(object key)
        {
            beforeCreate();
            return inner.CreateEntry(key);
        }

        public bool TryGetValue(object key, out object? value) => inner.TryGetValue(key, out value);

        public void Remove(object key) => inner.Remove(key);

        public void Dispose() { }
    }

    private static async Task<(System.Text.Json.Nodes.JsonObject Page, CompletingResponseFeature Completion)> RenderAsync(Harness harness, InertiaProps props)
    {
        var context = harness.Context();
        var completion = CompletingResponseFeature.On(context);
        var body = await Harness.ExecuteAsync(context, Render("TestComponent", props));
        return (Harness.ParsePage(body), completion);
    }

    /// <summary>A dictionary store that records what it is given, and can fail or answer asynchronously.</summary>
    /// <summary>The first read that misses waits for <see cref="Release"/> after reading.</summary>
    private sealed class HeldMissStore : IInertiaCacheStore
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<InertiaCacheKey, byte[]> _values = new();
        private int _held;

        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            var value = _values.GetValueOrDefault(key);
            if (value is null && Interlocked.Exchange(ref _held, 1) == 0)
            {
                Held.SetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return value;
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            _values[key] = value;
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            _values.TryRemove(key, out _);
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private sealed class CountingStore(IInertiaCacheStore inner, Func<InertiaCacheKey, Task> read) : IInertiaCacheStore
    {
        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            await read(key);
            return await inner.GetAsync(key, cancellationToken);
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
            inner.SetAsync(key, value, options, cancellationToken);

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => inner.RemoveAsync(key, cancellationToken);

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => inner.RemoveByTagAsync(tag, cancellationToken);
    }

    /// <summary>A store whose writes wait for <see cref="Release"/> (or their token), counting how many are under way together.</summary>
    internal sealed class GatedStore : IInertiaCacheStore
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<InertiaCacheKey, byte[]> _values = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inFlight;
        private int _started;

        public int MaxWritesInFlight;

        public void Release() => _release.TrySetResult();

        public async Task WaitForWritesAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Volatile.Read(ref _started) < count)
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"{_started} of {count} writes started");
                await Task.Delay(5);
            }
        }

        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) => ValueTask.FromResult(_values.GetValueOrDefault(key));

        public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            var inFlight = Interlocked.Increment(ref _inFlight);
            InterlockedMax(ref MaxWritesInFlight, inFlight);
            Interlocked.Increment(ref _started);
            try
            {
                await _release.Task.WaitAsync(cancellationToken);
                _values[key] = value;
                _tags[key] = options.Tags;
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<InertiaCacheKey, IReadOnlyList<string>> _tags = new();

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            _values.TryRemove(key, out _);
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            foreach (var (key, tags) in _tags)
            {
                if (tags.Contains(tag)) _values.TryRemove(key, out _);
            }

            return ValueTask.CompletedTask;
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) { }
        }
    }

    // Thread-safe: a render's stores run beside its reads.
    internal sealed class RecordingStore : IInertiaCacheStore
    {
        public Dictionary<InertiaCacheKey, byte[]> Values { get; } = [];

        public List<(InertiaCacheKey Key, InertiaCacheEntryOptions Options)> Sets { get; } = [];

        public bool Fail { get; init; }

        public bool FailWrites { get; init; }

        public bool Yield { get; init; }

        public Func<Task>? AfterFirstWrite { get; init; }

        public int MaxReadsInFlight { get; set; }

        /// <summary>How long a read takes: long enough that reads started together are in flight together.</summary>
        public TimeSpan ReadDelay { get; init; }

        private int _readsInFlight;

        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            // Reads start one after another on the caller's thread; they finish on pool threads.
            MaxReadsInFlight = Math.Max(MaxReadsInFlight, Interlocked.Increment(ref _readsInFlight));
            try
            {
                await Pause();
                if (ReadDelay > TimeSpan.Zero) await Task.Delay(ReadDelay, cancellationToken);
                lock (Values) return Values.GetValueOrDefault(key);
            }
            finally
            {
                Interlocked.Decrement(ref _readsInFlight);
            }
        }

        public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            await Pause();
            if (FailWrites) throw new InvalidOperationException("store write failed");
            bool first;
            lock (Values)
            {
                Values[key] = value;
                Sets.Add((key, options));
                first = Sets.Count == 1;
            }

            if (AfterFirstWrite is { } after && first) await after();
        }

        public async ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            await Pause();
            lock (Values) Values.Remove(key);
        }

        public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            await Pause();
            lock (Values)
            {
                foreach (var (key, options) in Sets)
                {
                    if (options.Tags.Contains(tag)) Values.Remove(key);
                }
            }
        }

        private async ValueTask Pause()
        {
            if (Fail) throw new InvalidOperationException("store down");
            if (Yield) await Task.Yield();
        }
    }
}
