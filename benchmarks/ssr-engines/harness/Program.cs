// SSR engine benchmark harness: renders one Inertia page object with one engine, on T dedicated worker threads, and prints ONE
// JSON line. See ../RUNBOOK.md. Commands:
//   run    --engine quickjs|quickjs-ng|jint|v8|sidecar --variant V --page P [options]   timed warmup + measure
//   first  (same options)                       init + one render on one thread (the child process of `cold`)
//   cold   --samples N (same options)           launches `first` in a fresh process N times: process start -> first render
//   golden [--framework react] [--exe node]     renders every pages/*.json with the stock sidecar into pages/golden/<framework>/
//   leak   --engine E --variant reuse --page P [--checkpoints 1000,5000]   engine heap after N renders on one thread
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var command = args.Length > 0 ? args[0] : "";
var o = new Opt(args.Skip(1).ToArray());
try
{
    return command switch
    {
        "run" => Harness.Run(o, firstOnly: false),
        "first" => Harness.Run(o, firstOnly: true),
        "cold" => Harness.Cold(o, args.Skip(1).ToArray()),
        "golden" => Harness.Golden(o),
        "leak" => Harness.Leak(o),
        _ => Usage(),
    };
}
catch (HarnessException ex)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return ex.ExitCode;
}

static int Usage()
{
    Console.Error.WriteLine("usage: SsrEngines run|first|cold|golden --engine E --variant V --page P [--framework react] [--threads 1] " +
        "[--warmup 2] [--measure 5] [--samples 5] [--exe node|bun] [--exe-args \"...\"] [--instances 1] [--port 13800] " +
        "[--timeout-ms 5000] [--mem-limit-mib 512] [--max-samples 400000] [--gc-every 0] [--gc-threshold BYTES|-1] [--lib PATH] " +
        "[--raw-output 1] [--checkpoints 1000,5000] [--tag X]");
    return 64;
}

sealed class HarnessException(string message, int exitCode = 3) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

sealed class Opt(string[] args)
{
    private readonly Dictionary<string, string> _values = Parse(args);

    private static Dictionary<string, string> Parse(string[] args)
    {
        var values = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length) throw new HarnessException($"bad argument '{args[i]}'", 64);
            values[args[i][2..]] = args[++i];
        }
        return values;
    }

    public string Str(string name, string fallback) => _values.TryGetValue(name, out var v) ? v : fallback;
    public string Req(string name) => _values.TryGetValue(name, out var v) ? v : throw new HarnessException($"--{name} is required", 64);
    public int Int(string name, int fallback) => _values.TryGetValue(name, out var v) ? int.Parse(v) : fallback;
    public double Num(string name, double fallback) => _values.TryGetValue(name, out var v) ? double.Parse(v) : fallback;
}

sealed record Page(string Name, string Json, byte[] Utf8);

interface IRenderer
{
    ValueTask RenderAsync();
    /// <summary>The last render's output (decoded only when asked).</summary>
    string Last();
}

sealed class EngineRenderer(IEngine engine, Page page) : IRenderer
{
    private string _last = "";
    public ValueTask RenderAsync() { _last = engine.Render(page); return default; }
    public string Last() => _last;
}

interface IEngine : IDisposable
{
    string Render(Page page);
    /// <summary>JS heap bytes of this engine (QuickJS runtime malloc size, V8 used heap), or -1 when unknown.</summary>
    long Heap { get; }
}

static class Harness
{
    public static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "build-native.sh"))) return d.FullName;
        throw new HarnessException("cannot find benchmarks/ssr-engines above " + AppContext.BaseDirectory);
    }

    private static int s_phase; // 0 warmup, 1 measure, 2 stop

    public static int Run(Opt o, bool firstOnly)
    {
        var engine = o.Req("engine");
        var variant = o.Req("variant");
        var framework = o.Str("framework", "react");
        var page = LoadPage(o.Req("page"));
        var golden = LoadGolden(framework, page.Name);
        var raw = o.Int("raw-output", 0) == 1;
        var threads = firstOnly ? 1 : o.Int("threads", 1);
        var warmup = o.Num("warmup", 2);
        var measure = o.Num("measure", 5);
        var cap = firstOnly ? 1 : o.Int("max-samples", 400_000);
        var loadavg = File.ReadAllText("/proc/loadavg").Split(' ')[0];

        // Latency buffers are touched before the first RSS sample so they count in every RSS figure equally.
        var latencies = new int[threads][];
        for (var i = 0; i < threads; i++) Array.Fill(latencies[i] = new int[cap], 1);
        var rssBeforeInit = Proc.Mem(Environment.ProcessId).Rss;

        var extra = new JsonObject
        {
            ["self_cpus"] = Proc.Cpus(Environment.ProcessId),
            ["dotnet_env"] = string.Join(' ', Environment.GetEnvironmentVariables().Keys.Cast<string>()
                .Where(k => k.StartsWith("DOTNET_", StringComparison.Ordinal)).Order().Select(k => $"{k}={Environment.GetEnvironmentVariable(k)}")),
        };
        if (raw) extra["raw_output"] = true;
        var init = Stopwatch.StartNew();
        var factory = Engines.Create(engine, variant, framework, o, extra, out var sidecar);
        var compileMs = init.Elapsed.TotalMilliseconds;

        var ready = new CountdownEvent(threads);
        var done = new CountdownEvent(threads);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var teardown = new ManualResetEventSlim();
        var firstMs = new double[threads];
        var counts = new long[threads];
        var totals = new long[threads]; // every render, warmup included: the denominator of engine heap growth
        var heapInit = new long[threads];
        var heapEnd = new long[threads];
        var lastOutput = new string?[threads];
        Exception? error = null;
        s_phase = firstOnly ? 2 : 0;

        // One loop for both kinds of worker. With an embedded engine every await completes synchronously, so the loop never leaves
        // its dedicated thread; with a sidecar it is a plain async caller on the thread pool, as in the real gateway.
        async Task Loop(int id, IRenderer r)
        {
            var t = Stopwatch.GetTimestamp();
            await r.RenderAsync();
            totals[id]++;
            firstMs[id] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Check(r.Last(), golden, page.Name, raw);
            var buffer = latencies[id];
            long n = 0;
            while (Volatile.Read(ref s_phase) < 2)
            {
                var phase = Volatile.Read(ref s_phase);
                t = Stopwatch.GetTimestamp();
                await r.RenderAsync();
                totals[id]++;
                if (phase == 1)
                {
                    buffer[n % buffer.Length] = (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(t).Ticks * 100);
                    n++;
                }
            }
            counts[id] = n;
            lastOutput[id] = r.Last();
        }

        void Fail(Exception ex)
        {
            Interlocked.CompareExchange(ref error, ex, null);
            Volatile.Write(ref s_phase, 2);
        }

        var workers = new Thread[sidecar is null ? threads : 0];
        var callers = new Task[sidecar is null ? 0 : threads];
        for (var w = 0; w < threads; w++)
        {
            var id = w;
            if (sidecar is not null)
            {
                heapInit[id] = heapEnd[id] = -1;
                callers[w] = Task.Run(async () =>
                {
                    try
                    {
                        ready.Signal();
                        await start.Task;
                        await Loop(id, new SidecarCaller(sidecar, page));
                    }
                    catch (Exception ex) { Fail(ex); }
                    finally { done.Signal(); }
                });
                continue;
            }
            workers[w] = new Thread(() =>
            {
                IEngine? e = null;
                var signalled = false;
                try
                {
                    e = factory();
                    heapInit[id] = e.Heap;
                    ready.Signal();
                    signalled = true;
                    start.Task.Wait();
                    Loop(id, new EngineRenderer(e, page)).GetAwaiter().GetResult();
                    heapEnd[id] = e.Heap;
                }
                catch (Exception ex)
                {
                    Fail(ex);
                    try { heapEnd[id] = e?.Heap ?? -1; } catch (Exception) { heapEnd[id] = -1; }
                }
                finally
                {
                    if (!signalled) ready.Signal();
                    done.Signal();
                    teardown.Wait();
                    e?.Dispose();
                }
            }, 16 << 20) { IsBackground = true, Name = "render-" + w };
            workers[w].Start();
        }

        ready.Wait();
        var initMs = init.Elapsed.TotalMilliseconds;
        var pids = sidecar?.Pids ?? [];
        if (sidecar is not null) extra["child_cpus"] = string.Join(' ', pids.Select(Proc.Cpus).Distinct());
        var rssAfterInit = TotalRss(pids);
        start.SetResult();
        double rssAfterWarmup = 0, seconds = 0;
        long cpuSelf = 0, cpuChild = 0, sysSelf = 0, sysChild = 0, allocated = 0;
        if (!firstOnly)
        {
            SleepUnlessFailed(warmup, ref error);
            rssAfterWarmup = TotalRss(pids);
            var cpuSelf0 = Proc.Cpu(Environment.ProcessId);
            var cpuChild0 = pids.Sum(Proc.Cpu);
            var sysSelf0 = Proc.Sys(Environment.ProcessId);
            var sysChild0 = pids.Sum(Proc.Sys);
            var alloc0 = GC.GetTotalAllocatedBytes(precise: false);
            var t0 = Stopwatch.GetTimestamp();
            Volatile.Write(ref s_phase, 1);
            SleepUnlessFailed(measure, ref error);
            Volatile.Write(ref s_phase, 2);
            done.Wait();
            seconds = Stopwatch.GetElapsedTime(t0).TotalSeconds;
            allocated = GC.GetTotalAllocatedBytes(precise: false) - alloc0;
            cpuSelf = Proc.Cpu(Environment.ProcessId) - cpuSelf0;
            cpuChild = pids.Sum(Proc.Cpu) - cpuChild0;
            sysSelf = Proc.Sys(Environment.ProcessId) - sysSelf0;
            sysChild = pids.Sum(Proc.Sys) - sysChild0;
        }
        done.Wait();
        if (firstOnly && error is null) { Console.Out.WriteLine("first-render-done"); Console.Out.Flush(); } // `cold` stops its clock here
        var rssAfter = TotalRss(pids);
        var peak = (Proc.Mem(Environment.ProcessId).Hwm + pids.Sum(p => Proc.Mem(p).Hwm)) / 1024.0;
        var childRss = pids.Sum(p => Proc.Mem(p).Rss) / 1024.0;
        teardown.Set();
        foreach (var t in workers) t.Join();
        sidecar?.Dispose();
        if (engine.StartsWith("quickjs", StringComparison.Ordinal)) extra["leftover_jobs"] = QuickJs.LeftoverJobs;

        // The last render of every worker must still match: catches state leaking between renders in reuse mode.
        if (error is null)
        {
            try { foreach (var output in lastOutput) if (output is not null) Check(output, golden, page.Name + " (last render)", raw); }
            catch (HarnessException ex) { error = ex; }
        }

        var heapKnown = heapInit.All(h => h >= 0) && heapEnd.All(h => h >= 0);
        var line = new JsonObject
        {
            ["kind"] = firstOnly ? "first" : "run",
            ["status"] = error is null ? "ok" : "error",
            ["engine"] = engine,
            ["variant"] = variant,
            ["framework"] = framework,
            ["page"] = page.Name,
            ["threads"] = threads,
            ["instances"] = sidecar is null ? null : pids.Length,
            ["server_gc"] = GCSettings.IsServerGC,
            ["renders_total"] = totals.Sum(),
            ["engine_heap_after_init_mib"] = heapKnown ? R(heapInit.Sum() / 1048576.0) : null,
            ["engine_heap_after_mib"] = heapKnown && !firstOnly ? R(heapEnd.Sum() / 1048576.0) : null,
            ["engine_heap_growth_bytes_per_render"] = heapKnown && !firstOnly && totals.Sum() > 0 ? Math.Round((double)(heapEnd.Sum() - heapInit.Sum()) / totals.Sum()) : null,
            ["loadavg_before"] = double.Parse(loadavg),
            ["tag"] = o.Str("tag", ""),
            ["extra"] = extra,
            ["at"] = DateTime.UtcNow.ToString("o"),
        };
        if (error is not null)
        {
            // A failed cell still leaves a measured row (renders done, heap growth) for the matrix, then exits non-zero.
            var message = error is HarnessException ? error.Message : $"{engine}/{variant} failed: {error}";
            line["error"] = message[..Math.Min(2000, message.Length)];
            Console.Out.WriteLine(line.ToJsonString());
            Console.Out.Flush();
            throw error as HarnessException ?? new HarnessException(message);
        }

        var renders = counts.Sum();
        var all = new List<int>();
        for (var i = 0; i < threads; i++) all.AddRange(latencies[i].AsSpan(0, (int)Math.Min(counts[i], cap)).ToArray());
        all.Sort();
        double Pct(double p) => all.Count == 0 ? 0 : all[Math.Min(all.Count - 1, (int)Math.Ceiling(p * all.Count) - 1)] / 1000.0;
        var metrics = new JsonObject
        {
            ["warmup_s"] = firstOnly ? 0 : warmup,
            ["measure_s"] = firstOnly ? 0 : Math.Round(seconds, 3),
            ["renders"] = renders,
            ["samples"] = all.Count,
            ["p50_us"] = R(Pct(0.50)),
            ["p95_us"] = R(Pct(0.95)),
            ["p99_us"] = R(Pct(0.99)),
            ["mean_us"] = R(all.Count == 0 ? 0 : all.Average() / 1000.0),
            ["renders_per_s"] = R(seconds > 0 ? renders / seconds : 0),
            ["cpu_us_per_render"] = Per(cpuSelf + cpuChild, renders),
            ["cpu_self_us_per_render"] = Per(cpuSelf, renders),
            ["cpu_child_us_per_render"] = sidecar is null ? null : Per(cpuChild, renders),
            ["cpu_self_sys_us_per_render"] = Per(sysSelf, renders),
            ["cpu_child_sys_us_per_render"] = sidecar is null ? null : Per(sysChild, renders),
            ["alloc_bytes_per_render"] = renders == 0 ? null : Math.Round((double)allocated / renders),
            ["rss_before_init_mib"] = R(rssBeforeInit / 1024.0),
            ["rss_after_init_mib"] = R(rssAfterInit),
            ["rss_after_warmup_mib"] = firstOnly ? null : R(rssAfterWarmup),
            ["rss_peak_mib"] = R(peak),
            ["rss_after_mib"] = R(rssAfter),
            ["child_rss_after_mib"] = sidecar is null ? null : R(childRss),
            ["compile_ms"] = R(compileMs),
            ["init_ms"] = R(initMs),
            ["first_render_ms"] = R(firstMs.Max()),
            ["process_uptime_ms"] = R((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds),
            ["out_bytes"] = Encoding.UTF8.GetByteCount(golden),
            ["sha256"] = Sha(golden),
            ["parity"] = "ok",
        };
        foreach (var (key, value) in metrics.ToArray()) { metrics.Remove(key); line[key] = value; }
        Console.Out.WriteLine(line.ToJsonString());
        Console.Out.Flush();
        return 0;
    }

    // Renders one engine/variant N times on one dedicated thread, recording the engine heap at each checkpoint (default 1000,5000):
    // turns a reuse-mode leak into a measured row. Exits 3 (with the row) if the engine fails first, e.g. at its memory limit.
    public static int Leak(Opt o)
    {
        var engine = o.Req("engine");
        var variant = o.Str("variant", "reuse");
        var framework = o.Str("framework", "react");
        var page = LoadPage(o.Req("page"));
        var golden = LoadGolden(framework, page.Name);
        var checkpoints = o.Str("checkpoints", "1000,5000").Split(',').Select(long.Parse).Order().ToArray();
        var extra = new JsonObject();
        var factory = Engines.Create(engine, variant, framework, o, extra, out var sidecar);
        if (sidecar is not null) { sidecar.Dispose(); throw new HarnessException("leak: embedded engines only", 64); }
        var heaps = new JsonObject();
        long renders = 0, heapInit = -1;
        string? error = null;
        var thread = new Thread(() =>
        {
            using var e = factory();
            heapInit = e.Heap;
            string output = "";
            try
            {
                foreach (var c in checkpoints)
                {
                    for (; renders < c; renders++) output = e.Render(page);
                    heaps[c.ToString(CultureInfo.InvariantCulture)] = e.Heap;
                }
                Check(output, golden, page.Name + " (last render)", o.Int("raw-output", 0) == 1);
            }
            catch (Exception ex) { error = ex.Message; heaps[$"failed_at_{renders}"] = e.Heap; }
        }, 16 << 20);
        thread.Start();
        thread.Join();
        var first = checkpoints[0].ToString(CultureInfo.InvariantCulture);
        var last = checkpoints[^1].ToString(CultureInfo.InvariantCulture);
        var line = new JsonObject
        {
            ["kind"] = "leak",
            ["status"] = error is null ? "ok" : "error",
            ["engine"] = engine,
            ["variant"] = variant,
            ["framework"] = framework,
            ["page"] = page.Name,
            ["renders_total"] = renders,
            ["heap_init_bytes"] = heapInit,
            ["heap_bytes_at"] = heaps,
            ["growth_bytes_per_render"] = heaps.ContainsKey(first) && heaps.ContainsKey(last) && checkpoints.Length > 1
                ? Math.Round((double)(heaps[last]!.GetValue<long>() - heaps[first]!.GetValue<long>()) / (checkpoints[^1] - checkpoints[0])) : null,
            ["rss_after_mib"] = R(Proc.Mem(Environment.ProcessId).Rss / 1024.0),
            ["error"] = error,
            ["tag"] = o.Str("tag", ""),
            ["extra"] = extra,
            ["at"] = DateTime.UtcNow.ToString("o"),
        };
        Console.Out.WriteLine(line.ToJsonString());
        return error is null ? 0 : 3;
    }

    private static void SleepUnlessFailed(double seconds, ref Exception? error)
    {
        var until = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < until && Volatile.Read(ref error) is null) Thread.Sleep(20);
    }

    private static double TotalRss(int[] pids) => (Proc.Mem(Environment.ProcessId).Rss + pids.Sum(p => Proc.Mem(p).Rss)) / 1024.0;
    private static double R(double v) => Math.Round(v, 1);
    private static double? Per(long cpuMicros, long renders) => renders == 0 ? null : R((double)cpuMicros / renders);

    public static Page LoadPage(string name)
    {
        var path = Path.Combine(Root, "pages", name + ".json");
        if (!File.Exists(path)) throw new HarnessException($"no page fixture {path}", 64);
        var json = File.ReadAllText(path).Trim();
        return new Page(name, json, Encoding.UTF8.GetBytes(json));
    }

    private static string LoadGolden(string framework, string page)
    {
        var path = Path.Combine(Root, "pages", "golden", framework, page + ".html");
        return File.Exists(path) ? File.ReadAllText(path) : throw new HarnessException($"no golden output {path}; run `golden --framework {framework}` first", 64);
    }

    // Normalized output: head tags joined by newlines, a marker, then the body. Independent of how the engine escapes its JSON.
    public static string Normalize(string output)
    {
        using var doc = JsonDocument.Parse(output);
        var head = doc.RootElement.GetProperty("head").EnumerateArray().Select(x => x.GetString());
        return string.Join("\n", head) + "\n<!--inertia-body-->\n" + doc.RootElement.GetProperty("body").GetString();
    }

    public static string Sha(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    private static void Check(string output, string golden, string what, bool raw)
    {
        string normalized;
        try { normalized = raw ? output : Normalize(output); }
        catch (Exception ex) { throw new HarnessException($"parity: {what}: output is not {{head, body}} JSON ({ex.Message}): {output[..Math.Min(300, output.Length)]}", 2); }
        if (normalized == golden) return;
        var i = 0;
        while (i < normalized.Length && i < golden.Length && normalized[i] == golden[i]) i++;
        string Around(string s) => s.Substring(Math.Max(0, i - 80), Math.Min(s.Length, i + 80) - Math.Max(0, i - 80));
        throw new HarnessException($"parity: {what}: sha256 {Sha(normalized)} != golden {Sha(golden)}; lengths {normalized.Length} vs {golden.Length}; " +
            $"first difference at char {i}\n  got:    ...{Around(normalized)}...\n  golden: ...{Around(golden)}...", 2);
    }

    public static int Cold(Opt o, string[] args)
    {
        var samples = o.Int("samples", 5);
        var childArgs = new List<string>();
        for (var i = 0; i < args.Length; i += 2)
            if (args[i] != "--samples") { childArgs.Add(args[i]); childArgs.Add(args[i + 1]); }
        var exe = Environment.ProcessPath!;
        var prefix = Path.GetFileNameWithoutExtension(exe) == "dotnet" ? new[] { typeof(Harness).Assembly.Location } : [];
        var cold = new List<double>();
        var children = new List<JsonNode>();
        for (var s = 0; s < samples; s++)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true };
            foreach (var a in prefix.Append("first").Concat(childArgs)) psi.ArgumentList.Add(a);
            var sw = Stopwatch.StartNew();
            using var p = Process.Start(psi)!;
            var marker = p.StandardOutput.ReadLine();
            var ms = sw.Elapsed.TotalMilliseconds;
            var lineText = p.StandardOutput.ReadLine();
            p.WaitForExit();
            if (marker != "first-render-done") lineText = null;
            if (p.ExitCode != 0 || lineText is null) throw new HarnessException($"cold sample {s} failed with exit code {p.ExitCode}", p.ExitCode == 0 ? 3 : p.ExitCode);
            cold.Add(ms);
            children.Add(JsonNode.Parse(lineText)!);
        }
        double Median(IEnumerable<double> v) { var a = v.Order().ToArray(); return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2; }
        double Field(string name) => Median(children.Select(c => c![name]!.GetValue<double>()));
        var first = children[0]!;
        var line = new JsonObject
        {
            ["kind"] = "cold",
            ["engine"] = first["engine"]!.GetValue<string>(),
            ["variant"] = first["variant"]!.GetValue<string>(),
            ["framework"] = first["framework"]!.GetValue<string>(),
            ["page"] = first["page"]!.GetValue<string>(),
            ["threads"] = 1,
            ["samples"] = samples,
            ["cold_ms_median"] = Math.Round(Median(cold), 1),
            ["cold_ms_min"] = Math.Round(cold.Min(), 1),
            ["cold_ms_max"] = Math.Round(cold.Max(), 1),
            ["cold_ms"] = new JsonArray([.. cold.Select(c => (JsonNode)Math.Round(c, 1))]),
            ["init_ms_median"] = Math.Round(Field("init_ms"), 1),
            ["first_render_ms_median"] = Math.Round(Field("first_render_ms"), 1),
            ["rss_after_first_mib_median"] = Math.Round(Field("rss_after_mib"), 1),
            ["sha256"] = first["sha256"]!.GetValue<string>(),
            ["parity"] = "ok",
            ["loadavg_before"] = first["loadavg_before"]!.GetValue<double>(),
            ["tag"] = o.Str("tag", ""),
            ["at"] = DateTime.UtcNow.ToString("o"),
        };
        Console.Out.WriteLine(line.ToJsonString());
        return 0;
    }

    public static int Golden(Opt o)
    {
        var framework = o.Str("framework", "react");
        var dir = Path.Combine(Root, "pages", "golden", framework);
        Directory.CreateDirectory(dir);
        using var sidecar = new Sidecar(o.Str("exe", "node"), [], Engines.Bundle(framework, "ssr.mjs"), 1, o.Int("port", 13800));
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "pages"), "*.json").Order())
        {
            var page = LoadPage(Path.GetFileNameWithoutExtension(file));
            var a = Normalize(sidecar.Render(page));
            if (Normalize(sidecar.Render(page)) != a) throw new HarnessException($"golden: {page.Name} renders differently twice");
            File.WriteAllText(Path.Combine(dir, page.Name + ".html"), a);
            Console.Out.WriteLine($"{framework}/{page.Name}: {Encoding.UTF8.GetByteCount(a)} bytes sha256 {Sha(a)}");
        }
        return 0;
    }
}

static class Proc
{
    // /proc/<pid>/stat utime+stime(+cutime+cstime) in µs, assuming the usual 100 Hz clock tick.
    public static long Cpu(int pid)
    {
        var f = Stat(pid);
        return (long.Parse(f[11]) + long.Parse(f[12]) + long.Parse(f[13]) + long.Parse(f[14])) * 10_000;
    }

    /// <summary>The kernel-mode part of <see cref="Cpu"/> (stime+cstime) in µs.</summary>
    public static long Sys(int pid)
    {
        var f = Stat(pid);
        return (long.Parse(f[12]) + long.Parse(f[14])) * 10_000;
    }

    private static string[] Stat(int pid)
    {
        var stat = File.ReadAllText($"/proc/{pid}/stat");
        return stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
    }

    /// <summary>The CPUs the process may run on (Cpus_allowed_list), e.g. to confirm taskset pinning reached a child.</summary>
    public static string Cpus(int pid) =>
        File.ReadLines($"/proc/{pid}/status").First(l => l.StartsWith("Cpus_allowed_list:", StringComparison.Ordinal))[18..].Trim();

    /// <summary>VmRSS and VmHWM in KiB.</summary>
    public static (long Rss, long Hwm) Mem(int pid)
    {
        long rss = 0, hwm = 0;
        foreach (var l in File.ReadLines($"/proc/{pid}/status"))
        {
            if (l.StartsWith("VmRSS:", StringComparison.Ordinal)) rss = long.Parse(l[6..^2].Trim());
            else if (l.StartsWith("VmHWM:", StringComparison.Ordinal)) hwm = long.Parse(l[6..^2].Trim());
        }
        return (rss, hwm);
    }
}

static class Engines
{
    public static string Bundle(string framework, string file)
    {
        var path = Path.Combine(Harness.Root, "dist", framework, file);
        return File.Exists(path) ? path : throw new HarnessException($"missing {path}; build the client first (RUNBOOK.md)", 64);
    }

    /// <summary>Does the once-per-process work (load, compile, spawn) and returns a per-worker engine factory, called on the worker thread.</summary>
    public static Func<IEngine> Create(string engine, string variant, string framework, Opt o, JsonObject extra, out Sidecar? sidecar)
    {
        sidecar = null;
        var timeoutMs = o.Int("timeout-ms", 5000);
        // --raw-output 1 calls renderInertiaPageRaw, which returns the normalized text instead of JSON.stringify({head, body}).
        var function = o.Int("raw-output", 0) == 1 ? "renderInertiaPageRaw" : "renderInertiaPage";
        switch (engine, variant)
        {
            case ("quickjs" or "quickjs-ng", "reuse" or "fresh-bytecode" or "fresh-source"):
            {
                var lib = o.Str("lib", Path.Combine(Harness.Root, "native", "out", engine == "quickjs" ? "libqjs-bellard.so" : "libqjs-ng.so"));
                if (!lib.Contains('/')) lib = Path.Combine(Harness.Root, "native", "out", lib);
                QuickJs.Use(lib);
                extra["lib"] = Path.GetFileName(lib);
                var source = File.ReadAllBytes(Bundle(framework, "embedded.js"));
                var sourceZ = new byte[source.Length + 1];
                source.CopyTo(sourceZ, 0);
                var sw = Stopwatch.StartNew();
                var bytecode = QuickJs.Compile(sourceZ);
                extra["bytecode_bytes"] = bytecode.Length;
                extra["bytecode_compile_ms"] = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
                // --gc-threshold: JS_SetGCThreshold in bytes (-1 = never run the cycle collector automatically); default: the engine's own.
                var threshold = o.Str("gc-threshold", "");
                var settings = new QuickJsSettings((nuint)o.Int("mem-limit-mib", 512) << 20, timeoutMs, o.Int("gc-every", 0),
                    threshold == "" ? null : threshold == "-1" ? nuint.MaxValue : nuint.Parse(threshold), function);
                extra["gc_every"] = settings.GcEvery;
                extra["gc_threshold"] = threshold == "" ? "default" : threshold;
                QuickJs.LeftoverJobs = 0;
                return variant switch
                {
                    "reuse" => () => new QuickJs(bytecode, true, fresh: false, settings),
                    "fresh-bytecode" => () => new QuickJs(bytecode, true, fresh: true, settings),
                    _ => () => new QuickJs(sourceZ, false, fresh: true, settings),
                };
            }
            case ("jint", "reuse" or "fresh"):
            {
                var script = Engine.PrepareScript(File.ReadAllText(Bundle(framework, "embedded.js")));
                return () => new JintEngine(script, variant == "fresh", timeoutMs, function);
            }
            case ("v8", "reuse" or "fresh"):
            {
                var source = File.ReadAllText(Bundle(framework, "embedded.js"));
                return () => new V8Engine(source, variant == "fresh", function);
            }
            case ("sidecar", _):
            {
                var exe = o.Str("exe", variant);
                var exeArgs = o.Str("exe-args", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                extra["exe"] = exe;
                extra["exe_args"] = string.Join(' ', exeArgs);
                var s = sidecar = new Sidecar(exe, exeArgs, Bundle(framework, "ssr.mjs"), o.Int("instances", 1), o.Int("port", 13800));
                return () => throw new InvalidOperationException("sidecar runs async callers, not per-thread engines");
            }
            default:
                throw new HarnessException($"unknown engine/variant {engine}/{variant} (quickjs|quickjs-ng: reuse|fresh-bytecode|fresh-source; jint|v8: reuse|fresh; sidecar: node|bun)", 64);
        }
    }
}

sealed record QuickJsSettings(nuint MemoryLimit, int TimeoutMs, int GcEvery, nuint? GcThreshold, string Function);

sealed class QuickJs : IEngine
{
    private const string Lib = "qjsbridge";
    public static long LeftoverJobs;
    private static string? s_path;
    private readonly nint _runtime;
    private readonly nint _context;
    private readonly byte[] _code;
    private readonly bool _bytecode, _fresh;
    private readonly QuickJsSettings _settings;
    private long _renders;

    public QuickJs(byte[] code, bool bytecode, bool fresh, QuickJsSettings settings)
    {
        (_code, _bytecode, _fresh, _settings) = (code, bytecode, fresh, settings);
        _runtime = qb_runtime_new(settings.MemoryLimit, 8 << 20);
        if (settings.GcThreshold is { } threshold) qb_set_gc_threshold(_runtime, threshold);
        if (!fresh) _context = NewContext();
    }

    public static void Use(string path)
    {
        if (!File.Exists(path)) throw new HarnessException($"missing {path}; run build-native.sh", 64);
        s_path = path;
        NativeLibrary.SetDllImportResolver(typeof(QuickJs).Assembly, (name, _, _) => name == Lib ? NativeLibrary.Load(s_path) : 0);
    }

    public static byte[] Compile(byte[] sourceZ)
    {
        var rt = qb_runtime_new(0, 8 << 20);
        try
        {
            var p = qb_compile(rt, sourceZ, (nuint)(sourceZ.Length - 1), out var n);
            if (p == 0) throw new HarnessException("QuickJS compile failed: " + Marshal.PtrToStringUTF8(qb_error(rt)));
            var bytes = new byte[(int)n];
            Marshal.Copy(p, bytes, 0, bytes.Length);
            qb_free(p);
            return bytes;
        }
        finally { qb_runtime_free(rt); }
    }

    private nint NewContext()
    {
        var c = qb_context_new(_runtime, _code, (nuint)(_bytecode ? _code.Length : _code.Length - 1), _bytecode ? 1 : 0, _settings.Function);
        return c != 0 ? c : throw new HarnessException("QuickJS load failed: " + Marshal.PtrToStringUTF8(qb_error(_runtime)));
    }

    public string Render(Page page)
    {
        var c = _fresh ? NewContext() : _context;
        try
        {
            var p = qb_render(c, page.Utf8, (nuint)page.Utf8.Length, _settings.TimeoutMs, out var n, out var leftover);
            if (leftover != 0) Interlocked.Add(ref LeftoverJobs, leftover);
            if (p == 0) throw new HarnessException("QuickJS render failed: " + Marshal.PtrToStringUTF8(qb_error(_runtime)));
            try { return Marshal.PtrToStringUTF8(p, (int)n); }
            finally { qb_release(c, p); }
        }
        finally
        {
            if (_fresh) qb_context_free(c);
            if (_settings.GcEvery > 0 && ++_renders % _settings.GcEvery == 0) qb_gc(_runtime);
        }
    }

    public long Heap => qb_memory(_runtime);

    public void Dispose()
    {
        if (_context != 0) qb_context_free(_context);
        qb_runtime_free(_runtime);
    }

    [DllImport(Lib)] private static extern nint qb_runtime_new(nuint memoryLimit, nuint maxStack);
    [DllImport(Lib)] private static extern void qb_runtime_free(nint runtime);
    [DllImport(Lib)] private static extern void qb_gc(nint runtime);
    [DllImport(Lib)] private static extern long qb_memory(nint runtime);
    [DllImport(Lib)] private static extern nint qb_error(nint runtime);
    [DllImport(Lib)] private static extern nint qb_compile(nint runtime, byte[] source, nuint length, out nuint outLength);
    [DllImport(Lib)] private static extern void qb_free(nint p);
    [DllImport(Lib)] private static extern nint qb_context_new(nint runtime, byte[] code, nuint length, int isBytecode, [MarshalAs(UnmanagedType.LPUTF8Str)] string function);
    [DllImport(Lib)] private static extern void qb_set_gc_threshold(nint runtime, nuint threshold);
    [DllImport(Lib)] private static extern void qb_context_free(nint context);
    [DllImport(Lib)] private static extern nint qb_render(nint context, byte[] json, nuint length, int timeoutMs, out nuint outLength, out int leftoverJobs);
    [DllImport(Lib)] private static extern void qb_release(nint context, nint p);
}

sealed class JintEngine : IEngine
{
    private readonly Prepared<Acornima.Ast.Script> _script;
    private readonly bool _fresh;
    private readonly int _timeoutMs;
    private readonly string _function;
    private readonly Engine? _engine;

    public JintEngine(Prepared<Acornima.Ast.Script> script, bool fresh, int timeoutMs, string function)
    {
        (_script, _fresh, _timeoutMs, _function) = (script, fresh, timeoutMs, function);
        if (!fresh) _engine = NewEngine();
    }

    private Engine NewEngine()
    {
        var e = new Engine(o => o.TimeoutInterval(TimeSpan.FromMilliseconds(_timeoutMs)));
        e.Execute(_script);
        return e;
    }

    public string Render(Page page)
    {
        var e = _engine ?? NewEngine();
        try
        {
            e.Constraints.Reset(); // the timeout counts per render, not since the engine was created
            return e.Invoke(_function, page.Json).UnwrapIfPromise().AsString();
        }
        finally { if (_fresh) e.Dispose(); }
    }

    public long Heap => -1;
    public void Dispose() => _engine?.Dispose();
}

sealed class V8Engine : IEngine
{
    private readonly V8Runtime? _runtime;
    private readonly V8Script? _script;
    private readonly V8ScriptEngine? _engine;
    private readonly string _function;

    public V8Engine(string source, bool fresh, string function)
    {
        _function = function;
        if (fresh)
        {
            _runtime = new V8Runtime();
            _script = _runtime.Compile("embedded.js", source);
        }
        else
        {
            _engine = new V8ScriptEngine();
            _engine.Execute("embedded.js", source);
        }
    }

    public string Render(Page page)
    {
        var e = _engine ?? _runtime!.CreateScriptEngine();
        try
        {
            if (_engine is null) e.Execute(_script);
            return (string)e.Invoke(_function, page.Json).ToTask().GetAwaiter().GetResult();
        }
        finally { if (_engine is null) e.Dispose(); }
    }

    public long Heap => (long)(_engine?.GetRuntimeHeapInfo().UsedHeapSize ?? _runtime!.GetHeapInfo().UsedHeapSize);

    public void Dispose()
    {
        _engine?.Dispose();
        _script?.Dispose();
        _runtime?.Dispose();
    }
}

// N sidecar processes (node/bun running the stock ssr.mjs), each on its own port via INERTIA_SSR_PORT as SsrNodeProcess starts them,
// driven over loopback HTTP with a SocketsHttpHandler configured like SsrHttpTransport. Requests go to the least-busy instance.
sealed class Sidecar : IDisposable
{
    private static readonly MediaTypeHeaderValue JsonType = new("application/json") { CharSet = "utf-8" };
    private readonly Process[] _processes;
    private readonly Uri[] _render;
    private readonly int[] _inFlight;
    private readonly HttpClient _client;
    private int _next;

    public Sidecar(string exe, string[] exeArgs, string bundle, int instances, int basePort)
    {
        _client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(5),
        });
        _processes = new Process[instances];
        _render = new Uri[instances];
        _inFlight = new int[instances];
        for (var i = 0; i < instances; i++)
        {
            var port = basePort + i;
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(bundle)!,
            };
            foreach (var a in exeArgs) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add(bundle);
            psi.Environment["NODE_ENV"] = "production";
            psi.Environment["INERTIA_SSR_PORT"] = port.ToString(CultureInfo.InvariantCulture);
            var p = _processes[i] = Process.Start(psi) ?? throw new HarnessException($"could not start {exe}");
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) Console.Error.WriteLine($"[{exe}:{port}] {e.Data}"); };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) Console.Error.WriteLine($"[{exe}:{port}] {e.Data}"); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _render[i] = new Uri($"http://127.0.0.1:{port}/render");
        }
        Pids = [.. _processes.Select(p => p.Id)];
        var deadline = Stopwatch.StartNew();
        for (var i = 0; i < instances; i++)
        {
            while (true)
            {
                if (_processes[i].HasExited) throw new HarnessException($"{exe} on port {basePort + i} exited with {_processes[i].ExitCode}");
                try
                {
                    using var r = _client.GetAsync(new Uri(_render[i], "/health")).GetAwaiter().GetResult();
                    if (r.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException) { }
                if (deadline.Elapsed > TimeSpan.FromSeconds(30)) throw new HarnessException($"{exe} on port {basePort + i} not healthy after 30 s");
                Thread.Sleep(5);
            }
        }
    }

    public int[] Pids { get; private set; } = [];

    // Like SsrGateway.SendAsync: POST the UTF-8 page JSON, ResponseHeadersRead, then read the body into a pooled buffer (no string).
    // Returns the buffer (grown from the pool if needed; the caller keeps it for the next render) and the body length.
    public async ValueTask<(byte[] Buffer, int Length)> RenderAsync(Page page, byte[] buffer)
    {
        var n = _inFlight.Length;
        var best = Interlocked.Increment(ref _next) % n; // rotate the starting point so ties spread out
        if (best < 0) best += n;
        for (var k = 1; k < n; k++)
        {
            var i = (best + k) % n;
            if (Volatile.Read(ref _inFlight[i]) < Volatile.Read(ref _inFlight[best])) best = i;
        }
        Interlocked.Increment(ref _inFlight[best]);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _render[best]) { Content = new ReadOnlyMemoryContent(page.Utf8) };
            request.Content.Headers.ContentType = JsonType;
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var length = 0;
            while (true)
            {
                if (length == buffer.Length)
                {
                    var bigger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan(0, length).CopyTo(bigger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = bigger;
                }
                var read = await stream.ReadAsync(buffer.AsMemory(length)).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
            }
            if (!response.IsSuccessStatusCode)
                throw new HarnessException($"sidecar HTTP {(int)response.StatusCode}: {Encoding.UTF8.GetString(buffer, 0, Math.Min(500, length))}");
            return (buffer, length);
        }
        finally { Interlocked.Decrement(ref _inFlight[best]); }
    }

    public string Render(Page page)
    {
        var (buffer, length) = RenderAsync(page, ArrayPool<byte>.Shared.Rent(64 << 10)).AsTask().GetAwaiter().GetResult();
        try { return Encoding.UTF8.GetString(buffer, 0, length); }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    public void Dispose()
    {
        _client.Dispose();
        foreach (var p in _processes)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); p.WaitForExit(5000); }
            catch (InvalidOperationException) { }
            p.Dispose();
        }
    }
}

// One async caller loop's renderer: keeps its pooled response buffer between renders and decodes only when Last() is asked.
sealed class SidecarCaller(Sidecar sidecar, Page page) : IRenderer
{
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(64 << 10);
    private int _length;

    public async ValueTask RenderAsync() => (_buffer, _length) = await sidecar.RenderAsync(page, _buffer).ConfigureAwait(false);
    public string Last() => Encoding.UTF8.GetString(_buffer, 0, _length);
}
