using System.Diagnostics;
using Inertia.Net;
using Microsoft.Extensions.DependencyInjection;

var arm = args[0];
var seconds = int.Parse(args[1]);
var indexed = arm.EndsWith("-index", StringComparison.Ordinal);
var targets = arm.StartsWith("sparse-", StringComparison.Ordinal) ? 4096 : 100_000;
const int Occupancy = 100_000;
const long Budget = 32L << 20;
var keys = Enumerable.Range(0, Occupancy).Select(i => new InertiaCacheKey(
    i < targets ? InertiaCacheEntryKind.Prop : InertiaCacheEntryKind.Ssr, $"key:{i:D6}")).ToArray();
using var services = new ServiceCollection().BuildServiceProvider();
var age = TimeSpan.FromMinutes(10);
using var scan = new InertiaLocalCache(services, TimeProvider.System, Budget, age);
using var index = new IndexedLocalCache(services, TimeProvider.System, Budget, age);
Action<InertiaCacheKey, string[], ReadOnlyMemory<byte>, long, long> offer = indexed ? index.Offer : scan.Offer;
Action<string> invalidate = indexed ? index.InvalidateTag : scan.InvalidateTag;
Func<InertiaCacheKey, long, byte[]?> get = indexed ? index.TryGet : scan.TryGet;
long Generation() => indexed ? index.Generation : scan.Generation;
void Check(int count, long generation)
{
    if ((indexed ? index.Count : scan.Count) != count ||
        (indexed ? index.Bytes : scan.Bytes) != count * InertiaLocalCache.Cost(keys[0], 128) ||
        Generation() != generation)
        throw new InvalidOperationException("Count, charged bytes or generation mismatch");
}

string[] props = [InertiaCacheTags.Props], ssr = [InertiaCacheTags.Ssr];
using var buffer = new PooledBufferWriter();
CacheEntry.BeginProp(buffer, null);
buffer.GetSpan(106)[..106].Fill((byte)'1');
buffer.Advance(106);
var prop = CacheEntry.EndProp(buffer, null, 0, long.MaxValue, long.MaxValue, props, out _);
var render = CacheEntry.CreateRender([], new byte[106], long.MaxValue, long.MaxValue, out _);
if (prop.Length != 128 || render.Length != 128) throw new InvalidOperationException("Unexpected encoding");
var now = scan.Now();
for (var i = targets; i < Occupancy; i++) offer(keys[i], ssr, render.ToArray(), 0, now);
var rows = new List<string>();
var clock = new Stopwatch();
for (var cycle = -3; clock.Elapsed.TotalSeconds < seconds; cycle++)
{
    if (cycle == 0) clock.Start();
    now = scan.Now();
    var generation = Generation();
    var start = Stopwatch.GetTimestamp();
    for (var i = 0; i < targets; i++) offer(keys[i], props, prop.ToArray(), generation, now);
    var fill = Stopwatch.GetTimestamp() - start;
    Check(Occupancy, generation);
    if (get(keys[0], now) is null) throw new InvalidOperationException("Missing prop");
    start = Stopwatch.GetTimestamp();
    invalidate(InertiaCacheTags.Props);
    var clear = Stopwatch.GetTimestamp() - start;
    offer(keys[0], props, prop, generation, now);
    Check(Occupancy - targets, generation + 1);
    if (get(keys[0], now) is not null) throw new InvalidOperationException("Stale offer admitted");
    if (cycle >= 0)
        rows.Add($"{cycle},{clock.ElapsedMilliseconds},{fill},{clear}");
}
now = scan.Now();
for (var i = 0; i < Occupancy; i++)
{
    var value = get(keys[i], now);
    if (i < targets ? value is not null : !value.AsSpan().SequenceEqual(render))
        throw new InvalidOperationException("Unexpected final value");
}
foreach (var row in rows) Console.WriteLine($"{arm},{targets},{Occupancy - targets},{Stopwatch.Frequency},{row}");
