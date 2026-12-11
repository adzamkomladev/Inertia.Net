using System.Buffers.Binary;
using System.Collections.Concurrent;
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

    private sealed class DictionaryStore : IInertiaCacheStore
    {
        private readonly ConcurrentDictionary<InertiaCacheKey, (byte[] Value, IReadOnlyList<string> Tags)> _entries = new();

        public int Reads;

        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            return new(_entries.TryGetValue(key, out var entry) ? entry.Value : null);
        }

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            _entries[key] = (value, options.Tags);
            return default;
        }

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            _entries.TryRemove(key, out _);
            return default;
        }

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            foreach (var pair in _entries)
            {
                if (pair.Value.Tags.Contains(tag)) _entries.TryRemove(pair);
            }

            return default;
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
