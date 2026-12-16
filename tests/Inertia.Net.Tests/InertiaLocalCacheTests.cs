using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

/// <summary>Prototype (round 4): the per-instance copy in front of a shared store, kept current through the live backplane.</summary>
public sealed class InertiaLocalCacheTests
{
    private static readonly InertiaCacheKey Key = new(InertiaCacheEntryKind.Prop, "k");

    private static readonly string[] PropTags = [InertiaCacheTags.Props];

    private static byte[] Entry(long freshUntil)
    {
        using var buffer = new PooledBufferWriter();
        CacheEntry.BeginProp(buffer, null);
        buffer.GetSpan(1)[0] = (byte)'1';
        buffer.Advance(1);
        return CacheEntry.EndProp(buffer, null, 0, freshUntil, freshUntil, PropTags, out _);
    }

    [Fact]
    public async Task Peer_invalidations_and_backplane_gaps_retire_fill_and_refresh_claims_before_reuse()
    {
        var token = TestContext.Current.CancellationToken;
        var backplane = new LoopbackBackplane();
        IServiceProvider Instance() => new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaLiveBackplane>(backplane);
            s.AddInertiaLocalCache();
        }).Services;
        var api = Instance().GetRequiredService<IInertiaCache>();
        var peer = Instance().GetRequiredService<InertiaCaching>();
        await peer.Local!.StartAsync(token);
        string[] tags = ["catalog", InertiaCacheTags.Props];
        foreach (var mutation in new[] { "remove", "tag", "gap", "clear", "set" })
        {
            var before = peer.InvalidationStamp(Key, tags);
            Assert.True(peer.TryBeginFill(Key, tags, out var fill));
            Assert.True(peer.TryBeginRefresh(Key, out var claim, tags));
            switch (mutation)
            {
                case "remove": await api.RemovePropAsync("k", token); break;
                case "tag": await api.RemoveByTagAsync("catalog", token); break;
                case "gap": backplane.Gap(); break;
                case "clear": await api.ClearPropsAsync(token); break;
                default: await api.SetPropAsync("k", 2, TimeSpan.FromMinutes(1), cancellationToken: token); break;
            }
            Assert.True(peer.TryBeginFill(Key, tags, out var newer));
            Assert.True(peer.TryBeginRefresh(Key, out var nextClaim, tags));
            peer.EndFill(Key, fill);
            peer.EndRefresh(Key, claim);
            Assert.True(peer.IsRefreshing(Key));
            Assert.False(peer.TryBeginFill(Key, tags, out var joined));
            Assert.Same(newer, joined);
            Assert.False(await peer.SetAsync(Key, Entry(long.MaxValue), TimeSpan.FromMinutes(1), tags, token, before));
            peer.EndFill(Key, newer);
            peer.EndRefresh(Key, nextClaim);
        }
    }

    [Fact]
    public async Task Reading_without_the_writers_tag_cannot_outlive_its_removal()
    {
        var ct = TestContext.Current.CancellationToken;
        var services = new Harness(configureServices: s => s.AddInertiaLocalCache()).Services;
        var api = services.GetRequiredService<IInertiaCache>();
        var reader = services.GetRequiredService<InertiaCaching>();
        var settings = PropCaching.Create("k", TimeSpan.FromMinutes(5), null, null);
        await api.SetPropAsync("k", 1, settings.Duration, tags: ["tenant:7"], cancellationToken: ct);
        Assert.NotNull(await reader.GetPropAsync(settings, ct));
        await api.RemoveByTagAsync("tenant:7", ct);
        Assert.Null(await reader.GetPropAsync(settings, ct));
    }

    [Fact]
    public void Versioned_props_are_misses_to_legacy_readers_but_not_replaceable_as_a_foreign_postgres_format()
    {
        var entry = Entry(long.MaxValue);
        Assert.Equal(1, entry[0]); // 1.13.8 PostgreSQL AddAsync compares only this byte.
        Assert.NotEqual(0, entry[1] & 2); // 1.13.8 reads a signed metadata length when this flag is set.
        Assert.True(BinaryPrimitives.ReadInt32LittleEndian(entry.AsSpan(18)) < 0);
        Assert.True(CacheEntry.TryReadProp(entry, 0, out var current));
        Assert.True(current.Json.Span.SequenceEqual("1"u8));
        Assert.Null(current.Scroll);
        entry[21] = 0;
        Assert.False(CacheEntry.TryReadProp(entry, 0, out _));
        Assert.False(CacheEntry.MatchesTags(Key.Kind, entry, PropTags));
    }

    [Fact]
    public async Task Legacy_props_remain_readable_but_are_not_admitted_without_a_tag_identity()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new DictionaryStore();
        var services = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        }).Services;
        var settings = PropCaching.Create("k", TimeSpan.FromMinutes(5), null, null);
        var legacy = new byte[19];
        legacy[0] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(legacy.AsSpan(2), long.MaxValue);
        BinaryPrimitives.WriteInt64LittleEndian(legacy.AsSpan(10), long.MaxValue);
        legacy[18] = (byte)'7';
        await store.SetAsync(Key, legacy, new(settings.Duration, PropTags), ct);
        var reader = services.GetRequiredService<InertiaCaching>();
        Assert.True((await reader.GetPropAsync(settings, ct))!.Value.Json.Span.SequenceEqual("7"u8));
        Assert.Equal(0, reader.Local!.Count);
    }

    [Fact]
    public async Task A_replacement_changes_the_peer_identity_and_a_lost_removal_is_bounded_by_max_age()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new DictionaryStore();
        var backplane = new LoopbackBackplane();
        var time = new FakeTimeProvider();
        IServiceProvider Instance() => new Harness(timeProvider: time, configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddSingleton<IInertiaLiveBackplane>(backplane);
            s.AddInertiaLocalCache();
        }).Services;
        var api = Instance().GetRequiredService<IInertiaCache>();
        var peer = Instance().GetRequiredService<InertiaCaching>();
        await peer.Local!.StartAsync(ct);
        var duration = TimeSpan.FromMinutes(5);
        var old = PropCaching.Create("k", duration, null, ["old"]);
        await api.SetPropAsync("k", 1, duration, tags: ["old"], cancellationToken: ct);
        Assert.NotNull(await peer.GetPropAsync(old, ct));
        Assert.Equal(1, peer.Local.Count);

        await api.SetPropAsync("k", 2, duration, tags: ["tenant:7", "feed"], cancellationToken: ct);
        Assert.True((await peer.GetPropAsync(old, ct))!.Value.Json.Span.SequenceEqual("2"u8));
        Assert.Equal(0, peer.Local.Count);
        var current = PropCaching.Create("k", duration, null, ["feed", "tenant:7", "feed"]);
        Assert.NotNull(await peer.GetPropAsync(current, ct));
        await api.RemoveByTagAsync("old", ct);
        Assert.Equal(1, peer.Local.Count);
        backplane.DropMessages = true;
        await api.RemoveByTagAsync("tenant:7", ct);
        Assert.NotNull(await peer.GetPropAsync(current, ct));
        time.Advance(peer.Local.MaxAge);
        Assert.Null(await peer.GetPropAsync(current, ct));
    }

    [Fact]
    public void Keeps_fresh_reads_only_and_never_one_read_before_an_invalidation()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 1 << 20, TimeSpan.FromMinutes(1));
        var now = local.Now();
        local.Offer(Key, PropTags, Entry(now + 1000), local.Generation, now);
        Assert.NotNull(local.TryGet(Key, now));
        Assert.Null(local.TryGet(Key, now + 1000)); // stale: the store decides
        local.InvalidateTag(InertiaCacheTags.Props);
        Assert.Null(local.TryGet(Key, now));

        var generation = local.Generation;
        local.InvalidateKey(new InertiaCacheKey(InertiaCacheEntryKind.Prop, "other"));
        local.Offer(Key, PropTags, Entry(now + 1000), generation, now);
        Assert.Null(local.TryGet(Key, now));
    }

    [Fact]
    public async Task A_change_on_one_instance_reaches_the_others_and_a_gap_clears_them()
    {
        var store = new DictionaryStore();
        var backplane = new LoopbackBackplane();
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        IServiceProvider Instance() => new Harness(timeProvider: time, configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddSingleton<IInertiaLiveBackplane>(backplane);
            s.AddInertiaLocalCache();
        }).Services;
        var a = Instance();
        var b = Instance();
        await a.GetRequiredService<InertiaLocalCache>().StartAsync(TestContext.Current.CancellationToken);
        await b.GetRequiredService<InertiaLocalCache>().StartAsync(TestContext.Current.CancellationToken);
        var caching = PropCaching.Create("k", TimeSpan.FromMinutes(5), null, ["t"]);
        var readA = a.GetRequiredService<InertiaCaching>();
        var apiB = b.GetRequiredService<IInertiaCache>();

        await apiB.SetPropAsync("k", 1, TimeSpan.FromMinutes(5), tags: ["t"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("1", System.Text.Encoding.UTF8.GetString((await readA.GetPropAsync(caching, TestContext.Current.CancellationToken))!.Value.Json.Span));
        store.Reads = 0;
        await readA.GetPropAsync(caching, TestContext.Current.CancellationToken);
        Assert.Equal(0, store.Reads); // served by A's copy

        await apiB.SetPropAsync("k", 2, TimeSpan.FromMinutes(5), tags: ["t"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("2", System.Text.Encoding.UTF8.GetString((await readA.GetPropAsync(caching, TestContext.Current.CancellationToken))!.Value.Json.Span));

        await apiB.RemoveByTagAsync("t", TestContext.Current.CancellationToken);
        Assert.Null(await readA.GetPropAsync(caching, TestContext.Current.CancellationToken));

        await apiB.SetPropAsync("k", 3, TimeSpan.FromMinutes(5), tags: ["t"], cancellationToken: TestContext.Current.CancellationToken);
        await readA.GetPropAsync(caching, TestContext.Current.CancellationToken);
        Assert.Equal(1, a.GetRequiredService<InertiaLocalCache>().Count);
        backplane.Gap();
        Assert.Equal(0, a.GetRequiredService<InertiaLocalCache>().Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Clearing_one_kind_preserves_the_other_locally_and_on_peers(bool clearProps)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new DictionaryStore();
        var backplane = new LoopbackBackplane();
        var time = new FakeTimeProvider();
        IServiceProvider Instance() => new Harness(timeProvider: time, configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddSingleton<IInertiaLiveBackplane>(backplane);
            s.AddInertiaLocalCache();
        }).Services;
        var caller = Instance();
        var peer = Instance();
        await peer.GetRequiredService<InertiaLocalCache>().StartAsync(ct);
        var api = caller.GetRequiredService<IInertiaCache>();
        var prop = PropCaching.Create("k", TimeSpan.FromMinutes(5), null, null);
        await api.SetPropAsync("k", 42, prop.Duration, cancellationToken: ct);
        var render = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "k");
        var until = time.GetUtcNow().Add(prop.Duration).ToUnixTimeMilliseconds();
        await store.SetAsync(render, CacheEntry.CreateRender("[]"u8, "body"u8, until, until, out _),
            new InertiaCacheEntryOptions(prop.Duration, InertiaCaching.SsrTags), ct);
        var readers = new[] { caller.GetRequiredService<InertiaCaching>(), peer.GetRequiredService<InertiaCaching>() };
        foreach (var reader in readers)
        {
            Assert.NotNull(await reader.GetPropAsync(prop, ct));
            Assert.NotNull(await reader.GetRenderAsync(render, ct));
        }

        if (clearProps) await api.ClearPropsAsync(ct);
        else await api.ClearSsrAsync(ct);
        store.Reads = 0;
        foreach (var reader in readers)
        {
            Assert.Equal(1, reader.Local!.Count);
            if (clearProps) Assert.NotNull(await reader.GetRenderAsync(render, ct));
            else Assert.NotNull(await reader.GetPropAsync(prop, ct));
        }
        Assert.Equal(0, store.Reads);
        foreach (var reader in readers)
        {
            if (clearProps) Assert.Null(await reader.GetPropAsync(prop, ct));
            else Assert.Null(await reader.GetRenderAsync(render, ct));
        }
        Assert.Equal(2, store.Reads);
        backplane.Gap();
        Assert.Equal(0, peer.GetRequiredService<InertiaLocalCache>().Count);
    }

    [Fact]
    public void A_late_read_cannot_displace_a_new_entry_or_charge_its_bytes()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 1024, TimeSpan.FromSeconds(1));
        var first = Entry(5000);
        var replacement = first.Concat(new byte[7]).ToArray();
        var oldGeneration = local.Generation;
        local.Offer(Key, PropTags, first, oldGeneration, 0);
        local.InvalidateTag("other");
        local.Offer(Key, PropTags, replacement, local.Generation, 0);
        for (var i = 0; i < 100; i++) local.Offer(Key, PropTags, first, oldGeneration, 0);
        Assert.Same(replacement, local.TryGet(Key, 999));
        Assert.Null(local.TryGet(Key, 1000));
        Assert.Equal(InertiaLocalCache.Cost(Key, replacement.Length), local.Bytes);
        local.InvalidateKey(Key);
        Assert.Equal(0, local.Bytes);
        local.Offer(Key, PropTags, replacement, oldGeneration, 0);
        Assert.Null(local.TryGet(Key, 0));
    }

    [Fact]
    public void Admission_copies_eligible_slices_and_respects_size_and_freshness_boundaries()
    {
        var entry = Entry(100);
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 16 * entry.Length, TimeSpan.FromMinutes(1));
        var reply = new byte[entry.Length + 2];
        entry.CopyTo(reply, 1);
        local.Offer(Key, PropTags, reply.AsMemory(1, 17), 0, 0);
        local.Offer(Key, PropTags, reply.AsMemory(1, entry.Length + 1), 0, 0);
        local.Offer(Key, PropTags, reply.AsMemory(1, entry.Length), 0, 100);
        Assert.Equal(0, local.Bytes);
        local.Offer(Key, PropTags, reply.AsMemory(1, entry.Length), 0, 99);
        Array.Clear(reply);
        Assert.Equal(entry, local.TryGet(Key, 99));
        Assert.Equal(InertiaLocalCache.Cost(Key, entry.Length), local.Bytes);
        Assert.Null(local.TryGet(Key, 100));
    }

    [Fact]
    public async Task Concurrent_writes_evictions_and_invalidations_account_for_exactly_the_survivors()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 1024, TimeSpan.FromMinutes(1));
        var keys = Enumerable.Range(0, 80).Select(i => new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"k{i}")).ToArray();
        var small = Entry(5000);
        var large = small.Concat(new byte[42]).ToArray();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            var ownKey = new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"worker{worker}");
            for (var i = 0; i < 1000; i++)
            {
                var key = keys[(i + worker) % keys.Length];
                if (i % 97 == 0)
                {
                    var stale = local.Generation;
                    local.InvalidateKey(ownKey);
                    local.Offer(ownKey, PropTags, large, stale, 0);
                    Assert.Null(local.TryGet(ownKey, 0));
                }
                else if (i % 73 == 0) local.Clear();
                else if (i % 31 == 0) local.InvalidateTag(InertiaCacheTags.Props);
                else if (i % 11 == 0) local.Drop(key);
                else if (i % 7 == 0) local.InvalidateKey(key);
                else local.Offer(key, PropTags, worker % 2 == 0 ? small : large, local.Generation, 0);
            }
        }, TestContext.Current.CancellationToken)));
        Assert.Equal(keys.Sum(key => local.TryGet(key, 0) is { } value ? InertiaLocalCache.Cost(key, value.Length) : 0), local.Bytes);
        Assert.InRange(local.Bytes, 0, local.MaxBytes);
        local.Clear();
        Assert.Equal(0, local.Bytes);
        Assert.Equal(0, local.Count);
    }

    [Fact]
    public void Many_tiny_values_stay_within_the_budget_because_each_entry_is_charged_its_overhead()
    {
        const long maxBytes = 100_000;
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), maxBytes, TimeSpan.FromMinutes(1));
        var value = Entry(1_000_000);
        for (var i = 0; i < 5000; i++)
            local.Offer(new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"k{i:0000}"), PropTags, value, local.Generation, 0);

        var cost = InertiaLocalCache.Cost(new InertiaCacheKey(InertiaCacheEntryKind.Prop, "k0000"), value.Length);
        Assert.True(local.Bytes <= maxBytes);
        Assert.InRange(local.Count, (maxBytes - maxBytes / 64) / cost - 2, maxBytes / cost);
        Assert.Equal(local.Count * cost, local.Bytes);
    }

    [Fact]
    public void Trimming_stops_just_under_the_budget_not_at_ninety_percent()
    {
        const long maxBytes = 64_000;
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), maxBytes, TimeSpan.FromMinutes(1));
        var value = Entry(1_000_000);
        var floor = long.MaxValue;
        for (var i = 0; i < 2000; i++)
        {
            var before = local.Bytes;
            local.Offer(new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"k{i:0000}"), PropTags, value, local.Generation, 0);
            if (local.Bytes < before) floor = Math.Min(floor, local.Bytes); // an offer that trimmed
        }

        Assert.NotEqual(long.MaxValue, floor);
        Assert.InRange(floor, maxBytes - maxBytes / 64 - 400, maxBytes - maxBytes / 64);
    }

    [Fact]
    public async Task Disposing_the_provider_synchronously_does_not_throw_with_or_without_a_live_subscription()
    {
        var ct = TestContext.Current.CancellationToken;
        using (var idle = new ServiceCollection().AddInertiaLocalCache().BuildServiceProvider())
        {
            _ = idle.GetRequiredService<InertiaLocalCache>();
        } // synchronous Dispose

        using var provider = new ServiceCollection().AddSingleton<IInertiaLiveBackplane>(new LoopbackBackplane()).AddInertiaLocalCache().BuildServiceProvider();
        using var local = provider.GetRequiredService<InertiaLocalCache>();
        await local.StartAsync(ct);
        provider.Dispose();
        local.Dispose(); // idempotent; the using declarations dispose both again
        Assert.IsAssignableFrom<IDisposable>(local);
    }

    [Fact]
    public async Task The_cache_ignores_ordinary_events_without_changing_relay_delivery()
    {
        var backplane = new LoopbackBackplane();
        var local = new InertiaLocalCache(new ServiceCollection().AddSingleton<IInertiaLiveBackplane>(backplane).BuildServiceProvider(),
            new FakeTimeProvider(), 1024, TimeSpan.FromMinutes(1));
        await local.StartAsync(TestContext.Current.CancellationToken);
        var channel = LiveChannel.Public("feed");
        var payload = JsonElement.Parse("""{"__inertia":{"event":"changed"},"tag":"t"}""");
        var data = LiveWire.Write(new LiveMessage(new LiveEvent("changed", channel), payload), reference: 1);
        local.Offer(Key, PropTags, Entry(100), 0, 0);
        await backplane.PublishAsync(channel, data, TestContext.Current.CancellationToken);
        Assert.Equal(0, local.Generation);
        Assert.True(LiveWire.TryRead(data, out var message, out _, out var reference));
        Assert.Equal(1, reference);
        Assert.Equal("changed", message.Event);
        Assert.False(LiveWire.TryRead(data, out _, out _, out _, out var error, InertiaLocalCache.Event));
        Assert.Null(error);
        Assert.False(LiveWire.TryRead("{"u8, out _, out _, out _, out error, InertiaLocalCache.Event));
        Assert.NotNull(error);
        await local.PublishAsync(null, InertiaCacheTags.Props, TestContext.Current.CancellationToken);
        Assert.Equal(1, local.Generation);
        Assert.Null(local.TryGet(Key, 0));
        await local.DisposeAsync();
    }

    [Theory]
    [InlineData("key")]
    [InlineData("tag")]
    [InlineData("clear")]
    [InlineData("set")]
    public async Task Reads_during_a_store_mutation_cannot_leave_an_old_local_copy(string mutation)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new DictionaryStore();
        var services = new Harness(configureServices: s =>
        {
            s.AddSingleton<IInertiaCacheStore>(store);
            s.AddInertiaLocalCache();
        }).Services;
        var api = services.GetRequiredService<IInertiaCache>();
        var reader = services.GetRequiredService<InertiaCaching>();
        var settings = PropCaching.Create("k", TimeSpan.FromMinutes(1), null, ["t"]);
        await api.SetPropAsync("k", 1, settings.Duration, tags: ["t"], cancellationToken: ct);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BeforeWrite = gate.Task;
        var pending = mutation switch
        {
            "key" => api.RemovePropAsync("k", ct),
            "tag" => api.RemoveByTagAsync("t", ct),
            "clear" => api.ClearPropsAsync(ct),
            _ => api.SetPropAsync("k", 2, settings.Duration, tags: ["t"], cancellationToken: ct),
        };
        try
        {
            Assert.False(pending.IsCompleted);
            var old = await reader.GetPropAsync(settings, ct);
            Assert.True(old!.Value.Json.Span.SequenceEqual("1"u8));
            Assert.Equal(1, services.GetRequiredService<InertiaLocalCache>().Count);
        }
        finally
        {
            gate.SetResult();
            await pending;
        }

        var next = await reader.GetPropAsync(settings, ct);
        if (mutation == "set") Assert.True(next!.Value.Json.Span.SequenceEqual("2"u8));
        else Assert.Null(next);
    }

    private sealed class DictionaryStore : IInertiaCacheStore
    {
        private readonly ConcurrentDictionary<InertiaCacheKey, (byte[] Value, IReadOnlyList<string> Tags)> _entries = new();

        public int Reads;
        public Task BeforeWrite { get; set; } = Task.CompletedTask;

        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            return new(_entries.TryGetValue(key, out var entry) ? entry.Value : null);
        }

        public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            await BeforeWrite.WaitAsync(cancellationToken);
            _entries[key] = (value, options.Tags);
        }

        public async ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            await BeforeWrite.WaitAsync(cancellationToken);
            _entries.TryRemove(key, out _);
        }

        public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            await BeforeWrite.WaitAsync(cancellationToken);
            foreach (var pair in _entries)
            {
                if (pair.Value.Tags.Contains(tag)) _entries.TryRemove(pair);
            }

        }
    }

    private sealed class LoopbackBackplane : IInertiaLiveBackplane
    {
        private readonly List<(Func<ReadOnlyMemory<byte>, ValueTask> Deliver, Action Missed)> _subscribers = [];

        public int? MaxMessageBytes => null;
        public bool DropMessages { get; set; }

        public async ValueTask PublishAsync(LiveChannel channel, ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
        {
            if (!DropMessages)
                foreach (var (deliver, _) in _subscribers) await deliver(message);
        }

        public ValueTask<IAsyncDisposable> SubscribeAsync(Func<ReadOnlyMemory<byte>, ValueTask> deliver, Action missed, CancellationToken cancellationToken = default)
        {
            _subscribers.Add((deliver, missed));
            return new(new Nothing());
        }

        public void Gap()
        {
            foreach (var (_, missed) in _subscribers) missed();
        }

        private sealed class Nothing : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => default;
        }
    }
}
