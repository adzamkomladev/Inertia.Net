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

    private static byte[] Entry(long freshUntil, byte value = (byte)'1')
    {
        var entry = new byte[19];
        entry[0] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(2), freshUntil);
        BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(10), freshUntil);
        entry[18] = value;
        return entry;
    }

    [Fact]
    public void Keeps_fresh_reads_only_and_never_one_read_before_an_invalidation()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 1 << 20, TimeSpan.FromMinutes(1));
        var now = local.Now();
        local.Offer(Key, ["t", InertiaCacheTags.Props], Entry(now + 1000), local.Generation, now);
        Assert.NotNull(local.TryGet(Key, now));
        Assert.Null(local.TryGet(Key, now + 1000)); // stale: the store decides
        local.InvalidateTag("t");
        Assert.Null(local.TryGet(Key, now));

        var generation = local.Generation;
        local.InvalidateKey(new InertiaCacheKey(InertiaCacheEntryKind.Prop, "other"));
        local.Offer(Key, ["t"], Entry(now + 1000), generation, now);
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

    [Fact]
    public void A_late_read_cannot_displace_a_new_entry_or_charge_its_bytes()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 1024, TimeSpan.FromSeconds(1));
        var first = Entry(5000);
        var replacement = first.Concat(new byte[7]).ToArray();
        var oldGeneration = local.Generation;
        local.Offer(Key, ["t"], first, oldGeneration, 0);
        local.InvalidateTag("other");
        local.Offer(Key, ["t"], replacement, local.Generation, 0);
        for (var i = 0; i < 100; i++) local.Offer(Key, ["t"], first, oldGeneration, 0);
        Assert.Same(replacement, local.TryGet(Key, 999));
        Assert.Null(local.TryGet(Key, 1000));
        Assert.Equal(InertiaLocalCache.Cost(Key, replacement.Length), local.Bytes);
        local.InvalidateKey(Key);
        Assert.Equal(0, local.Bytes);
        local.Offer(Key, ["t"], replacement, oldGeneration, 0);
        Assert.Null(local.TryGet(Key, 0));
    }

    [Fact]
    public void Admission_copies_eligible_slices_and_respects_size_and_freshness_boundaries()
    {
        var local = new InertiaLocalCache(new ServiceCollection().BuildServiceProvider(), new FakeTimeProvider(), 16 * 19, TimeSpan.FromMinutes(1));
        var reply = new byte[21];
        Entry(100).CopyTo(reply, 1);
        local.Offer(Key, [], reply.AsMemory(1, 17), 0, 0);
        local.Offer(Key, [], reply.AsMemory(1, 20), 0, 0);
        local.Offer(Key, [], reply.AsMemory(1, 19), 0, 100);
        Assert.Equal(0, local.Bytes);
        local.Offer(Key, [], reply.AsMemory(1, 19), 0, 99);
        Array.Clear(reply);
        Assert.Equal(Entry(100), local.TryGet(Key, 99));
        Assert.Equal(InertiaLocalCache.Cost(Key, 19), local.Bytes);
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
                    local.Offer(ownKey, ["t"], large, stale, 0);
                    Assert.Null(local.TryGet(ownKey, 0));
                }
                else if (i % 73 == 0) local.Clear();
                else if (i % 31 == 0) local.InvalidateTag("t");
                else if (i % 11 == 0) local.Drop(key);
                else if (i % 7 == 0) local.InvalidateKey(key);
                else local.Offer(key, ["t"], worker % 2 == 0 ? small : large, local.Generation, 0);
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
            local.Offer(new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"k{i:0000}"), [], value, local.Generation, 0);

        var cost = InertiaLocalCache.Cost(new InertiaCacheKey(InertiaCacheEntryKind.Prop, "k0000"), value.Length);
        Assert.True(local.Bytes <= maxBytes);
        Assert.InRange(local.Count, (maxBytes - maxBytes / 64) / cost - 2, maxBytes / cost); // not the 500 000 / 19 the values alone would allow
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
            local.Offer(new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"k{i:0000}"), [], value, local.Generation, 0);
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
        local.Offer(Key, ["t"], Entry(100), 0, 0);
        await backplane.PublishAsync(channel, data, TestContext.Current.CancellationToken);
        Assert.Equal(0, local.Generation);
        Assert.True(LiveWire.TryRead(data, out var message, out _, out var reference));
        Assert.Equal(1, reference);
        Assert.Equal("changed", message.Event);
        Assert.False(LiveWire.TryRead(data, out _, out _, out _, out var error, InertiaLocalCache.Event));
        Assert.Null(error);
        Assert.False(LiveWire.TryRead("{"u8, out _, out _, out _, out error, InertiaLocalCache.Event));
        Assert.NotNull(error);
        await local.PublishAsync(null, "t", TestContext.Current.CancellationToken);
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

        public async ValueTask PublishAsync(LiveChannel channel, ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
        {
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
