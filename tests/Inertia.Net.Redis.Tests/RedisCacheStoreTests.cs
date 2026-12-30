using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using StackExchange.Redis.Profiling;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Redis.Tests;

/// <summary>
/// The Redis store against a real server: set <c>REDIS_URL</c> (e.g. <c>localhost:6379</c>); without it the tests are skipped.
/// Each test uses a key prefix of its own.
/// </summary>
public sealed class RedisCacheStoreTests
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("REDIS_URL");
    private readonly string _prefix = "inertia-test:" + Guid.NewGuid().ToString("N") + ":";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServiceProvider App(string? configuration = null, string? prefix = null, Action<InertiaRedisCacheOptions>? configure = null)
    {
        Assert.SkipWhen(configuration is null && Url is null, "REDIS_URL is not set");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment());
        services.AddInertia();
        services.AddInertiaRedisCache(o =>
        {
            o.Configuration = configuration ?? Url;
            o.KeyPrefix = prefix ?? _prefix;
            configure?.Invoke(o);
        });
        return services.BuildServiceProvider();
    }

    private static IInertiaCacheStore Store(IServiceProvider app) => app.GetRequiredService<IInertiaCacheStore>();

    private static InertiaCacheKey Key(string key) => new(InertiaCacheEntryKind.Prop, key);

    private static InertiaCacheEntryOptions Entry(TimeSpan? ttl = null, params string[] tags) => new(ttl ?? TimeSpan.FromMinutes(1), tags);

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task Read_budgets_are_applied_before_decoding_without_deleting_shared_entries(int? compression)
    {
        await using var writer = App(configure: o => o.CompressionThreshold = compression);
        await using var reader = App(configure: o =>
        {
            o.MaxPropReadBytes = 256;
            o.MaxSsrReadBytes = 512;
        });
        var store = Assert.IsType<RedisInertiaCacheStore>(Store(reader));
        var prop = Key("large");
        var small = Key("allowed");
        var render = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "html");
        await Store(writer).SetAsync(prop, new byte[512], Entry(), Ct);
        await Store(writer).SetAsync(small, new byte[256], Entry(), Ct);
        await Store(writer).SetAsync(render, new byte[512], Entry(), Ct);
        Assert.Null(await store.GetAsync(prop, Ct));
        var batch = await store.GetManyAsync([prop, small], Ct);
        Assert.Null(batch[0]);
        Assert.Equal(256, batch[1]?.Length);
        var limited = await store.ReadLimitedAsync([prop, small], [1024, 128], Ct);
        Assert.All(limited.Values, value => Assert.Null(value));
        Assert.Equal(512, (await store.ReadRenderAsync(render, false, Ct)).Entry?.Length);
        await Store(writer).SetAsync(render, new byte[513], Entry(), Ct);
        Assert.Null((await store.ReadRenderAsync(render, false, Ct)).Entry);
        Assert.Null((await store.ReadRenderAsync(render, true, Ct)).Entry);
        Assert.Equal(513, (await Store(writer).GetAsync(render, Ct))?.Length);
        Assert.Equal(512, (await Store(writer).GetAsync(prop, Ct))?.Length);
    }

    [Fact]
    public async Task Recipe_limits_leave_larger_entries_available_to_other_readers()
    {
        await using var app = App();
        var store = Store(app);
        var limited = Assert.IsAssignableFrom<ILimitedPropReads>(store);
        var key = Key("large");
        var value = new byte[100_000];
        await store.SetAsync(key, value, Entry(), Ct);
        Assert.Null((await limited.ReadLimitedAsync([key], [128], Ct)).Values[0]);
        Assert.Equal(value, (await limited.ReadLimitedAsync([key], [value.Length], Ct)).Values[0]!.Value.ToArray());
        Assert.Equal(value, await store.GetAsync(key, Ct));
    }

    [Fact]
    public async Task Indexed_kind_clears_drain_batches_without_scanning_and_reject_pending_fills()
    {
        Assert.SkipWhen(Url is null, "REDIS_URL is not set");
        await using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var profile = new ProfilingSession();
        redis.RegisterProfiler(() => profile);
        using var services = new ServiceCollection().AddSingleton<IConnectionMultiplexer>(redis).BuildServiceProvider();
        using var store = new RedisInertiaCacheStore(Microsoft.Extensions.Options.Options.Create(
            new InertiaRedisCacheOptions { KeyPrefix = _prefix, IndexKindTags = true }), services);
        await using var peer = App(configure: o => o.IndexKindTags = true);
        var pending = await store.ObserveAsync(Key("pending"), Ct);
        var ssr = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "render");
        await store.SetAsync(ssr, [1], Entry(tags: "shared"), Ct);
        var keys = Enumerable.Range(0, 257).Select(i => Key($"prop-{i}")).ToArray();
        await Task.WhenAll(keys.Select(key => store.SetAsync(key, [2], Entry(tags: "shared"), Ct).AsTask()));
        Assert.True(await store.AddAsync(Key("plain"), [3], Entry(), Ct));
        await store.RemoveByTagAsync(InertiaCacheTags.Props, Ct);
        Assert.False(await store.TryPublishAsync(Key("pending"), [4], Entry(), pending, null, Ct));
        foreach (var key in keys) Assert.Null(await Store(peer).GetAsync(key, Ct));
        Assert.Null(await Store(peer).GetAsync(Key("plain"), Ct));
        Assert.Equal([1], await Store(peer).GetAsync(ssr, Ct));
        await store.RemoveByTagAsync(InertiaCacheTags.Ssr, Ct);
        Assert.Null(await Store(peer).GetAsync(ssr, Ct));
        Assert.DoesNotContain(profile.FinishProfiling(), command => command.Command is "SCAN" or "KEYS");
    }

    [Fact]
    public async Task Disposing_the_host_closes_the_owned_connection()
    {
        var app = App();
        var store = Store(app);
        await store.GetAsync(Key("lifecycle"), Ct);
        await app.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await store.GetAsync(Key("lifecycle"), Ct));
    }

    [Fact]
    public async Task Disposing_the_host_preserves_a_borrowed_connection()
    {
        Assert.SkipWhen(Url is null, "REDIS_URL is not set");
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var services = new ServiceCollection();
        services.AddSingleton<IConnectionMultiplexer>(redis);
        services.AddInertiaRedisCache();
        await using (var app = services.BuildServiceProvider())
        {
            await Store(app).GetAsync(Key("lifecycle"), Ct);
        }

        await redis.GetDatabase().PingAsync();
    }

    // The prefix is kept as prebuilt bytes in front of each key: the stored key names stay exactly the strings they were,
    // with a non-ASCII prefix and key, and the scripts still find the member after the prefix.
    [Fact]
    public async Task Entries_keep_their_key_names_with_non_ascii_prefixes_and_keys()
    {
        var prefix = "inertia-test:é" + Guid.NewGuid().ToString("N") + ":";
        await using var app = App(prefix: prefix);
        var store = (RedisInertiaCacheStore)Store(app);
        var prop = Key("über/€");
        var ssr = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "ページ");
        await store.SetAsync(prop, [1], Entry(tags: "t"), Ct);
        Assert.True(await store.AddAsync(ssr, [2], Entry(), Ct));

        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var db = redis.GetDatabase();
        Assert.True(await db.KeyExistsAsync(prefix + "v2:inertia:prop:über/€"));
        Assert.True(await db.KeyExistsAsync(prefix + "v2:inertia:ssr:ページ"));
        Assert.True(await db.KeyExistsAsync(prefix + "v2:tags:inertia:prop:über/€"));
        Assert.True(await db.SetContainsAsync(prefix + "v2:tag:t", "inertia:prop:über/€"));

        await store.RemoveByTagAsync("t", Ct);
        Assert.Null(await store.GetAsync(prop, Ct));
        Assert.False(await db.KeyExistsAsync(prefix + "v2:tags:inertia:prop:über/€"));
        await store.RemoveAsync(ssr, Ct);
        Assert.False(await db.KeyExistsAsync(prefix + "v2:inertia:ssr:ページ"));
    }

    [Fact]
    public void A_cap_below_one_is_rejected()
    {
        var services = new ServiceCollection().AddInertiaRedisCache(o => { o.Configuration = "localhost:1"; o.MaxSsrEntries = 0; }).BuildServiceProvider();
        Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => services.GetRequiredService<IInertiaCacheStore>());
    }

    // Each query string makes its own SSR render: the cap keeps the renders closest to expiring from piling up, and leaves props alone.
    [Fact]
    public async Task Ssr_entries_past_the_cap_are_removed_closest_to_expiring_first()
    {
        await using var app = App(configure: o => o.MaxSsrEntries = 3);
        var store = Store(app);
        // Long, staggered TTLs: the test measures eviction, never natural expiry.
        await store.SetAsync(Key("prop"), [1], Entry(TimeSpan.FromMinutes(10)), Ct);
        await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "tagged"), [1], Entry(TimeSpan.FromSeconds(30), "t"), Ct);
        for (var i = 0; i < 6; i++)
            await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "page" + i), [1], Entry(TimeSpan.FromMinutes(i + 1)), Ct);

        Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "tagged"), Ct));
        for (var i = 0; i < 6; i++)
            Assert.Equal(i >= 3, await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "page" + i), Ct) is not null);
        Assert.NotNull(await store.GetAsync(Key("prop"), Ct));

        var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        await using (redis)
        {
            var db = redis.GetDatabase();
            Assert.Equal(3, await db.SortedSetLengthAsync(_prefix + "v2:ssr-index"));

            // At the cap, a render closer to expiring than every other one is the one dropped: nothing is stored.
            await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "short"), [1], Entry(TimeSpan.FromSeconds(40)), Ct);
            Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "short"), Ct));
            Assert.Equal(3, await db.SortedSetLengthAsync(_prefix + "v2:ssr-index"));
            Assert.False(await db.SetContainsAsync(_prefix + "v2:tag:t", "inertia:ssr:tagged")); // its tag membership went with it
            await store.RemoveByTagAsync(InertiaCacheTags.Ssr, Ct);
            Assert.False(await db.KeyExistsAsync(_prefix + "v2:ssr-index"));
        }
    }

    [Fact]
    public async Task Values_are_stored_replaced_removed_and_expire()
    {
        await using var app = App();
        var store = Store(app);
        Assert.Equal("RedisInertiaCacheStore", store.GetType().Name);

        Assert.Null(await store.GetAsync(Key("a"), Ct));
        await store.SetAsync(Key("a"), [1, 2], Entry(), Ct);
        await store.SetAsync(Key("a"), [3], Entry(), Ct);
        Assert.Equal([3], await store.GetAsync(Key("a"), Ct));
        await store.RemoveAsync(Key("a"), Ct);
        Assert.Null(await store.GetAsync(Key("a"), Ct));

        await store.SetAsync(Key("short"), [1], Entry(TimeSpan.FromMilliseconds(100)), Ct);
        await store.SetAsync(Key("none"), [1], Entry(TimeSpan.Zero), Ct);
        Assert.Null(await store.GetAsync(Key("none"), Ct));
        await Task.Delay(300, Ct);
        Assert.Null(await store.GetAsync(Key("short"), Ct));
    }

    [Fact]
    public async Task Tags_remove_their_entries_and_a_replaced_entry_leaves_its_old_tags()
    {
        await using var app = App();
        var store = Store(app);
        await store.SetAsync(Key("a"), [1], Entry(null, "user:1", InertiaCacheTags.Props), Ct);
        await store.SetAsync(Key("b"), [2], Entry(null, "user:2", InertiaCacheTags.Props), Ct);
        await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "h"), [3], Entry(null, InertiaCacheTags.Ssr), Ct);
        await store.SetAsync(Key("a"), [4], Entry(null, "user:3"), Ct); // no longer tagged user:1

        await store.RemoveByTagAsync("user:1", Ct);
        Assert.Equal([4], await store.GetAsync(Key("a"), Ct));

        // A kind tag is implied by the key: clearing props removes every prop entry, tagged with it or not, and leaves SSR renders.
        await store.RemoveByTagAsync(InertiaCacheTags.Props, Ct);
        Assert.Null(await store.GetAsync(Key("a"), Ct));
        Assert.Null(await store.GetAsync(Key("b"), Ct));
        Assert.Equal([3], await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "h"), Ct));

        await store.RemoveByTagAsync("user:3", Ct);
        await store.RemoveByTagAsync(InertiaCacheTags.Ssr, Ct);
        Assert.Null(await store.GetAsync(Key("a"), Ct));
        Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "h"), Ct));

        // Nothing is left behind: entries, tag indexes and tag sets are all gone.
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        Assert.Empty(redis.GetServers()[0].Keys(pattern: _prefix + "*"));
    }

    [Fact]
    public async Task Removing_a_former_tag_after_expiry_leaves_the_retagged_entry()
    {
        await using var app = App();
        var store = Store(app);
        // The sibling keeps the "old" tag set alive after the short entry and its index expire.
        await store.SetAsync(Key("sibling"), [9], Entry(TimeSpan.FromMinutes(1), "old"), Ct);
        await store.SetAsync(Key("k"), [1], Entry(TimeSpan.FromMilliseconds(100), "old"), Ct);
        await Task.Delay(300, Ct);
        Assert.Null(await store.GetAsync(Key("k"), Ct));

        await store.SetAsync(Key("k"), [2], Entry(TimeSpan.FromMinutes(1), "new"), Ct);
        await store.RemoveByTagAsync("old", Ct);
        Assert.Equal([2], await store.GetAsync(Key("k"), Ct));
        Assert.Null(await store.GetAsync(Key("sibling"), Ct));

        await store.RemoveByTagAsync("new", Ct);
        Assert.Null(await store.GetAsync(Key("k"), Ct));
    }

    [Fact]
    public async Task Removing_a_tag_with_more_entries_than_one_batch_removes_them_all()
    {
        await using var app = App();
        var store = Store(app);
        for (var i = 0; i < 600; i++)
        {
            await store.SetAsync(Key($"k{i}"), [1], Entry(null, "bulk"), Ct);
        }

        await store.RemoveByTagAsync("bulk", Ct);
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        Assert.Empty(redis.GetServers()[0].Keys(pattern: _prefix + "*"));
    }

    [Fact]
    public async Task Repeated_tags_are_indexed_once_and_a_single_tag_needs_no_deduplication()
    {
        await using var app = App();
        var store = Store(app);
        await store.SetAsync(Key("one"), [1], Entry(null, InertiaCacheTags.Props), Ct);
        await store.SetAsync(Key("many"), [2], Entry(null, "user:1", "user:1", InertiaCacheTags.Props), Ct);

        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var db = redis.GetDatabase();
        Assert.False(await db.KeyExistsAsync(_prefix + "v2:tags:" + Key("one"))); // the kind tag is not stored
        Assert.Equal(1, await db.SetLengthAsync(_prefix + "v2:tags:" + Key("many")));

        await store.RemoveByTagAsync("user:1", Ct);
        Assert.Null(await store.GetAsync(Key("many"), Ct));
        Assert.Equal([1], await store.GetAsync(Key("one"), Ct));
    }

    [Fact]
    public async Task Tag_sets_shed_the_members_of_expired_entries_as_new_entries_are_written()
    {
        const int Expired = 1000;
        await using var app = App();
        var store = Store(app);
        await store.SetAsync(Key("live"), [1], Entry(null, "t"), Ct); // keeps the tag set alive
        for (var i = 0; i < Expired; i++)
        {
            await store.SetAsync(Key($"k{i}"), [1], Entry(TimeSpan.FromMilliseconds(200), "t"), Ct);
        }

        await Task.Delay(500, Ct);
        await store.SetAsync(Key("live"), [1], Entry(null, "other"), Ct); // a set without the tag leaves it alone
        for (var i = 0; i < Expired; i++)
        {
            await store.SetAsync(Key("live"), [1], Entry(null, "t"), Ct);
        }

        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var members = await redis.GetDatabase().SetMembersAsync(_prefix + "v2:tag:t");
        Assert.InRange(members.Length, 1, Expired / 10);
        Assert.Contains(members, m => m == Key("live").ToString());

        // The live entry is still invalidated by its tag.
        await store.RemoveByTagAsync("t", Ct);
        Assert.Null(await store.GetAsync(Key("live"), Ct));
    }

    [Fact]
    public async Task A_set_racing_a_tag_removal_is_either_removed_or_kept_whole()
    {
        await using var app = App();
        var store = Store(app);
        for (var round = 0; round < 50; round++)
        {
            await store.SetAsync(Key("race"), [1], Entry(null, "t"), Ct);
            await Task.WhenAll(store.RemoveByTagAsync("t", Ct).AsTask(), store.SetAsync(Key("race"), [2], Entry(null, "t"), Ct).AsTask());
            var value = await store.GetAsync(Key("race"), Ct);
            if (value is not null)
            {
                // Kept: it is still tagged, so the next removal finds it.
                Assert.Equal([2], value);
                await store.RemoveByTagAsync("t", Ct);
                Assert.Null(await store.GetAsync(Key("race"), Ct));
            }
        }
    }

    [Fact]
    public async Task Key_prefixes_keep_apps_apart()
    {
        await using var one = App();
        await using var two = App(prefix: _prefix + "other:");
        await Store(one).SetAsync(Key("a"), [1], Entry(null, "t"), Ct);
        Assert.Null(await Store(two).GetAsync(Key("a"), Ct));
        await Store(two).RemoveByTagAsync("t", Ct);
        Assert.Equal([1], await Store(one).GetAsync(Key("a"), Ct));
    }

    [Fact]
    public async Task Non_ascii_and_long_keys_and_tags_work()
    {
        await using var app = App();
        var store = Store(app);
        var key = Key("ключ:日本:" + new string('x', 4000));
        await store.SetAsync(key, [1], Entry(null, "тег:é"), Ct);
        Assert.Equal([1], await store.GetAsync(key, Ct));
        await store.RemoveByTagAsync("тег:é", Ct);
        Assert.Null(await store.GetAsync(key, Ct));
    }

    [Fact]
    public async Task Large_values_round_trip()
    {
        await using var app = App();
        var value = new byte[5 * 1024 * 1024];
        Random.Shared.NextBytes(value);
        await Store(app).SetAsync(Key("big"), value, Entry(), Ct);
        Assert.Equal(value, await Store(app).GetAsync(Key("big"), Ct));
    }

    [Fact]
    public async Task Large_values_are_stored_compressed_and_small_or_incompressible_ones_as_they_are()
    {
        await using var app = App();
        var store = Store(app);
        var html = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<div class=\"row\">Hello, world</div>", 2000)));
        var noise = new byte[4096];
        Random.Shared.NextBytes(noise);
        await store.SetAsync(Key("html"), html, Entry(), Ct);
        await store.SetAsync(Key("noise"), noise, Entry(), Ct);
        await store.SetAsync(Key("small"), [1, 2, 3], Entry(), Ct);

        Assert.Equal(html, await store.GetAsync(Key("html"), Ct));
        Assert.Equal(noise, await store.GetAsync(Key("noise"), Ct));
        Assert.Equal([1, 2, 3], await store.GetAsync(Key("small"), Ct));
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var db = redis.GetDatabase();
        Assert.InRange(await db.StringLengthAsync(_prefix + "v2:" + Key("html")), 1, html.Length / 10);
        Assert.Equal(noise.Length + 1, await db.StringLengthAsync(_prefix + "v2:" + Key("noise")));
        Assert.Equal(4, await db.StringLengthAsync(_prefix + "v2:" + Key("small")));

        // A value this version did not write (another format, or a key written by hand) is a miss, not garbage.
        await db.StringSetAsync(_prefix + "v2:" + Key("foreign"), new byte[] { 9, 1, 2 });
        Assert.Null(await store.GetAsync(Key("foreign"), Ct));
        await db.StringSetAsync(_prefix + "v2:" + Key("huge"), new byte[] { 1, 0xff, 0xff, 0xff, 0x7f, 0 }); // claims 2 GB
        Assert.Null(await store.GetAsync(Key("huge"), Ct));
        await db.StringSetAsync(_prefix + "v2:" + Key("negative"), new byte[] { 1, 0xff, 0xff, 0xff, 0xff, 0 });
        Assert.Null(await store.GetAsync(Key("negative"), Ct));
    }

    [Fact]
    public async Task Compression_can_be_turned_off()
    {
        await using var app = App();
        app.GetRequiredService<Microsoft.Extensions.Options.IOptions<InertiaRedisCacheOptions>>().Value.CompressionThreshold = null;
        var html = new byte[8192];
        await Store(app).SetAsync(Key("zeros"), html, Entry(), Ct);
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        Assert.Equal(html.Length + 1, await redis.GetDatabase().StringLengthAsync(_prefix + "v2:" + Key("zeros")));
        Assert.Equal(html, await Store(app).GetAsync(Key("zeros"), Ct));
    }

    [Fact]
    public async Task An_untagged_write_is_one_set_and_drops_the_tags_of_the_key_it_replaces()
    {
        await using var app = App();
        var store = Store(app);
        await store.SetAsync(Key("k"), [1], Entry(null, "old", InertiaCacheTags.Props), Ct);
        await store.SetAsync(Key("k"), [2], Entry(null, InertiaCacheTags.Props), Ct);

        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        Assert.Equal([_prefix + "v2:" + Key("k")], redis.GetServers()[0].Keys(pattern: _prefix + "*").Select(k => (string)k!));
        await store.RemoveByTagAsync("old", Ct);
        Assert.Equal([2], await store.GetAsync(Key("k"), Ct));
    }

    [Fact]
    public async Task Clearing_a_kind_removes_more_than_a_batch_with_their_tags_and_leaves_the_other_kind()
    {
        await using var app = App();
        var store = Store(app);
        for (var i = 0; i < 600; i++)
        {
            await store.SetAsync(Key($"k{i}"), [1], Entry(null, i % 2 == 0 ? "even" : "odd", InertiaCacheTags.Props), Ct);
        }

        await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "h"), [3], Entry(null, "even", InertiaCacheTags.Ssr), Ct);
        await store.SetAsync(Key("explicit-ssr"), [4], Entry(null, InertiaCacheTags.Ssr, InertiaCacheTags.Props), Ct);
        await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "explicit-props"), [5], Entry(null, InertiaCacheTags.Props, InertiaCacheTags.Ssr), Ct);
        await store.RemoveByTagAsync(InertiaCacheTags.Props, Ct);
        Assert.Equal([3], await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "h"), Ct));
        Assert.Null(await store.GetAsync(new(InertiaCacheEntryKind.Ssr, "explicit-props"), Ct)); // an explicit tag still counts

        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var left = redis.GetServers()[0].Keys(pattern: _prefix + "*").Select(k => (string)k!).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal([_prefix + "v2:" + new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "h"), _prefix + "v2:ssr-index", _prefix + "v2:tag:even",
            _prefix + "v2:tags:" + new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "h")], left);
        Assert.Equal(1, await redis.GetDatabase().SetLengthAsync(_prefix + "v2:tag:even"));
    }

    [Fact]
    public async Task Two_app_instances_share_cached_props_and_invalidation()
    {
        await using var one = App();
        await using var two = App();
        var loads = 0;
        InertiaProps Props() => new() { ["stats"] = Prop(() => ++loads).Cache("stats", TimeSpan.FromMinutes(1), tags: ["stats"]) };

        Assert.Equal(1, (int?)(await RenderAsync(one, Props()))["props"]!["stats"]);
        Assert.Equal(1, (int?)(await RenderAsync(two, Props()))["props"]!["stats"]);
        Assert.Equal(1, loads);

        await two.GetRequiredService<IInertiaCache>().RemoveByTagAsync("stats", Ct);
        Assert.Equal(2, (int?)(await RenderAsync(one, Props()))["props"]!["stats"]);
    }

    [Fact]
    public async Task Cached_props_are_read_key_by_key_when_an_acl_denies_mget()
    {
        Assert.SkipWhen(Url is null, "REDIS_URL is not set");
        var user = "inertia-nomget-" + Guid.NewGuid().ToString("N")[..8];
        await using var admin = await ConnectionMultiplexer.ConnectAsync(Url);
        await admin.GetDatabase().ExecuteAsync("ACL", "SETUSER", user, "on", ">secret", "~*", "+@all", "-mget");
        try
        {
            await using var app = App($"{Url},user={user},password=secret");
            var loads = 0;
            InertiaProps Props() => new()
            {
                ["a"] = Prop(() => { Interlocked.Increment(ref loads); return 1; }).Cache("acl-a", TimeSpan.FromMinutes(1)),
                ["b"] = Prop(() => { Interlocked.Increment(ref loads); return 2; }).Cache("acl-b", TimeSpan.FromMinutes(1)),
            };

            await RenderAsync(app, Props());
            for (var i = 0; i < 2; i++)
            {
                var page = await RenderAsync(app, Props());
                Assert.Equal(2, (int?)page["props"]!["b"]);
            }

            Assert.Equal(2, loads);
        }
        finally
        {
            await admin.GetDatabase().ExecuteAsync("ACL", "DELUSER", user);
        }
    }

    [Fact]
    public async Task Cached_props_are_read_key_by_key_when_the_command_map_disables_mget()
    {
        Assert.SkipWhen(Url is null, "REDIS_URL is not set");
        await using var app = App($"{Url},$MGET=");
        var loads = 0;
        InertiaProps Props() => new()
        {
            ["a"] = Prop(() => { Interlocked.Increment(ref loads); return 1; }).Cache("map-a-" + Guid.NewGuid().ToString("N"), TimeSpan.FromMinutes(1)),
            ["b"] = Prop(() => { Interlocked.Increment(ref loads); return 2; }).Cache("map-b", TimeSpan.FromMinutes(1)),
        };

        await RenderAsync(app, Props());
        loads = 0;
        var page = await RenderAsync(app, new InertiaProps
        {
            ["b"] = Prop(() => { Interlocked.Increment(ref loads); return 3; }).Cache("map-b", TimeSpan.FromMinutes(1)),
            ["c"] = Prop(() => { Interlocked.Increment(ref loads); return 4; }).Cache("map-c-" + Guid.NewGuid().ToString("N"), TimeSpan.FromMinutes(1)),
        });
        Assert.Equal(2, (int?)page["props"]!["b"]); // read although MGET never left the client
        Assert.Equal(1, loads);
    }

    [Fact]
    public async Task A_page_of_sixteen_missing_props_stores_them_all_and_the_next_page_loads_none()
    {
        await using var app = App();
        var loads = 0;
        InertiaProps Props()
        {
            var props = new InertiaProps();
            for (var i = 0; i < 16; i++)
            {
                var index = i;
                props[$"w{i}"] = Prop(() => { Interlocked.Increment(ref loads); return index; }).Cache($"w{i}", TimeSpan.FromMinutes(1), tags: ["dash"]);
            }

            return props;
        }

        var first = await RenderAsync(app, Props());
        for (var i = 0; i < 16; i++) Assert.Equal(i, (int?)first["props"]![$"w{i}"]);
        foreach (var hosted in app.GetServices<Microsoft.Extensions.Hosting.IHostedService>()) await hosted.StopAsync(Ct); // the page does not wait for its stores; shutdown does
        for (var i = 0; i < 16; i++) Assert.NotNull(await Store(app).GetAsync(Key($"w{i}"), Ct));

        var second = await RenderAsync(app, Props());
        Assert.Equal(15, (int?)second["props"]!["w15"]);
        Assert.Equal(16, loads);
        await app.GetRequiredService<IInertiaCache>().RemoveByTagAsync("dash", Ct);
        Assert.Null(await Store(app).GetAsync(Key("w7"), Ct));
    }

    private static readonly string? ClusterUrl = Environment.GetEnvironmentVariable("REDIS_CLUSTER_URL");

    private sealed class PartitionTunnel(StorePartition partition) : StackExchange.Redis.Configuration.Tunnel
    {
        public override ValueTask<EndPoint?> GetSocketConnectEndpointAsync(EndPoint endpoint, CancellationToken cancellationToken)
            => ValueTask.FromResult<EndPoint?>(partition.Route(endpoint));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Partitioned_prewarm_owner_is_fenced_after_reconnect(bool cluster)
    {
        var url = cluster ? ClusterUrl : Url;
        Assert.SkipWhen(url is null, "REDIS_URL or REDIS_CLUSTER_URL is not set");
        var prefix = "{" + _prefix + "}:";
        await using var partition = new StorePartition(ex => ex is RedisConnectionException);
        var options = ConfigurationOptions.Parse(url);
        options.Tunnel = new PartitionTunnel(partition);
        options.BacklogPolicy = BacklogPolicy.FailFast;
        options.ReconnectRetryPolicy = new LinearRetry(100);
        using var connection = await ConnectionMultiplexer.ConnectAsync(options);
        if (cluster) Assert.Contains(connection.GetServers(), server => server.ServerType == ServerType.Cluster);
        await using var owner = new ServiceCollection().AddSingleton<IConnectionMultiplexer>(connection)
            .AddInertiaRedisCache(o => o.KeyPrefix = prefix).BuildServiceProvider();
        await using var peer = App(url, prefix);
        await CacheCoordinationContract.VerifyPartitionAsync(Store(owner), Store(peer), partition, Ct);
    }

    [Fact]
    public async Task A_rejected_admission_cannot_publish_a_peer_deadline()
    {
        await using var app = App(configure: o => o.MaxSsrEntries = 1);
        var store = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(Store(app));
        await store.SetAsync(new(InertiaCacheEntryKind.Ssr, "kept"), [1], Entry(TimeSpan.FromMinutes(10)), Ct);
        var candidate = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "rejected");
        var lease = await store.TryAcquireAsync("home", TimeSpan.FromMinutes(1), Ct);
        Assert.NotNull(lease);
        Assert.False(await store.TryPublishAsync(candidate, [2], Entry(), null, lease, Ct));
        Assert.False(await store.CompleteAsync(lease, candidate, DateTimeOffset.UtcNow.AddSeconds(1), Ct));
        Assert.Null(await store.GetAsync(candidate, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_coordination_fences_clears_and_owner_takeover(bool cluster)
    {
        var prefix = "{" + _prefix + "}:";
        ServiceProvider Connect() => cluster ? ClusterApp(prefix) : App(prefix: prefix);
        await using var a = Connect();
        await using var b = Connect();
        await CacheCoordinationContract.VerifyAsync(Store(a), Store(b), Connect, Ct);
        await PrewarmHostContract.VerifyAsync(Store(a), Store(b), Ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_removal_of_another_prop_does_not_reject_a_fill_under_way(bool cluster)
    {
        var round = 0;
        ServiceProvider Build(bool shareRecovery)
        {
            var prefix = "{" + _prefix + round++ + "}:";
            Assert.SkipWhen(cluster ? ClusterUrl is null : Url is null, "REDIS_URL or REDIS_CLUSTER_URL is not set");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IHostEnvironment>(new TestEnvironment());
            services.AddInertia(o => o.Props.ShareCacheRecovery = shareRecovery);
            services.AddInertiaRedisCache(o =>
            {
                o.Configuration = cluster ? ClusterUrl : Url;
                o.KeyPrefix = prefix;
            });
            return services.BuildServiceProvider();
        }

        await CacheRemovalContract.VerifyAsync(Build, Ct);
    }

    // 1.14.0 compares the whole prop fence and deletes it on any removal: a removal on either version must still fence the other.
    [Fact]
    public async Task Prop_fences_stay_safe_with_1_14_0_peers()
    {
        var prefix = "{" + _prefix + "}:";
        await using var app = App(prefix: prefix);
        var store = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(Store(app));
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var db = redis.GetDatabase();
        RedisKey fence = prefix + "v2:epoch:prop";
        var plain = Entry(null, InertiaCacheTags.Props);

        // A 1.14.0 fill holds the whole fence value; a removal of another key here changes it.
        await store.ObserveAsync(Key("legacy"), Ct);
        var legacy = (string?)await db.StringGetAsync(fence);
        Assert.NotNull(legacy);
        await store.RemoveAsync(Key("unrelated"), Ct);
        Assert.NotEqual(legacy, (string?)await db.StringGetAsync(fence));

        // A 1.14.0 removal deletes the fence: fills observed here before it are rejected.
        var pending = await store.ObserveAsync(Key("current"), Ct);
        await db.KeyDeleteAsync(fence);
        Assert.False(await store.TryPublishAsync(Key("current"), [1], plain, pending, null, Ct));

        // A fence a 1.14.0 peer created (a bare epoch) is understood, and a stripe log only grows to 64 removals.
        await db.StringSetAsync(fence, Guid.NewGuid().ToString("N"));
        pending = await store.ObserveAsync(Key("current"), Ct);
        for (var i = 0; i < 70; i++) await store.RemoveAsync(Key("other-" + i), Ct);
        Assert.InRange(((string?)await db.StringGetAsync(fence))!.Length, 48, 48 + 128);
        Assert.False(await store.TryPublishAsync(Key("current"), [2], plain, pending, null, Ct));
        pending = await store.ObserveAsync(Key("current"), Ct);
        await store.RemoveAsync(Key("other-0"), Ct);
        Assert.True(await store.TryPublishAsync(Key("current"), [3], plain, pending, null, Ct));
    }

    private ServiceProvider ClusterApp(string prefix)
    {
        Assert.SkipWhen(ClusterUrl is null, "REDIS_CLUSTER_URL is not set (a Redis Cluster, e.g. 127.0.0.1:7101,127.0.0.1:7102,127.0.0.1:7103)");
        return App(ClusterUrl, prefix);
    }

    private static InertiaCacheKey[] Keys(int count) => [.. Enumerable.Range(0, count).Select(i => Key($"w{i}"))];

    [Fact]
    public async Task A_page_on_a_cluster_with_a_hash_tagged_prefix_reads_its_cached_props_in_one_command()
    {
        await using var app = ClusterApp("{" + _prefix + "}:");
        var loads = 0;
        InertiaProps Props()
        {
            var props = new InertiaProps();
            for (var i = 0; i < 16; i++)
            {
                var index = i;
                props[$"w{i}"] = Prop(() => { Interlocked.Increment(ref loads); return index; }).Cache($"w{i}", TimeSpan.FromMinutes(1), tags: ["dash"]);
            }

            return props;
        }

        await RenderAsync(app, Props());
        var second = await RenderAsync(app, Props());
        Assert.Equal(15, (int?)second["props"]!["w15"]);
        Assert.Equal(16, loads);
        Assert.Equal(16, (await ((RedisInertiaCacheStore)Store(app)).GetManyAsync(Keys(16), Ct)).Count(value => value is not null));
    }

    // A fill stores in one script that leaves an entry another instance stored meanwhile, tagged or not, alone.
    [Fact]
    public async Task A_fill_stores_only_when_the_key_holds_nothing()
    {
        await using var app = App();
        var store = (RedisInertiaCacheStore)Store(app);
        Assert.True(await store.AddAsync(Key("add"), [1], Entry(), Ct));
        Assert.False(await store.AddAsync(Key("add"), [2], Entry(null, "t"), Ct));
        Assert.Equal([1], await store.GetAsync(Key("add"), Ct));

        await store.RemoveAsync(Key("add"), Ct);
        Assert.True(await store.AddAsync(Key("add"), [3], Entry(null, "t"), Ct));
        Assert.False(await store.AddAsync(Key("add"), [4], Entry(), Ct));
        Assert.Equal([3], await store.GetAsync(Key("add"), Ct));
        await store.RemoveByTagAsync("t", Ct);
        Assert.Null(await store.GetAsync(Key("add"), Ct));
    }

    // A fill of an untagged entry is one SET .. NX, not the script: a profiler on the connection the store uses sees the commands.
    [Fact]
    public async Task An_untagged_fill_is_one_set_with_nx_and_never_runs_the_script()
    {
        Assert.SkipWhen(Url is null, "REDIS_URL is not set");
        await using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        ProfilingSession? current = null;
        redis.RegisterProfiler(() => current);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment());
        services.AddSingleton<IConnectionMultiplexer>(redis);
        services.AddInertia();
        services.AddInertiaRedisCache(o =>
        {
            o.KeyPrefix = _prefix;
            o.MaxSsrEntries = null;
        });
        await using var app = services.BuildServiceProvider();
        var store = (RedisInertiaCacheStore)Store(app);
        var db = redis.GetDatabase();

        async Task<(bool Result, string[] Commands)> FillAsync(string name, byte[] value, InertiaCacheEntryOptions options)
        {
            current = new ProfilingSession();
            var result = await store.AddAsync(Key(name), value, options, Ct);
            var commands = current.FinishProfiling().Select(command => command.Command.ToUpperInvariant()).ToArray();
            current = null;
            return (result, commands);
        }

        // An absent key: stored with one SET (PX, NX), no EVAL/EVALSHA.
        var (stored, commands) = await FillAsync("nx", [1], Entry());
        Assert.True(stored);
        Assert.Equal(["SET"], commands);
        Assert.Equal([1], await store.GetAsync(Key("nx"), Ct));
        var ttl = await db.KeyTimeToLiveAsync(_prefix + "v2:" + Key("nx"));
        Assert.InRange(ttl!.Value, TimeSpan.FromSeconds(50), TimeSpan.FromMinutes(1));

        // Over an existing key: false, and the first value stays.
        (stored, commands) = await FillAsync("nx", [2], Entry());
        Assert.False(stored);
        Assert.Equal(["SET"], commands);
        Assert.Equal([1], await store.GetAsync(Key("nx"), Ct));

        // A tagged fill still goes through the script (the tag index), and still refuses an existing key.
        (stored, commands) = await FillAsync("nx", [3], Entry(null, "t"));
        Assert.False(stored);
        Assert.Contains(commands, command => command.StartsWith("EVAL", StringComparison.Ordinal));

        // After the read of an unreadable value dropped it, the fill stores.
        await db.StringSetAsync(_prefix + "v2:" + Key("bad"), new byte[] { 1, 0xff, 0xff, 0xff, 0x7f, 0 });
        Assert.Null(await store.GetAsync(Key("bad"), Ct));
        await WaitUntilAsync(async () => !await db.KeyExistsAsync(_prefix + "v2:" + Key("bad")));
        (stored, commands) = await FillAsync("bad", [7], Entry());
        Assert.True(stored);
        Assert.Equal(["SET"], commands);
        Assert.Equal([7], await store.GetAsync(Key("bad"), Ct));

        // A value that is not yet dropped holds the key: the fill reports false (the drop is a background script).
        await db.StringSetAsync(_prefix + "v2:" + Key("held"), new byte[] { 9, 1, 2 });
        (stored, _) = await FillAsync("held", [5], Entry());
        Assert.False(stored);
    }

    // An unreadable value does not hold its key: the read that finds it removes it, so the next fill stores a fresh value.
    [Fact]
    public async Task An_unreadable_value_is_removed_so_a_fill_can_replace_it()
    {
        await using var app = App();
        var store = (RedisInertiaCacheStore)Store(app);
        using var redis = await ConnectionMultiplexer.ConnectAsync(Url!);
        var db = redis.GetDatabase();
        await db.StringSetAsync(_prefix + "v2:" + Key("bad"), new byte[] { 1, 0xff, 0xff, 0xff, 0x7f, 0 });
        await db.StringSetAsync(_prefix + "v2:" + Key("bad-many"), new byte[] { 9, 1, 2 });

        Assert.Null(await store.GetAsync(Key("bad"), Ct));
        Assert.Null(Assert.Single(await store.GetManyAsync([Key("bad-many")], Ct)));
        await WaitUntilAsync(async () => !await db.KeyExistsAsync(_prefix + "v2:" + Key("bad")) && !await db.KeyExistsAsync(_prefix + "v2:" + Key("bad-many")));
        Assert.True(await store.AddAsync(Key("bad"), [7], Entry(), Ct));
        Assert.Equal([7], await store.GetAsync(Key("bad"), Ct));
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100 && !await condition(); i++) await Task.Delay(20);
        Assert.True(await condition());
    }

    [Fact]
    public async Task Cached_props_on_a_cluster_without_a_hash_tag_are_read_key_by_key()
    {
        await using var app = ClusterApp(_prefix);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(ClusterUrl!);
        var keys = Keys(16);
        foreach (var key in keys)
        {
            await redis.GetDatabase().StringSetAsync(_prefix + "v2:" + key, RedisInertiaCacheStore.Encode([7], null), TimeSpan.FromMinutes(1));
        }

        // An MGET of keys in several slots fails with CROSSSLOT.
        var values = await ((RedisInertiaCacheStore)Store(app)).GetManyAsync(keys, Ct);
        Assert.Equal(16, values.Length);
        Assert.All(values, value => Assert.Equal([7], value!.Value.ToArray()));
        // The optional multi-key fence must not disable the existing single-key SET NX fill.
        var loads = 0;
        InertiaProps Page() => new() { ["value"] = Prop(() => ++loads).Cache("untagged", TimeSpan.FromMinutes(1)) };
        await RenderAsync(app, Page());
        Assert.Equal(1, (int?)(await RenderAsync(app, Page()))["props"]!["value"]);
        Assert.Equal(1, loads);
        Assert.Throws<InvalidOperationException>(() => ((RedisInertiaCacheStore)Store(app)).ValidateCoordination());
    }

    [Theory]
    [InlineData("inertia.net:", false)]
    [InlineData("{app}:", true)]
    [InlineData("x{app}y:", true)]
    [InlineData("{}:", false)]
    [InlineData("{}{app}:", false)] // Redis hashes the empty first tag's whole key
    [InlineData("}{app:", false)]
    public void A_hash_tag_is_a_non_empty_part_between_the_first_braces(string prefix, bool tagged) =>
        Assert.Equal(tagged, RedisInertiaCacheStore.HasHashTag(prefix));

    [Fact]
    public async Task A_server_that_cannot_be_reached_renders_without_the_cache_and_fails_invalidation()
    {
        await using var app = App("127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=200,asyncTimeout=200");
        var loads = 0;
        InertiaProps Props() => new() { ["stats"] = Prop(() => ++loads).Cache("stats", TimeSpan.FromMinutes(1)) };

        Assert.Equal(1, (int?)(await RenderAsync(app, Props()))["props"]!["stats"]);
        Assert.Equal(2, (int?)(await RenderAsync(app, Props()))["props"]!["stats"]);
        await Assert.ThrowsAnyAsync<Exception>(async () => await app.GetRequiredService<IInertiaCache>().RemoveByTagAsync("stats", Ct));
    }

    private static async Task<JsonObject> RenderAsync(IServiceProvider app, InertiaProps props)
    {
        await using var scope = app.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = "GET";
        context.Request.Path = "/";
        context.Request.Headers[InertiaHeaders.Inertia] = "true";
        context.Response.Body = new MemoryStream();
        await Render("Test", props).ExecuteAsync(context);
        return JsonNode.Parse(Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()))!.AsObject();
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = Path.GetTempPath();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
