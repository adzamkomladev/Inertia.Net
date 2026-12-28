using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// <c>--perf-store redis|pg &lt;connection&gt; [what]</c>: a dashboard of N cached props against a real Redis or PostgreSQL: commands per page
/// (Redis INFO commandstats / pg_stat_statements-free: pg_stat_database xact_commit), latency per page run one at a time, hit/miss/50-50;
/// tag invalidation at 10/1,000/100,000 tagged keys; entry encode/decode cost.
/// </summary>
internal static class PerfStoreProbe
{
    public static async Task RunAsync(string[] args)
    {
        GC.KeepAlive(NpgsqlListener);
        var kind = args[1];
        var connection = args[2];
        var what = args.Length > 3 ? args[3] : "all";
        if (what is "all" or "page") await PagesAsync(kind, connection);
        if (what == "reads") await ReadsAsync(kind, connection);
        if (what is "all" or "tags") await TagsAsync(kind, connection);
        if (what is "all" or "codec" && kind == "redis") Codec();
    }

    private static IServiceProvider Services(string kind, string connection, string prefix) => BenchApp.CreateServices(configureServices: s =>
    {
        if (kind == "redis") s.AddInertiaRedisCache(o => { o.Configuration = connection; o.KeyPrefix = prefix; });
        else s.AddInertiaPostgresCache(o => { o.ConnectionString = connection; o.TableName = "inertia_cache_probe"; });
    });

    // Isolate remote waits, with an optional delay proxy in the connection string. A read pair is
    // interleaved to reduce sensitivity to changes in server load. Includes neither rendering nor publication.
    private static async Task ReadsAsync(string kind, string connection)
    {
        var prefix = $"reads{Environment.ProcessId}:";
        var provider = Services(kind, connection, prefix);
        var store = (IInertiaCoordinatedCacheStore)provider.GetRequiredService<IInertiaCacheStore>();
        var batch = (ICombinedCacheReads)store;
        var groups = Enumerable.Range(0, 4).Select(i => prefix + i).ToArray();
        foreach (var group in groups) await store.GenerationAsync(group, false, default);
        var missing = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, prefix + "missing");
        var existing = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, prefix + "existing");
        await store.ObserveAsync(missing, default);
        await store.SetAsync(existing, new byte[16384], new(TimeSpan.FromMinutes(5), [InertiaCacheTags.Ssr]), default);
        foreach (var mode in new[] { "dependencies", "miss", "hit", "refresh", "hit50", "hit90", "hit99" })
        {
            var times = new[] { new double[200], new double[200] };
            for (var i = -20; i < times[0].Length; i++)
            {
                for (var variant = 0; variant < 2; variant++)
                {
                    var start = Stopwatch.GetTimestamp();
                    if (mode == "dependencies")
                    {
                        if (variant == 0)
                        {
                            foreach (var group in groups) await store.GenerationAsync(group, false, default);
                        }
                        else if (await batch.GenerationsAsync(groups, default) is not { Length: 4 } values || values.Any(v => v is null))
                            throw new InvalidOperationException("Dependency batch unavailable.");
                    }
                    else
                    {
                        var miss = mode switch
                        {
                            "miss" => true,
                            "hit50" => i % 2 == 0,
                            "hit90" => i % 10 == 0,
                            "hit99" => i % 100 == 0,
                            _ => false
                        };
                        var key = miss ? missing : existing;
                        if (variant == 0)
                        {
                            if (mode == "refresh") await store.ObserveAsync(key, default);
                            await store.GetAsync(key, default);
                            if (miss) await store.ObserveAsync(key, default);
                        }
                        else
                        {
                            var (entry, observation) = await batch.ReadRenderAsync(key, mode == "refresh", default);
                            if ((entry is null) != miss || ((miss || mode == "refresh") && observation is null))
                                throw new InvalidOperationException("Unexpected cache state.");
                        }
                    }
                    if (i >= 0) times[variant][i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
            }
            foreach (var series in times)
            {
                Array.Sort(series);
                Console.WriteLine($"{kind} {mode} {(series == times[0] ? "original" : "combined")}: p50={series[99]:F3} p95={series[189]:F3} p99={series[197]:F3} ms");
            }
        }
    }

    private static async Task PagesAsync(string kind, string connection)
    {
        var mux = kind == "redis" ? await ConnectionMultiplexer.ConnectAsync(connection + ",allowAdmin=true") : null;
        var round = 0;
        foreach (var props in new[] { 1, 4, 16, 64 })
        foreach (var mode in new[] { "hit", "miss", "half" })
        {
            var prefix = $"probe{Environment.ProcessId}-{round++}:";
            var s = Services(kind, connection, prefix);
            var version = BenchApp.Version(s);
            var ctx = BenchApp.CreateContext(s, "/dash", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, version));
            var iteration = 0;
            InertiaProps Page(int it)
            {
                var page = new InertiaProps { ["title"] = "Dash" };
                for (var i = 0; i < props; i++)
                {
                    // hit: fixed keys; miss: new keys each page; half: even props fixed, odd new
                    var fixedKey = mode == "hit" || (mode == "half" && i % 2 == 0);
                    var key = prefix + (fixedKey ? $"w{i}" : $"w{i}-{it}");
                    var index = i;
                    page[$"w{i}"] = Prop(() => new Stat("widget" + index, index)).Cache(key, TimeSpan.FromMinutes(5));
                }

                return page;
            }

            // warm: fill the fixed keys and JIT
            for (var i = 0; i < 30; i++) await Render(BenchApp.Component, Page(-1 - i)).ExecuteAsync(ctx);
            var n = props >= 64 ? 150 : 400;
            var before = await Stats(mux);
            var alloc0 = GC.GetTotalAllocatedBytes(true);
            var lat = new double[n];
            for (var i = 0; i < n; i++)
            {
                var t0 = Stopwatch.GetTimestamp();
                await Render(BenchApp.Component, Page(iteration++)).ExecuteAsync(ctx);
                lat[i] = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
            }

            var alloc = (GC.GetTotalAllocatedBytes(true) - alloc0) / n;
            var after = await Stats(mux);
            Array.Sort(lat);
            var commands = string.Join(", ", after.Where(p => p.Value - before.GetValueOrDefault(p.Key) > 0)
                .Select(p => $"{p.Key}={(p.Value - before.GetValueOrDefault(p.Key)) / (double)n:F2}"));
            Console.WriteLine($"{kind} props={props} {mode}: p50={lat[n / 2]:F0}us p90={lat[n * 9 / 10]:F0}us; {alloc} B/page; per page: {commands}");
            (s as IDisposable)?.Dispose();
        }
    }

    private static async Task<Dictionary<string, long>> Stats(ConnectionMultiplexer? mux)
    {
        var result = new Dictionary<string, long>();
        if (mux is not null)
        {
            var server = mux.GetServers()[0];
            foreach (var group in await server.InfoAsync("commandstats"))
            foreach (var pair in group)
            {
                // cmdstat_get: calls=...,usec=...
                var calls = pair.Value.Split(',')[0].Split('=')[1];
                result[pair.Key.Replace("cmdstat_", "")] = long.Parse(calls);
            }

            result.Remove("info");
        }
        else
        {
            result["statements"] = Interlocked.Read(ref _npgsqlCommands); // Npgsql's own activity per command
        }

        return result;
    }

    private static long _npgsqlCommands;
    private static readonly ActivityListener NpgsqlListener = Listen();

    private static ActivityListener Listen()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => { if (!activity.OperationName.Contains("connect", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref _npgsqlCommands); },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static async Task TagsAsync(string kind, string connection)
    {
        var mux = kind == "redis" ? await ConnectionMultiplexer.ConnectAsync(connection + ",allowAdmin=true") : null;
        foreach (var count in new[] { 10, 1000, 100_000 })
        {
            var prefix = $"tags{Environment.ProcessId}-{count}:";
            var s = Services(kind, connection, prefix);
            var store = s.GetRequiredService<IInertiaCacheStore>();
            var cache = s.GetRequiredService<IInertiaCache>();
            var value = new byte[18 + 100];
            value[0] = 1;
            var fill = Stopwatch.GetTimestamp();
            var pending = new List<Task>();
            for (var i = 0; i < count; i++)
            {
                pending.Add(store.SetAsync(new InertiaCacheKey(InertiaCacheEntryKind.Prop, prefix + $"k{i}"), value,
                    new InertiaCacheEntryOptions(TimeSpan.FromMinutes(10), [prefix + "orders", prefix + "tenant:" + (i % 10), InertiaCacheTags.Props]), default).AsTask());
                if (pending.Count == 32) { await Task.WhenAll(pending); pending.Clear(); }
            }

            await Task.WhenAll(pending);
            var fillMs = Stopwatch.GetElapsedTime(fill).TotalMilliseconds;
            var before = await Stats(mux);
            var t0 = Stopwatch.GetTimestamp();
            await cache.RemoveByTagAsync(prefix + "orders");
            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            var after = await Stats(mux);
            var commands = string.Join(", ", after.Where(p => p.Value - before.GetValueOrDefault(p.Key) > 0).Select(p => $"{p.Key}={p.Value - before.GetValueOrDefault(p.Key)}"));
            var left = await store.GetAsync(new InertiaCacheKey(InertiaCacheEntryKind.Prop, prefix + "k0"), default);
            Console.WriteLine($"{kind} tag removal of {count} keys (3 tags each): {ms:F1} ms; commands: {commands}; k0 left={left is not null}; fill {fillMs:F0} ms ({fillMs * 1000 / count:F1} us/set pipelined)");
            (s as IDisposable)?.Dispose();
        }
    }

    private static readonly Type RedisStore = Type.GetType("Inertia.Net.RedisInertiaCacheStore, Inertia.Net.Redis", throwOnError: true)!;
    private static readonly Func<byte[], int?, byte[]> EncodeFn = RedisStore.GetMethod("Encode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.CreateDelegate<Func<byte[], int?, byte[]>>();
    private static readonly Func<byte[]?, byte[]?> DecodeFn = RedisStore.GetMethod("Decode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, [typeof(byte[])])!.CreateDelegate<Func<byte[]?, byte[]?>>();

    private static void Codec()
    {
        var html = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 2000).Select(i => $"<li class=\"row\"><a href=\"/users/{i}\">User {i}</a><span>user{i}@example.com</span></li>")));
        foreach (var size in new[] { 1024, 16 * 1024, 64 * 1024 })
        {
            var value = html.AsSpan(0, Math.Min(size, html.Length)).ToArray();
            var encoded = EncodeFn(value, 1024);
            var n = 2000;
            var t0 = Stopwatch.GetTimestamp();
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < n; i++) EncodeFn(value, 1024);
            var enc = Stopwatch.GetElapsedTime(t0).TotalMicroseconds / n;
            var encAlloc = (GC.GetAllocatedBytesForCurrentThread() - a0) / n;
            t0 = Stopwatch.GetTimestamp();
            a0 = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < n; i++) DecodeFn(encoded);
            var dec = Stopwatch.GetElapsedTime(t0).TotalMicroseconds / n;
            var decAlloc = (GC.GetAllocatedBytesForCurrentThread() - a0) / n;
            Console.WriteLine($"redis codec {value.Length} B HTML-like: stored {encoded.Length} B; encode {enc:F1} us {encAlloc} B; decode {dec:F1} us {decAlloc} B");
        }
    }
}
