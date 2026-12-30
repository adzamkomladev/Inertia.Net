using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// <c>--perf-cache &lt;mode&gt; ...</c>: research probes for the caches and stores.
/// hit &lt;case&gt; &lt;n&gt;: one hit-path case n times after a fixed warm-up (run twice with two n under perf stat for instructions/op).
/// sha: SsrKey parts by page size. scale: store + coordination throughput by threads. stampede: concurrent misses. memory: retained bytes.
/// </summary>
internal static class PerfCacheProbe
{
    private static readonly User[] Rows = [.. Enumerable.Range(1, 500).Select(i => new User(i, $"User {i}", $"user{i}@example.com", i % 3 == 0))];

    public static async Task RunAsync(string[] args)
    {
        switch (args[1])
        {
            case "hit": await HitAsync(args[2], int.Parse(args[3])); break;
            case "sha": Sha(); break;
            case "scale": await ScaleAsync(args.Length > 2 ? args[2] : "all", args.Length > 3 ? double.Parse(args[3]) : 1.0); break;
            case "scale1":
            {
                // scale1 <dist> <threads> <write%> <tagged> <seconds> <rounds>
                for (var r = 0; r < int.Parse(args[7]); r++)
                {
                    var rig = CreateRig(args[2] == "hot" ? 1 : 10_000, bool.Parse(args[5]), bounded: false);
                    var sec = double.Parse(args[6]);
                    var (ops, contention, loads) = await RunScaleAsync(rig, args[2], int.Parse(args[3]), int.Parse(args[4]), TimeSpan.FromSeconds(sec));
                    Console.WriteLine($"scale1 {string.Join(' ', args[2..6])} round={r}: {ops / sec / 1e6:F3} Mops/s; lockContention={contention}; refills={loads}");
                }
                break;
            }
            case "stampede": await StampedeAsync(); break;
            case "fixed":
            {
                // fixed <dist> <threads> <tagged> <opsPerThread>: read-only, a fixed number of hits per thread (for perf stat cycles/op)
                var rig = CreateRig(args[2] == "hot" ? 1 : 10_000, bool.Parse(args[4]), bounded: false);
                var threads = int.Parse(args[3]);
                var count = int.Parse(args[5]);
                for (var w = 0; w < 200_000; w++) rig.Caching.GetPropAsync(rig.Props[w % rig.Props.Length], default).GetAwaiter().GetResult();
                Thread.Sleep(500);
                var ready = new Barrier(threads);
                var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
                {
                    var seq = Sequence(args[2], rig.Props.Length, 1 << 16, 1234 + t);
                    ready.SignalAndWait();
                    for (var i = 0; i < count; i++) rig.Caching.GetPropAsync(rig.Props[seq[i & 0xFFFF]], default).GetAwaiter().GetResult();
                })).ToArray();
                var t0 = Stopwatch.GetTimestamp();
                foreach (var w in workers) w.Start();
                foreach (var w in workers) w.Join();
                Console.WriteLine($"fixed {string.Join(' ', args[2..])}: {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms");
                break;
            }
            case "memory": await MemoryAsync(); break;
            default: throw new ArgumentException(args[1]);
        }
    }

    // ---------------------------------------------------------------- hit path
    private static async Task HitAsync(string name, int iterations)
    {
        Func<Task> run = MakeCase(name);
        for (var i = 0; i < 5000; i++) await run();
        Thread.Sleep(600); // let tier-1 compiles finish off the measured section
        for (var i = 0; i < 2000; i++) await run();
        Thread.Sleep(300);
        var before = GC.GetTotalAllocatedBytes(true);
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < iterations; i++) await run();
        var elapsed = Stopwatch.GetElapsedTime(started);
        Console.WriteLine($"{name} n={iterations}: {elapsed.TotalMicroseconds / Math.Max(1, iterations):F2} us/op; {(GC.GetTotalAllocatedBytes(true) - before) / (double)Math.Max(1, iterations):F0} B/op");
    }

    private static Func<Task> MakeCase(string name)
    {
        var parts = name.Split(':');
        var kind = parts[0];
        var size = parts.Length > 1 ? int.Parse(parts[1]) : 0;
        switch (kind)
        {
            case "json-plain":
            {
                var s = BenchApp.CreateServices();
                var ctx = BenchApp.CreateContext(s, "/users", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, BenchApp.Version(s)));
                return () => Render(BenchApp.Component, new InertiaProps { ["title"] = "Users", ["users"] = "x" }).ExecuteAsync(ctx);
            }
            case "prop-loader" or "prop-cached" or "prop-tagged" or "prop-stale":
            {
                var s = BenchApp.CreateServices();
                var ctx = BenchApp.CreateContext(s, "/users", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, BenchApp.Version(s)));
                return () => Render(BenchApp.Component, PropPage(kind)).ExecuteAsync(ctx);
            }
            case "multi-cached":
            {
                // `size` cached props on one page, each a small value (a dashboard of cached widgets)
                var s = BenchApp.CreateServices();
                var ctx = BenchApp.CreateContext(s, "/users", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, BenchApp.Version(s)));
                var keys = Enumerable.Range(0, size).Select(i => "w" + i).ToArray();
                return () =>
                {
                    var props = new InertiaProps { ["title"] = "Dash" };
                    foreach (var k in keys) props[k] = Prop(() => new Stat(k, 1)).Cache(k, TimeSpan.FromMinutes(5));
                    return Render(BenchApp.Component, props).ExecuteAsync(ctx);
                };
            }
            case "ssr-render" or "ssr-cached" or "ssr-stale" or "html-nossr":
            {
                var s = SsrServices(kind);
                var ctx = BenchApp.CreateContext(s);
                var blob = new string('y', Math.Max(1, size));
                return () => Render(BenchApp.Component, new InertiaProps { ["title"] = "Home", ["blob"] = blob }).ExecuteAsync(ctx);
            }
            case "ssrkey":
            {
                var json = PageJson(size);
                return () => { InertiaCaching.SsrKey(null, json); return Task.CompletedTask; };
            }
            default: throw new ArgumentException(name);
        }
    }

    private static InertiaProps PropPage(string kind)
    {
        var rows = Prop(() => Rows.Select(r => r with { }).ToArray());
        return new InertiaProps
        {
            ["title"] = "Users",
            ["users"] = kind switch
            {
                "prop-loader" => rows,
                "prop-stale" => rows.Cache("bench-users-stale", TimeSpan.FromTicks(1), staleFor: TimeSpan.FromHours(1)),
                "prop-tagged" => rows.Cache("bench-users-tagged", TimeSpan.FromMinutes(5), tags: ["users", "tenant:1"]),
                _ => rows.Cache("bench-users", TimeSpan.FromMinutes(5)),
            },
        };
    }

    private static IServiceProvider SsrServices(string kind, TimeSpan? delay = null, Action<int>? onRender = null)
    {
        var body = new string('x', 64 * 1024);
        var response = Encoding.UTF8.GetBytes($$"""{"head":["<title>Bench</title>"],"body":"<div id=\"app\">{{body}}</div>"}""");
        return BenchApp.CreateServices(o =>
        {
            o.Ssr.Mode = kind == "html-nossr" ? SsrMode.Disabled : SsrMode.Preferred;
            o.Ssr.Concurrency.MaxActive = 0;
            if (kind is "ssr-cached" or "ssr-stale")
            {
                o.Ssr.Cache.Duration = kind == "ssr-stale" ? TimeSpan.FromTicks(1) : TimeSpan.FromMinutes(5);
                o.Ssr.Cache.StaleFor = kind == "ssr-stale" ? TimeSpan.FromHours(1) : TimeSpan.Zero;
            }
        }, s => s.AddHttpClient(InertiaSsr.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new FixedHandler(response, delay, onRender)));
    }

    internal static byte[] PageJson(int size) =>
        Encoding.UTF8.GetBytes($$"""{"component":"Users/Index","props":{"blob":"{{new string('y', Math.Max(0, size - 80))}}"},"url":"/users","version":"abc"}""");

    internal sealed class FixedHandler(byte[] body, TimeSpan? delay = null, Action<int>? onRender = null) : HttpMessageHandler
    {
        private int _count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onRender?.Invoke(Interlocked.Increment(ref _count));
            if (delay is { } d) await Task.Delay(d, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } } };
        }
    }

    // ---------------------------------------------------------------- SsrKey split
    private static void Sha()
    {
        foreach (var size in new[] { 1536, 5800, 22 * 1024, 87 * 1024, 1024 * 1024 })
        {
            var json = PageJson(size);
            var copy = json.ToArray();
            var n = Math.Max(200, 20_000_000 / size);
            var rows = new (string, Action)[]
            {
                ("SsrKey (current)", () => InertiaCaching.SsrKey(null, json)),
                ("SHA256.HashData one-shot", () => { Span<byte> h = stackalloc byte[32]; SHA256.HashData(json, h); }),
                ("IncrementalHash create+dispose only", () => { using var x = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); }),
                ("hex+concat strings only", () => { Span<byte> h = stackalloc byte[32]; _ = "2." + Convert.ToHexString(h); }),
                ("full-key compare (SequenceEqual, equal spans)", () => json.AsSpan().SequenceEqual(copy)),
            };
            foreach (var (label, action) in rows)
            {
                for (var i = 0; i < n / 10; i++) action();
                var best = double.MaxValue;
                long alloc = 0;
                for (var r = 0; r < 7; r++)
                {
                    var a0 = GC.GetAllocatedBytesForCurrentThread();
                    var t0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < n; i++) action();
                    best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalMicroseconds / n);
                    alloc = (GC.GetAllocatedBytesForCurrentThread() - a0) / n;
                }

                Console.WriteLine($"sha size={json.Length} {label}: best {best:F3} us; {alloc} B");
            }
        }
    }


    // ---------------------------------------------------------------- scaling
    private sealed class Rig
    {
        public required InertiaCaching Caching;
        public required InertiaCache Cache;
        public required PropCaching[] Props;
        public required byte[][] Entries;
        public required string[] TagOf;
    }

    private static Rig CreateRig(int keys, bool tagged, bool bounded)
    {
        var options = Options.Create(new InertiaOptions());
        if (bounded) options.Value.Props.CacheMaxBytes = 1L << 30;
        var memory = new MemoryCache(new MemoryCacheOptions());
        var store = new MemoryInertiaCacheStore(memory, options, TimeProvider.System);
        var caching = new InertiaCaching(store, TimeProvider.System, NullLogger<InertiaCaching>.Instance);
        var cache = new InertiaCache(caching, null!);
        var props = new PropCaching[keys];
        var entries = new byte[keys][];
        var tagOf = new string[keys];
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (var i = 0; i < keys; i++)
        {
            tagOf[i] = "t" + (i % 100);
            props[i] = PropCaching.Create("k" + i, TimeSpan.FromHours(1), null, tagged ? [tagOf[i]] : null);
            var entry = new byte[18 + 64];
            entry[0] = 1;
            BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(2), now + 3_600_000);
            BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(10), now + 3_600_000);
            entry.AsSpan(18).Fill((byte)'1');
            entries[i] = entry;
            store.SetAsync(props[i].StoreKey, entry, new InertiaCacheEntryOptions(props[i].Expiration, props[i].Tags), default).AsTask().Wait();
        }

        return new Rig { Caching = caching, Cache = cache, Props = props, Entries = entries, TagOf = tagOf };
    }

    private static int[] Sequence(string dist, int keys, int length, int seed)
    {
        var random = new Random(seed);
        var seq = new int[length];
        if (dist == "hot") return seq;
        if (dist == "uniform")
        {
            for (var i = 0; i < length; i++) seq[i] = random.Next(keys);
            return seq;
        }

        // Zipf s=1
        var cdf = new double[keys];
        double sum = 0;
        for (var i = 0; i < keys; i++) cdf[i] = sum += 1.0 / (i + 1);
        for (var i = 0; i < length; i++)
        {
            var u = random.NextDouble() * sum;
            var idx = Array.BinarySearch(cdf, u);
            seq[i] = idx < 0 ? ~idx : idx;
        }

        return seq;
    }

    private static async Task ScaleAsync(string which, double seconds)
    {
        var dists = which == "all" ? new[] { "hot", "uniform", "zipf" } : which.Split(',');
        foreach (var tagged in new[] { false, true })
        foreach (var writePct in new[] { 0, 10 })
        foreach (var dist in dists)
        foreach (var threads in new[] { 1, 2, 4, 8, 16, 32 })
        {
            var rig = CreateRig(dist == "hot" ? 1 : 10_000, tagged, bounded: false);
            var (ops, contention, loads) = await RunScaleAsync(rig, dist, threads, writePct, TimeSpan.FromSeconds(seconds));
            Console.WriteLine($"scale tagged={tagged} write={writePct}% dist={dist} threads={threads}: {ops / seconds / 1e6:F2} Mops/s; lockContention={contention}; refills={loads}");
        }
    }

    private static async Task<(long Ops, long Contention, long Refills)> RunScaleAsync(Rig rig, string dist, int threads, int writePct, TimeSpan duration)
    {
        var stop = 0;
        long total = 0, refills = 0;
        var ready = new Barrier(threads + 1);
        var workers = new Thread[threads];
        for (var t = 0; t < threads; t++)
        {
            var seq = Sequence(dist, rig.Props.Length, 1 << 16, 1234 + t);
            var writeRandom = new Random(99 + t);
            workers[t] = new Thread(() =>
            {
                long ops = 0, mine = 0;
                ready.SignalAndWait();
                var i = 0;
                while (Volatile.Read(ref stop) == 0)
                {
                    var k = seq[i++ & 0xFFFF];
                    var prop = rig.Props[k];
                    if (writePct > 0 && writeRandom.Next(100) < writePct)
                    {
                        // invalidation: half by key, half by the key's tag (tag holds ~1% of keys)
                        // untagged: by key only; tagged: half by key, half by the key's tag (a tag holds 1% of the keys)
                        if ((ops & 1) == 0 || prop.Tags.Length == 1) rig.Cache.RemovePropAsync(prop.Key).AsTask().Wait();
                        else rig.Cache.RemoveByTagAsync(rig.TagOf[k]).AsTask().Wait();
                    }
                    else
                    {
                        var hit = rig.Caching.GetPropAsync(prop, default).GetAwaiter().GetResult();
                        if (hit is null)
                        {
                            // a refill as a fill would do it: stamp, store
                            var stamp = rig.Caching.InvalidationStamp(prop.StoreKey, prop.Tags);
                            rig.Caching.SetAsync(prop.StoreKey, rig.Entries[k], prop.Expiration, prop.Tags, default, stamp).AsTask().Wait();
                            mine++;
                        }
                    }

                    ops++;
                }

                Interlocked.Add(ref total, ops);
                Interlocked.Add(ref refills, mine);
            }) { IsBackground = true };
            workers[t].Start();
        }

        var contention0 = Monitor.LockContentionCount;
        ready.SignalAndWait();
        await Task.Delay(duration);
        Volatile.Write(ref stop, 1);
        foreach (var w in workers) w.Join();
        return (total, Monitor.LockContentionCount - contention0, refills);
    }

    // ---------------------------------------------------------------- stampede
    private static async Task StampedeAsync()
    {
        foreach (var distinct in new[] { false, true })
        {
            for (var round = 0; round < 3; round++)
            {
                var loads = 0;
                var s = BenchApp.CreateServices();
                var version = BenchApp.Version(s);
                var contexts = Enumerable.Range(0, 64).Select(_ => BenchApp.CreateContext(s, "/users", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, version))).ToArray();
                var lat = await Burst(contexts, i => Render(BenchApp.Component, new InertiaProps
                {
                    ["users"] = Prop(async ct => { Interlocked.Increment(ref loads); await Task.Delay(10, ct); return Rows[0]; })
                        .Cache(distinct ? "stampede-" + round + "-" + i : "stampede-" + round, TimeSpan.FromMinutes(5)),
                }).ExecuteAsync(contexts[i]));
                Console.WriteLine($"stampede prop distinct={distinct} round={round}: loads={loads}; {Lat(lat)}");
            }
        }

        foreach (var distinct in new[] { false, true })
        {
            for (var round = 0; round < 3; round++)
            {
                var renders = 0;
                var s = SsrServices("ssr-cached", TimeSpan.FromMilliseconds(10), _ => Interlocked.Increment(ref renders));
                var contexts = Enumerable.Range(0, 64).Select(_ => BenchApp.CreateContext(s)).ToArray();
                var lat = await Burst(contexts, i => Render(BenchApp.Component, new InertiaProps { ["title"] = distinct ? "p" + i + "-" + round : "same-" + round }).ExecuteAsync(contexts[i]));
                Console.WriteLine($"stampede ssr distinct={distinct} round={round}: renders={renders}; {Lat(lat)}");
            }
        }

        // expiry herd: an entry with no stale time expires while 64 requests read it
        for (var round = 0; round < 3; round++)
        {
            var loads = 0;
            var time = new ManualTime();
            var s = BenchApp.CreateServices(configureServices: sc => sc.AddSingleton<TimeProvider>(time));
            var version = BenchApp.Version(s);
            var contexts = Enumerable.Range(0, 64).Select(_ => BenchApp.CreateContext(s, "/users", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, version))).ToArray();
            foreach (var stale in new[] { false, true })
            {
                loads = 0;
                InertiaProps Page() => new()
                {
                    ["users"] = Prop(async ct => { Interlocked.Increment(ref loads); await Task.Delay(10, ct); return Rows[0]; })
                        .Cache("expiry-" + stale, TimeSpan.FromSeconds(10), staleFor: stale ? TimeSpan.FromMinutes(5) : null),
                };
                await Render(BenchApp.Component, Page()).ExecuteAsync(contexts[0]);
                loads = 0;
                time.Advance(TimeSpan.FromSeconds(11));
                var lat = await Burst(contexts, i => Render(BenchApp.Component, Page()).ExecuteAsync(contexts[i]));
                await Task.Delay(100); // let a background refresh run
                Console.WriteLine($"expiry herd staleFor={stale} round={round}: loads={loads}; {Lat(lat)}");
            }
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private long _offset;
        public void Advance(TimeSpan by) => Interlocked.Add(ref _offset, by.Ticks);
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow().AddTicks(Interlocked.Read(ref _offset));
    }

    private static async Task<double[]> Burst(DefaultHttpContext[] contexts, Func<int, Task> run)
    {
        var lat = new double[contexts.Length];
        var gate = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, contexts.Length).Select(i => Task.Run(async () =>
        {
            await gate.Task;
            var t0 = Stopwatch.GetTimestamp();
            await run(i);
            lat[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        })).ToArray();
        await Task.Delay(50);
        gate.SetResult();
        await Task.WhenAll(tasks);
        return lat;
    }

    private static string Lat(double[] lat)
    {
        Array.Sort(lat);
        return $"p50={lat[lat.Length / 2]:F1}ms p95={lat[(int)(lat.Length * 0.95)]:F1}ms max={lat[^1]:F1}ms";
    }

    // ---------------------------------------------------------------- memory
    private static async Task MemoryAsync()
    {
        foreach (var (label, tagged, payload, ssr) in new[] { ("prop untagged 64B", false, 64, false), ("prop tagged(2) 64B", true, 64, false), ("prop untagged 1KiB", false, 1024, false), ("ssr 1KiB", false, 1024, true) })
        {
            var options = Options.Create(new InertiaOptions());
            if (ssr) options.Value.Ssr.Cache.MaxBytes = 160 * 1024 * 1024;
            using var memory = new MemoryCache(new MemoryCacheOptions());
            using var store = new MemoryInertiaCacheStore(memory, options, TimeProvider.System);
            const int n = 100_000;
            var keys = Enumerable.Range(0, n).Select(i => ssr ? "2." + Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(i))) : "key:" + i).ToArray();
            var values = Enumerable.Range(0, n).Select(_ => new byte[18 + payload]).ToArray();
            string[] tags = tagged ? ["users", "tenant:1", InertiaCacheTags.Props] : [ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props];
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var before = GC.GetTotalMemory(true);
            for (var i = 0; i < n; i++)
                await store.SetAsync(new InertiaCacheKey(ssr ? InertiaCacheEntryKind.Ssr : InertiaCacheEntryKind.Prop, keys[i]), values[i], new InertiaCacheEntryOptions(TimeSpan.FromHours(1), tags), default);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            var after = GC.GetTotalMemory(true);
            var resident = 0;
            var kind = ssr ? InertiaCacheEntryKind.Ssr : InertiaCacheEntryKind.Prop;
            foreach (var key in keys)
                if (await store.GetAsync(new InertiaCacheKey(kind, key), default) is not null) resident++;
            if (resident != n) throw new InvalidOperationException($"Only {resident}/{n} entries retained for {label}.");
            Console.WriteLine($"memory {label} ({resident} resident): {(after - before) / (double)n:F0} B retained per entry beyond key string and value array ({18 + payload} B value)");
            GC.KeepAlive(keys); GC.KeepAlive(values); GC.KeepAlive(store);
        }

        // at the MaxBytes limit: 4 MiB SSR cache, 64 KiB renders, 200 distinct pages written round-robin, then re-read
        {
            var options = Options.Create(new InertiaOptions());
            options.Value.Ssr.Cache.MaxBytes = 4 * 1024 * 1024;
            var store = new MemoryInertiaCacheStore(new MemoryCache(new MemoryCacheOptions()), options, TimeProvider.System);
            var refused = 0;
            var t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < 2000; i++)
            {
                var key = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "p" + (i % 200));
                var value = new byte[64 * 1024];
                await store.SetAsync(key, value, new InertiaCacheEntryOptions(TimeSpan.FromHours(1), [InertiaCacheTags.Ssr]), default);
                if (await store.GetAsync(key, default) is null) refused++;
            }

            var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            await Task.Delay(200);
            var present = 0;
            for (var i = 0; i < 200; i++) if (await store.GetAsync(new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "p" + i), default) is not null) present++;
            Console.WriteLine($"maxbytes 4MiB/64KiB entries: 2000 writes, {refused} refused right after write; {present}/200 present after; {ms:F1} ms total");
        }
    }
}
