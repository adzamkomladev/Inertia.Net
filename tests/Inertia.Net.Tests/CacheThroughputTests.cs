using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

public sealed class CacheThroughputTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Duplicate_foreground_misses_reuse_the_settled_value_even_when_publication_fails()
    {
        var store = new CachedPropsTests.RecordingStore { FailWrites = true };
        var h = new Harness(configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var calls = 0;
        InertiaProp Value() => Prop(() => ++calls).Cache("shared", Minute);
        for (var visit = 1; visit <= 2; visit++)
        {
            var page = await h.PageAsync(new InertiaProps { ["a"] = Value(), ["b"] = Value() });
            Assert.Equal(visit, (int?)page["props"]!["a"]);
            Assert.Equal(visit, (int?)page["props"]!["b"]);
            Assert.Equal(visit, calls);
        }
    }

    [Fact]
    public async Task Recipes_evaluate_only_after_selection_and_reuse_set_and_remove_identity()
    {
        var key = InertiaPropCache.ScopedKey("tenant:7", "view", "en", "a:b", "c", "v2");
        Assert.NotEqual(key, InertiaPropCache.ScopedKey("tenant:7", "view", "en", "a", "b:c", "v2"));
        Assert.NotEqual(key, InertiaPropCache.ScopedKey("tenant:8", "view", "en", "a:b", "c", "v2"));
        var recipe = new InertiaPropCache(key, Minute, Minute, ["orders"], maxBytes: 100, useLocalCache: false);
        var store = new CachedPropsTests.RecordingStore();
        var h = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        });
        var cache = h.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync(recipe, 42, Token);
        Assert.Equal(Minute + Minute, Assert.Single(store.Sets).Options.Expiration);
        Assert.Contains("orders", store.Sets[0].Options.Tags);
        var calls = 0;
        var prop = Defer(_ => ValueTask.FromResult(11)).Parallel().Cache(() => { calls++; return recipe; });
        var page = new InertiaProps { ["x"] = prop, ["y"] = 2 };
        await h.PageAsync(page);
        await h.PageAsync(page, c => c.AsPartial(only: "y"));
        await h.PageAsync(new InertiaProps { ["x"] = Prop(() => 1).Once().Cache(() => { calls++; return recipe; }) },
            c => c.AsInertia().WithHeader(InertiaHeaders.ExceptOnceProps, "x"));
        Assert.Equal(0, calls);
        Assert.Equal(42, (int?)(await h.PageAsync(page, c => c.AsPartial(only: "x")))["props"]!["x"]);
        Assert.Equal(1, calls);
        Assert.Equal(0, h.Services.GetRequiredService<InertiaCaching>().Local!.Count);
        await cache.RemovePropAsync(recipe, Token);
        Assert.Equal(11, (int?)(await h.PageAsync(page, c => c.AsPartial(only: "x")))["props"]!["x"]);
        Assert.Equal(2, calls);
        await Assert.ThrowsAsync<ArgumentException>(() => cache.SetPropAsync(recipe, new string('x', 100), Token).AsTask());
        await cache.RemoveByTagAsync("orders", Token);
        Assert.Empty(store.Values);
        await h.PageAsync(new InertiaProps { ["x"] = Prop(() => new string('x', 100)).Cache(recipe) });
        Assert.Empty(store.Values);
    }

    private sealed class PausedStore : IInertiaCacheStore, IInertiaBulkPropStore
    {
        public readonly CachedPropsTests.RecordingStore Inner = new();
        public readonly List<string[]> Calls = [];
        public TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            Calls.Add([key.Value]);
            var value = await Inner.GetAsync(key, cancellationToken);
            await Gate.Task.WaitAsync(cancellationToken);
            return value;
        }

        public async ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken)
        {
            Calls.Add(keys.Select(k => k.Value).ToArray());
            var values = keys.Select(k => (ReadOnlyMemory<byte>?)Inner.Values[k]).ToArray();
            await Gate.Task.WaitAsync(cancellationToken);
            return values;
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
            Inner.SetAsync(key, value, options, cancellationToken);
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => Inner.RemoveAsync(key, cancellationToken);
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => Inner.RemoveByTagAsync(tag, cancellationToken);
    }

    [Fact]
    public async Task Singles_and_overlapping_batches_share_only_pending_slots_and_cancel_individually()
    {
        var time = new FakeTimeProvider();
        var store = new PausedStore();
        var h = new Harness(o => o.SharePendingCacheReads = true, time, s => s.AddSingleton<IInertiaCacheStore>(store));
        var cache = h.Services.GetRequiredService<IInertiaCache>();
        var reader = h.Services.GetRequiredService<InertiaCaching>();
        var metrics = h.Services.GetRequiredService<InertiaMetrics>();
        foreach (var key in new[] { "a", "b", "c", "d" })
            await cache.SetPropAsync(key, 1, Minute, staleFor: key == "d" ? null : Minute, cancellationToken: Token);
        static InertiaProp P(string key) => Prop(() => 0).Cache(key, Minute);
        using var first = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var leader = reader.GetPropAsync(P("a").Caching!, first.Token).AsTask();
        var joins = Enumerable.Range(0, 63).Select(_ => reader.GetPropAsync(P("a").Caching!, Token).AsTask()).ToArray();
        Assert.Single(store.Calls);
        var batch = reader.GetPropsAsync(store, [P("a"), P("b"), P("c")], metrics, null, Token);
        var other = reader.GetPropsAsync(store, [P("b"), P("d")], metrics, null, Token);
        Assert.Equal(3, store.Calls.Count);
        Assert.Equal(["b", "c"], store.Calls[1]);
        Assert.Equal(["d"], store.Calls[2]);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leader);
        time.Advance(Minute);
        var old = store.Gate;
        store.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate.SetResult();
        await cache.SetPropAsync("a", 9, Minute, cancellationToken: Token);
        var newer = await reader.GetPropAsync(P("a").Caching!, Token);
        Assert.True(newer!.Value.Json.Span.SequenceEqual("9"u8));
        old.SetResult();
        Assert.All(await Task.WhenAll(joins), hit => Assert.True(hit!.Value.IsStale));
        Assert.All(await batch, hit => Assert.True(hit!.Value.IsStale));
        Assert.True((await other)[0]!.Value.IsStale);
        Assert.Null((await other)[1]);
        await reader.GetPropAsync(P("b").Caching!, Token);
        Assert.Equal(5, store.Calls.Count);
    }

    [Fact]
    public async Task Failed_and_abandoned_reads_release_their_claim_without_losing_other_batch_hits()
    {
        var store = new PausedStore();
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var h = new Harness(o => o.SharePendingCacheReads = true, time, configureServices: s => s.AddSingleton<IInertiaCacheStore>(store));
        var cache = h.Services.GetRequiredService<IInertiaCache>();
        var reader = h.Services.GetRequiredService<InertiaCaching>();
        var metrics = h.Services.GetRequiredService<InertiaMetrics>();
        var a = Prop(() => 0).Cache("a", Minute);
        var b = Prop(() => 0).Cache("b", Minute);
        await cache.SetPropAsync("b", 9, Minute, cancellationToken: Token);
        using var abandoned = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var cancelled = reader.GetPropAsync(a.Caching!, abandoned.Token).AsTask();
        await abandoned.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        var failed = reader.GetPropAsync(a.Caching!, Token).AsTask();
        var hold = store.Gate;
        store.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Gate.SetResult();
        var mixed = reader.GetPropsAsync(store, [a, b], metrics, null, Token);
        hold.SetException(new IOException("read failed"));
        Assert.Null(await failed);
        var hits = await mixed;
        Assert.Null(hits[0]);
        Assert.True(hits[1]!.Value.Json.Span.SequenceEqual("9"u8));
        // The failure starts a short back-off: the store is not read again until it ends, then once as a probe.
        Assert.Null(await reader.GetPropAsync(a.Caching!, Token));
        Assert.Equal(3, store.Calls.Count);
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(await reader.GetPropAsync(a.Caching!, Token));
        Assert.Equal(4, store.Calls.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_producer_elects_one_replacement_and_bounds_rescued_retries(bool replacementSucceeds)
    {
        var h = new Harness(o => o.Props.ShareCacheRecovery = true);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loads = 0;
        InertiaProps Page() => new()
        {
            ["x"] = Prop(async ct =>
            {
                var call = Interlocked.Increment(ref loads);
                await release.Task.WaitAsync(ct);
                if (call == 1 || !replacementSucceeds) throw new InvalidOperationException();
                return call;
            }).Rescue().Cache("x", Minute),
        };
        var leader = h.PageAsync(Page());
        var joins = Enumerable.Range(0, 63).Select(_ => h.PageAsync(Page())).ToArray();
        Assert.Equal(1, loads);
        release.SetResult();
        Assert.Null((await leader)["props"]!["x"]);
        var pages = await Task.WhenAll(joins).WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal(2, loads);
        Assert.All(pages, page => Assert.Equal(replacementSucceeds ? 2 : (int?)null, (int?)page["props"]!["x"]));
    }

    [Fact]
    public async Task Private_capacity_charges_tag_indexes_and_removes_expired_entries_before_live_entries()
    {
        var clock = new FakeTimeProvider();
        var h = new Harness(o =>
        {
            o.Props.CacheMaxBytes = 1200;
            o.Props.CacheMaxEntries = 2;
            o.Props.CacheAccountForOverhead = true;
        }, clock);
        var cache = h.Services.GetRequiredService<IInertiaCache>();
        var store = h.Services.GetRequiredService<IInertiaCacheStore>();
        ValueTask<byte[]?> Read(string key) => store.GetAsync(new(InertiaCacheEntryKind.Prop, key), Token);
        await cache.SetPropAsync("tagged", 1, Minute, tags: [new string('t', 300)], cancellationToken: Token);
        Assert.Null(await Read("tagged"));
        await cache.SetPropAsync("old", 1, Minute + Minute, cancellationToken: Token);
        await cache.SetPropAsync("expired", 2, Minute, cancellationToken: Token);
        clock.Advance(Minute);
        await cache.SetPropAsync("new", 3, Minute, cancellationToken: Token);
        Assert.NotNull(await Read("old"));
        Assert.Null(await Read("expired"));
        await cache.SetPropAsync("last", 4, Minute, cancellationToken: Token);
        Assert.NotNull(await Read("last"));
        Assert.NotNull(await Read("old"));
        Assert.Null(await Read("new"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Integer_decisions_match_normal_page_writes_and_do_not_survive_replacement(bool compact, bool indent)
    {
        Harness App(bool reuse) => new(o =>
        {
            o.Props.CacheMaxBytes = 1024 * 1024;
            o.Props.ReuseCachedIntegerJson = reuse;
            o.CompactHtmlPageJson = compact;
            o.PreserveBigIntegers = true;
        }, configureServices: s => s.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.WriteIndented = indent;
            o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        }));
        var app = App(true);
        var baseline = App(false);
        foreach (var n in new[] { 42L, 9007199254740992L })
        {
            foreach (var h in new[] { app, baseline })
                await h.Services.GetRequiredService<IInertiaCache>().SetPropAsync("x", new[] { n }, Minute, cancellationToken: Token);
            foreach (var json in new[] { false, true })
            foreach (var preserve in new[] { true, false, true })
            {
                async Task<string> Body(Harness h)
                {
                    var c = h.Context();
                    if (json) c.AsInertia();
                    return await Harness.ExecuteAsync(c, Render("Home", new InertiaProps
                    {
                        ["x"] = Prop(() => new[] { 0L }).Cache("x", Minute),
                        ["y"] = Prop(() => "</script> & é").Cache("y", Minute),
                        ["users"] = Scroll(() => new PagedUsers([new User("one")], 1, true)).Cache("users", Minute),
                    }).PreserveBigIntegers(preserve));
                }
                var actual = await Body(app);
                Assert.Equal(await Body(baseline), actual);
                Assert.Equal(n > 42 && preserve, actual.Contains("$bigint", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public async Task Entry_cap_bounds_concurrent_writes_and_keeps_tag_clears_effective()
    {
        var h = new Harness(o =>
        {
            o.Props.CacheMaxBytes = 8192;
            o.Props.CacheMaxEntries = 8;
        });
        var store = h.Services.GetRequiredService<IInertiaCacheStore>();
        var keys = Enumerable.Range(0, 100).Select(i => new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"key-{i}")).ToArray();
        await Parallel.ForEachAsync(keys, Token, (key, ct) => store.SetAsync(key, [1], new(Minute, ["orders", InertiaCacheTags.Props]), ct));
        var count = 0;
        foreach (var key in keys)
            if (await store.GetAsync(key, Token) is not null) count++;
        Assert.Equal(8, count);
        await store.RemoveByTagAsync("orders", Token);
        foreach (var key in keys) Assert.Null(await store.GetAsync(key, Token));
    }

    // Ten times the cap in unique keys: the cap holds throughout and new keys keep being admitted.
    [Fact]
    public async Task Entry_cap_stays_bounded_under_a_stream_of_unique_keys()
    {
        const int cap = 64;
        var clock = new FakeTimeProvider();
        var h = new Harness(o =>
        {
            o.Props.CacheMaxBytes = 1024 * 1024;
            o.Props.CacheMaxEntries = cap;
        }, clock);
        var store = (MemoryInertiaCacheStore)h.Services.GetRequiredService<IInertiaCacheStore>();
        var admitted = 0;
        for (var i = 0; i < cap * 10; i++)
        {
            var key = new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"unique-{i}");
            await store.SetAsync(key, [1], new(Minute, [InertiaCacheTags.Props]), Token);
            if (store.Get(key) is not null) admitted++;
            if (i % 97 == 0) clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        var live = 0;
        for (var i = 0; i < cap * 10; i++)
            if (store.Get(new(InertiaCacheEntryKind.Prop, $"unique-{i}")) is not null) live++;
        Assert.InRange(live, 1, cap);
        Assert.NotNull(store.Get(new(InertiaCacheEntryKind.Prop, $"unique-{cap * 10 - 1}")));
        Assert.True(admitted > cap * 9, $"{admitted} admitted");
    }

    private sealed class Pool : ArrayPool<byte>
    {
        public int Returned;
        public override byte[] Rent(int minimumLength) => Enumerable.Repeat((byte)7, minimumLength + 5).ToArray();
        public override void Return(byte[] array, bool clearArray = false)
        {
            Assert.False(array.AsSpan().ContainsAnyExcept((byte)0));
            Returned++;
        }
    }

    private sealed class SlowStream(Task release) : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await release.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    [Fact]
    public async Task Leased_decode_returns_the_cleared_buffer_once_when_the_last_write_faults()
    {
        using var buffer = new PooledBufferWriter(128);
        CacheEntry.BeginProp(buffer, null);
        using (var json = new System.Text.Json.Utf8JsonWriter(buffer)) json.WriteStringValue("private");
        var bytes = CacheEntry.EndProp(buffer, null, 0, 100, 200, ["tag", InertiaCacheTags.Props], out _);
        var encoded = new byte[BrotliEncoder.GetMaxCompressedLength(bytes.Length)];
        Assert.True(BrotliEncoder.TryCompress(bytes, encoded, out var length));
        var pool = new Pool();
        using var lease = DecodedCacheLease.DecodeBrotli(encoded.AsSpan(0, length), bytes.Length, pool)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slow = new SlowStream(release.Task);
        var pending = lease.WritePropAsync(slow, 0, Token).AsTask();
        Assert.False(pending.IsCompleted);
        lease.Dispose();
        Assert.Throws<ObjectDisposedException>(() => lease.Copy());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lease.WritePropAsync(slow, 0, Token).AsTask());
        Assert.Equal(0, pool.Returned);
        release.SetException(new IOException("response closed"));
        await Assert.ThrowsAsync<IOException>(() => pending);
        lease.Dispose();
        Assert.Equal(1, pool.Returned);
    }

    [Fact]
    public async Task Leased_decode_clears_after_the_last_async_writer_even_if_another_is_cancelled()
    {
        using var buffer = new PooledBufferWriter(128);
        CacheEntry.BeginProp(buffer, null);
        using (var json = new System.Text.Json.Utf8JsonWriter(buffer)) json.WriteStringValue(new string('x', 125000));
        var bytes = CacheEntry.EndProp(buffer, null, 0, 100, 200, ["tag", InertiaCacheTags.Props], out var prop);
        var encoded = new byte[BrotliEncoder.GetMaxCompressedLength(bytes.Length)];
        Assert.True(BrotliEncoder.TryCompress(bytes, encoded, out var length));
        var pool = new Pool();
        using var lease = DecodedCacheLease.DecodeBrotli(encoded.AsSpan(0, length), bytes.Length, pool)!;
        var copy = lease.Copy();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slow = new SlowStream(release.Task);
        using var other = new SlowStream(release.Task);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Assert.False(await lease.WritePropAsync(slow, 100, Token));
        var one = lease.WritePropAsync(slow, 0, Token).AsTask();
        var two = lease.WritePropAsync(other, 0, timeout.Token).AsTask();
        lease.Dispose();
        await timeout.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => two);
        Assert.Equal(0, pool.Returned);
        release.SetResult();
        Assert.True(await one);
        Assert.Equal(prop.Json.ToArray(), slow.ToArray());
        Assert.Equal(bytes, copy);
        Assert.Equal(1, pool.Returned);
        Assert.Null(DecodedCacheLease.DecodeBrotli([0], 1024, pool));
        Assert.Equal(2, pool.Returned);
        Assert.Null(DecodedCacheLease.DecodeBrotli([0], PooledBufferWriter.MaxPooledLength + 1, pool));
    }

    private sealed class Renderer : HttpMessageHandler
    {
        public int Count;
        public bool FailFirst;
        public Task Pause = Task.CompletedTask;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref Count);
            await Pause.WaitAsync(cancellationToken);
            if (count == 1 && FailFirst) throw new HttpRequestException("renderer unavailable");
            var json = $$"""{"head":[],"body":"<div id=\"app\" data-server-rendered=\"true\">render {{count}}</div>"}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Theory]
    [InlineData(SsrMode.Preferred)]
    [InlineData(SsrMode.Required)]
    public async Task Shared_ssr_recovery_preserves_mode_and_waiter_cancellation(SsrMode mode)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderer = new Renderer { Pause = gate.Task, FailFirst = true };
        var h = new Harness(o =>
        {
            o.Ssr.Mode = mode;
            o.Ssr.Cache.Duration = Minute;
            o.Ssr.Cache.ShareRecovery = true;
        }, configureServices: s => s.AddHttpClient(SsrGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer));
        Task<string> Visit(CancellationToken token)
        {
            var context = h.Context();
            context.RequestAborted = token;
            return Harness.ExecuteAsync(context, Render("Home", new InertiaProps()));
        }
        var owner = Visit(Token);
        using var disconnected = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var waiter = Visit(disconnected.Token);
        var others = Enumerable.Range(0, 20).Select(_ => Visit(Token)).ToArray();
        await disconnected.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        gate.SetResult();
        if (mode == SsrMode.Required) await Assert.ThrowsAsync<InertiaSsrException>(() => owner);
        else Assert.DoesNotContain("data-server-rendered", await owner, StringComparison.Ordinal);
        var responses = await Task.WhenAll(others).WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.All(responses, response => Assert.Contains("render 2", response, StringComparison.Ordinal));
        Assert.Equal(2, renderer.Count);
    }

    [Fact]
    public void Tiny_repeat_filter_tracks_churn_and_distinguishes_second_and_third_visits()
    {
        var clock = new FakeTimeProvider();
        var policy = new RenderAdmission(1024, clock);
        var cache = new Harness().Services.GetRequiredService<InertiaCaching>();
        var a = InertiaCaching.SsrKey(null, "a"u8);
        var b = InertiaCaching.SsrKey("other", "a"u8);
        bool Miss(InertiaCacheKey key)
        {
            Assert.True(policy.Begin(cache, key, out var fill));
            var admitted = policy.Admit(cache, key, fill);
            cache.EndFill(key, fill);
            return admitted;
        }
        Assert.False(Miss(a));
        Assert.True(Miss(a));
        Assert.Equal(0, policy.ThirdVisits);
        // A single fingerprint slot: shifting the hot set displaces the prior observation.
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(Miss(b));
        Assert.True(Miss(b));
        policy.Hit(b);
        policy.Hit(b);
        Assert.Equal(8, policy.FilterBytes);
        Assert.Equal(4, policy.Observations);
        Assert.Equal(1, policy.Evictions);
        Assert.Equal(2, policy.Copies);
        Assert.Equal(2, policy.SecondVisits);
        Assert.Equal(1, policy.ThirdVisits);
    }

    [Fact]
    public async Task Second_touch_only_changes_storage_and_admits_joined_demand()
    {
        var clock = new FakeTimeProvider();
        var renderer = new Renderer();
        var h = new Harness(o =>
        {
            o.Ssr.Mode = SsrMode.Required;
            o.Ssr.Cache.Duration = Minute;
            o.Ssr.Cache.AdmitOnRepeat = c => c.Request.Path != "/normal";
        }, clock, s => s.AddHttpClient(SsrGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer));
        Task<string> Visit(string path, bool bypass = false)
        {
            var result = Render("Home", new InertiaProps());
            return Harness.ExecuteAsync(h.Context(path), bypass ? result.WithoutSsrCache() : result);
        }
        Assert.Equal(await Visit("/normal"), await Visit("/normal"));
        Assert.NotEqual(await Visit("/normal"), await Visit("/normal", true));
        var first = await Visit("/repeat");
        var second = await Visit("/repeat");
        Assert.NotEqual(first, second);
        Assert.Equal(second, await Visit("/repeat"));
        await Visit("/cold");
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.NotEqual(await Visit("/cold"), await Visit("/cold"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        renderer.Pause = gate.Task;
        var owner = Visit("/joined");
        var waiter = Visit("/joined");
        gate.SetResult();
        Assert.Equal(await owner, await waiter);
        Assert.Equal(await owner, await Visit("/joined"));
    }
}
