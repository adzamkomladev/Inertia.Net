using System.Diagnostics;
using System.Globalization;
using Inertia.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var arm = args[0];
var seconds = int.Parse(args[1]);
var redis = arm.StartsWith("redis-", StringComparison.Ordinal);
var indexed = arm.EndsWith("-index", StringComparison.Ordinal);
var targets = arm switch
{
    "redis-empty" => 0,
    "dense-scan" or "dense-index" => 100_000,
    _ => 4096,
};
var others = arm == "redis-small" ? 0 : 100_000 - targets;
using var cache = new MemoryCache(new MemoryCacheOptions());
using var memory = new MemoryInertiaCacheStore(indexed ? new Opaque(cache) : cache,
    Options.Create(new InertiaOptions()), TimeProvider.System);
using var connection = redis ? ConnectionMultiplexer.Connect($"127.0.0.1:{args[2]},allowAdmin=true") : null;
using var services = connection is null ? null : new ServiceCollection()
    .AddSingleton<IConnectionMultiplexer>(connection).AddInertiaRedisCache().BuildServiceProvider();
IInertiaCacheStore store = services?.GetRequiredService<IInertiaCacheStore>() ?? memory;
var db = connection?.GetDatabase();
var tag = redis && indexed ? "study:props" : InertiaCacheTags.Props;
var options = new InertiaCacheEntryOptions(TimeSpan.FromMinutes(10),
    redis && indexed ? [tag, InertiaCacheTags.Props] : [InertiaCacheTags.Props]);
var keys = Enumerable.Range(0, targets).Select(i => new InertiaCacheKey(InertiaCacheEntryKind.Prop, $"key:{i:D6}")).ToArray();
var background = Enumerable.Range(0, others).Select(i => $"app:{i:D6}").ToArray();
var marker = new byte[128];
if (db is null)
{
    foreach (var key in background) cache.Set(key, marker);
}
else
{
    Check((long)await db.ExecuteAsync("DBSIZE") == 0);
    foreach (var chunk in background.Chunk(256))
        await Task.WhenAll(chunk.Select(key => db.StringSetAsync(key, marker)));
}

async Task Fill()
{
    if (db is null)
    {
        foreach (var key in keys) await store.SetAsync(key, new byte[128], options, default);
        return;
    }
    foreach (var chunk in keys.Chunk(256))
        await Task.WhenAll(chunk.Select(key => store.SetAsync(key, new byte[128], options, default).AsTask()));
}

async Task<long> Count() => db is null ? cache.Count : (long)await db.ExecuteAsync("DBSIZE");
async Task<(long Scans, long Unlinks)> Stats()
{
    if (db is null) return default;
    var lines = ((string)(await db.ExecuteAsync("INFO", "commandstats"))!).Split('\n');
    long Calls(string name)
    {
        var prefix = $"cmdstat_{name}:calls=";
        var line = lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        return line is null ? 0 : long.Parse(line.AsSpan(prefix.Length, line.IndexOf(',') - prefix.Length));
    }
    return (Calls("scan"), Calls("unlink"));
}

static void Check(bool ok)
{
    if (!ok) throw new InvalidOperationException("Unexpected occupancy, command count or value");
}

var rows = new List<string>();
var clock = new Stopwatch();
for (var cycle = -3; clock.Elapsed.TotalSeconds < seconds; cycle++)
{
    if (cycle == 0) clock.Start();
    var start = Stopwatch.GetTimestamp();
    await Fill();
    var fill = Stopwatch.GetTimestamp() - start;
    Check(await Count() == others + targets + (redis && indexed ? targets + 1 : 0));
    if (targets > 0) Check(await store.GetAsync(keys[^1], default) is { Length: 128 });
    var before = await Stats();
    start = Stopwatch.GetTimestamp();
    await store.RemoveByTagAsync(tag, default);
    var clear = Stopwatch.GetTimestamp() - start;
    var after = await Stats();
    var scans = after.Scans - before.Scans;
    var unlinks = after.Unlinks - before.Unlinks;
    // KeyDeleteAsync also sends UNLINK for the kind fence, even when that key is absent.
    var expectedUnlinks = redis ? targets + (indexed ? 0 : 1) : 0;
    if ((scans > 0) != (redis && !indexed) || unlinks != expectedUnlinks)
        throw new InvalidOperationException($"{arm} cycle {cycle}: SCAN {scans}, UNLINK {unlinks}, targets {targets}");
    Check(await Count() == others);
    if (targets > 0) Check(await store.GetAsync(keys[^1], default) is null);
    if (cycle >= 0)
        rows.Add($"{cycle},{clock.ElapsedMilliseconds},{fill},{clear},{scans},{unlinks}");
}
if (db is null)
{
    foreach (var key in background) Check(ReferenceEquals(cache.Get(key), marker));
}
else
{
    foreach (var chunk in background.Chunk(256))
        Check((await db.StringGetAsync(chunk.Select(k => (RedisKey)k).ToArray())).All(v => v == (RedisValue)marker));
}
foreach (var row in rows) Console.WriteLine($"{arm},{targets},{others},{Stopwatch.Frequency},{row}");

// Hide enumeration only: force the real store to maintain and consume its built-in props tag index.
sealed class Opaque(IMemoryCache inner) : IMemoryCache
{
    public ICacheEntry CreateEntry(object key) => inner.CreateEntry(key);
    public void Remove(object key) => inner.Remove(key);
    public bool TryGetValue(object key, out object? value) => inner.TryGetValue(key, out value);
    public void Dispose() { }
}
