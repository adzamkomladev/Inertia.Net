using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Inertia.Net.Benchmarks;

internal sealed record ValidationForm(ValidationItem[] Items);
internal sealed record ValidationItem(string Email);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ValidationForm))]
internal sealed partial class ValidationJson : JsonSerializerContext;

/// <summary>
/// Reproducers for the December 2026 performance review (docs/performance-review-main-2026-12-04.md). Each mode runs unchanged on
/// main and on a candidate. `blocks` = 0 runs setup and warm-up only, so `perf stat` deltas between 0 and N blocks isolate the loop.
/// </summary>
internal static class PerfReviewProbe
{
    public static async Task RunAsync(string[] args)
    {
        switch (args)
        {
            case ["vite", var mode, var blocks]: Vite(mode, int.Parse(blocks)); break;
            case ["page", var sequence, var blocks]: await PageAsync(sequence, int.Parse(blocks)); break;
            case ["pagebytes"]: await PageBytesAsync(); break;
            case ["validation", var blocks]: Validation(int.Parse(blocks)); break;
            case ["kestrel", var clients, var seconds, var pattern]: await KestrelAsync(int.Parse(clients), int.Parse(seconds), pattern); break;
            case ["vary", var shape, var blocks]: Vary(shape, int.Parse(blocks)); break;
            case ["output-vary", var blocks]: OutputVary(int.Parse(blocks)); break;
            case ["vary-shapes"]: await VaryShapesAsync(); break;
            case ["negotiate", var accept]: await NegotiateAsync(accept); break;
            case ["broadcast", var size, var blocks]: await BroadcastAsync(size, int.Parse(blocks)); break;
            case ["devtools", var recording, var kib, var redacted, var blocks]: await DevToolsAsync(recording, int.Parse(kib), redacted == "1", int.Parse(blocks)); break;
            default: throw new ArgumentException("Unknown perf-review mode: " + string.Join(' ', args));
        }
    }

    private static string Sha(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    private static void Validation(int blocks)
    {
        var schema = ValidationJson.Default.ValidationForm;
        foreach (var count in new[] { 0, 1, 20, 100 })
        foreach (var filtered in new[] { false, true })
        {
            var errors = Enumerable.Range(0, count).ToDictionary(i => $"Items[{i}].Email", _ => new[] { "invalid" });
            var context = new DefaultHttpContext();
            context.Request.Headers[InertiaPrecognition.Header] = "true";
            if (filtered) context.Request.Headers[InertiaPrecognition.ValidateOnlyHeader] = "items.0.email";
            void Build() => GC.KeepAlive(InertiaPrecognition.Result(context, errors, JsonNamingPolicy.CamelCase, schema));
            for (var i = 0; i < 1000; i++) Build();
            for (var i = 0; i < blocks; i++) Block($"validation/{count}/{filtered}", count >= 20 ? 2000 : 20000, Build);
        }
    }

    private static void Report(string name, int calls, long allocated, TimeSpan elapsed, TimeSpan cpu) =>
        Console.WriteLine($"{name}: {allocated / (double)calls:F1} B/call; elapsed {elapsed.TotalMicroseconds / calls:F3} us/call; cpu {cpu.TotalMicroseconds / calls:F3} us/call");

    private static void Block(string name, int calls, Action body)
    {
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < calls; i++) body();
        var elapsed = Stopwatch.GetElapsedTime(started);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        process.Refresh();
        Report(name, calls, bytes, elapsed, process.TotalProcessorTime - cpu);
    }

    // ---- 1. Vite tags across request paths ----
    private static void Vite(string mode, int blocks)
    {
        var root = Path.Combine(Path.GetTempPath(), "inertia-perf-vite-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "wwwroot", "build", ".vite"));
        File.WriteAllText(Path.Combine(root, "wwwroot", "build", ".vite", "manifest.json"),
            """{ "src/app.tsx": { "file": "assets/app-4f2a91c3.js", "src": "src/app.tsx", "isEntry": true, "css": ["assets/app-1c9b6e2d.css"] } }""");
        var options = new InertiaOptions();
        if (mode == "cdn") options.Vite.AssetBaseUrl = "https://cdn.example/build";
        var vite = new ViteAssets(Options.Create(options), new BenchHostEnvironment(root), TimeProvider.System);
        string[] entries = ["src/app.tsx"];
        var paths = mode == "single" ? 1 : 320;
        var contexts = Enumerable.Range(0, paths).Select(i => (HttpContext)new DefaultHttpContext { Request = { PathBase = mode == "single" ? "" : $"/t{i}" } }).ToArray();
        foreach (var context in contexts) vite.RenderTagsUtf8(context, entries);
        var target = contexts[mode == "single" ? 0 : 300];
        var bytes = vite.RenderTagsUtf8(target, entries);
        Console.WriteLine($"vite {mode}: target sha={Sha(bytes)} first sha={Sha(vite.RenderTagsUtf8(contexts[0], entries))} len={bytes.Length}");
        Console.WriteLine(Encoding.UTF8.GetString(bytes).TrimEnd());
        if (blocks == 0) return;
        Block($"vite {mode} warm", 50_000, () => vite.RenderTagsUtf8(target, entries));
        for (var b = 1; b <= blocks; b++) Block($"vite {mode} block {b}", 200_000, () => vite.RenderTagsUtf8(target, entries));
    }

    // ---- 2. Page buffers ----
    private static IServiceProvider PageServices() => BenchApp.CreateServices(o => o.Version = "1");

    private static readonly InertiaProps Small = new() { ["data"] = 1 };
    private static readonly InertiaProps Large = new() { ["data"] = Enumerable.Repeat(new string('x', 1024), 2048).ToArray() };
    private static InertiaProps Stable(int bytes) => new() { ["data"] = new string('y', bytes) };

    private static async Task PageAsync(string sequence, int blocks)
    {
        var services = PageServices();
        var writer = services.GetRequiredService<InertiaPageWriter>();
        var context = BenchApp.CreateContext(services, "/mix", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, "1"));
        var request = new InertiaRequest(context.Request.Headers);
        const string component = "Mixed";

        async Task<(long Allocated, int Length)> Render(InertiaProps props)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var task = writer.WritePageAsync(context, component, props, request, htmlSafe: false);
            if (!task.IsCompletedSuccessfully) throw new InvalidOperationException("Expected a synchronous render.");
            var buffer = task.Result;
            var length = buffer.WrittenMemory.Length;
            buffer.Dispose();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            await Task.CompletedTask;
            return (allocated, length);
        }

        for (var i = 0; i < 10; i++) await Render(Small);
        if (sequence == "dotted")
        {
            var props = new InertiaProps();
            for (var i = 0; i < 32; i++) props[$"account.settings.field{i}"] = i;
            using var sample = writer.WritePageAsync(context, component, props, request, htmlSafe: false).Result;
            Console.WriteLine($"dotted page: {Sha(sample.WrittenMemory.Span)}");
            Block("dotted warm", 2000, () => Render(props).GetAwaiter().GetResult());
            for (var b = 1; b <= blocks; b++) Block($"dotted block {b}", 10000, () => Render(props).GetAwaiter().GetResult());
            return;
        }
        if (sequence == "burst")
        {
            var (largeAllocated, largeLength) = await Render(Large);
            Console.WriteLine($"burst large: {largeLength} B page; {largeAllocated} B allocated");
            for (var i = 1; i <= 6; i++)
            {
                var hint = writer.InitialCapacity(component);
                var (allocated, length) = await Render(Small);
                Console.WriteLine($"burst small {i}: hint {hint}; {length} B page; {allocated} B allocated");
            }

            return;
        }

        InertiaProps[] pattern = sequence switch
        {
            "stable4k" => [Stable(4 * 1024)],
            "stable64k" => [Stable(64 * 1024)],
            "stable1m-" => [Stable(1024 * 1024 - 8 * 1024)],
            "stable1m+" => [Stable(1024 * 1024 + 64 * 1024)],
            _ => [.. sequence.Select(c => c == 'L' ? Large : Small)],
        };
        // One warm sequence, then `blocks` blocks of four measured sequences.
        foreach (var props in pattern) await Render(props);
        var gen2 = GC.CollectionCount(2);
        for (var b = 1; b <= blocks; b++)
        {
            long total = 0, renders = 0, output = 0;
            var started = Stopwatch.GetTimestamp();
            for (var repeat = 0; repeat < 4; repeat++)
                foreach (var props in pattern)
                {
                    var (allocated, length) = await Render(props);
                    total += allocated;
                    output += length;
                    renders++;
                }

            Console.WriteLine($"page {sequence} block {b}: {total / renders} B/render; output {output} B; {Stopwatch.GetElapsedTime(started).TotalMicroseconds / renders:F1} us/render");
        }

        if (blocks > 0) Console.WriteLine($"page {sequence}: gen2 collections {GC.CollectionCount(2) - gen2}");
    }

    // Exact output of tricky pages, JSON and HTML-safe, rendered in states where the hint is small, oversized and shrinking.
    private static async Task PageBytesAsync()
    {
        var services = PageServices();
        var writer = services.GetRequiredService<InertiaPageWriter>();
        var context = BenchApp.CreateContext(services, "/mix", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, "1"));
        var request = new InertiaRequest(context.Request.Headers);
        var tricky = new InertiaProps
        {
            ["escaped"] = "</script><!-- \"quoted\" \\ \u2028 \u0001 & '",
            ["unicode"] = "Zoë 日本語 🚀 ünïcödé",
            ["many"] = Enumerable.Range(0, 5000).Select(i => $"item {i} é<").ToArray(),
        };
        var huge = new InertiaProps { ["one"] = string.Concat(Enumerable.Repeat("é<🚀 x", 400_000)) };
        var many = new InertiaProps { ["many"] = Enumerable.Range(0, 300_000).Select(i => $"v{i}<é").ToArray() };
        var all = SHA256.Create();
        foreach (var html in new[] { false, true })
            foreach (var (name, props) in new[] { ("small", Small), ("tricky", tricky), ("huge", huge), ("small", Small), ("tricky", tricky), ("many", many), ("small", Small), ("large", Large), ("tricky", tricky), ("small", Small) })
            {
                using var buffer = await writer.WritePageAsync(context, "Bytes", props, request, html);
                var span = buffer.WrittenMemory.Span;
                all.TransformBlock(span.ToArray(), 0, span.Length, null, 0);
                Console.WriteLine($"pagebytes html={html} {name}: len={span.Length} sha={Sha(span)} nextHint={writer.InitialCapacity("Bytes")}");
            }

        all.TransformFinalBlock([], 0, 0);
        Console.WriteLine($"pagebytes all sha={Convert.ToHexString(all.Hash!)[..16]}");
    }

    // Kestrel replay of the mixed pattern with N clients: allocation/request, gen2, CPU/request, peak and settled RSS, closed-loop latency.
    private static async Task KestrelAsync(int clients, int seconds, string pattern)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(o => o.Listen(System.Net.IPAddress.Loopback, 0));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default));
        builder.Services.AddInertia(o => o.Version = "1");
        var app = builder.Build();
        app.UseInertia();
        app.MapGet("/mix/{kind}", (string kind) => Render("Mixed", kind == "L" ? Large : Small));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = clients }) { BaseAddress = new Uri(address) };
        http.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        http.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");

        async Task<int> Get(char kind)
        {
            using var response = await http.GetAsync("/mix/" + kind, HttpCompletionOption.ResponseHeadersRead);
            var body = await response.Content.ReadAsByteArrayAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"{response.StatusCode}");
            return body.Length;
        }

        // Warm-up and byte check.
        var lengths = new Dictionary<char, int>();
        foreach (var kind in "LS") lengths[kind] = await Get(kind);
        for (var i = 0; i < 3; i++) foreach (var kind in pattern) await Get(kind);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        await Task.Delay(500);
        var process = Process.GetCurrentProcess();
        process.Refresh();
        var idleRss = process.WorkingSet64;
        var peak = idleRss;
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var gen2 = GC.CollectionCount(2);
        var latencies = new List<double>[clients];
        var stop = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
        using var sampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                process.Refresh();
                peak = Math.Max(peak, process.WorkingSet64);
                try { await Task.Delay(20, sampling.Token); } catch (OperationCanceledException) { }
            }
        });
        var errors = 0;
        await Task.WhenAll(Enumerable.Range(0, clients).Select(c => Task.Run(async () =>
        {
            var mine = latencies[c] = [];
            var position = c % pattern.Length;
            while (Stopwatch.GetTimestamp() < stop)
            {
                var kind = pattern[position++ % pattern.Length];
                var started = Stopwatch.GetTimestamp();
                if (await Get(kind) != lengths[kind]) Interlocked.Increment(ref errors);
                mine.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        })));
        var requests = latencies.Sum(l => l.Count);
        var bytes = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        process.Refresh();
        var used = process.TotalProcessorTime - cpu;
        var collections = GC.CollectionCount(2) - gen2;
        await sampling.CancelAsync();
        await sampler;
        await Task.Delay(2000);
        process.Refresh();
        var settled = process.WorkingSet64;
        var all = latencies.SelectMany(l => l).Order().ToArray();
        Console.WriteLine($"kestrel clients={clients} pattern={pattern} gc={(System.Runtime.GCSettings.IsServerGC ? "server" : "workstation")}: L={lengths['L']} B S={lengths['S']} B; "
            + $"{requests} requests ({requests / (double)seconds:F0}/s), errors {errors}; {bytes / requests} B/request (client+server); gen2 {collections}; "
            + $"cpu {used.TotalMicroseconds / requests:F1} us/request; p50 {all[all.Length / 2]:F2} p95 {all[(int)(all.Length * 0.95)]:F2} p99 {all[(int)(all.Length * 0.99)]:F2} ms; "
            + $"rss idle {idleRss >> 20} peak {peak >> 20} settled+2s {settled >> 20} MiB");
        await app.StopAsync();
    }

    // ---- 3. Vary ----
    // The compressed output cache policy's request step for one Accept-Encoding value: B/op and instructions per request (this thread).
    private static async Task NegotiateAsync(string accept)
    {
        var services = BenchApp.CreateServices(configureServices: s => s.AddResponseCompression(o => o.EnableForHttps = true));
        var context = BenchApp.CreateContext(services, "/users", (InertiaHeaders.Inertia, "true"), ("Accept-Encoding", accept));
        var policy = new CompressedInertiaOutputPolicy();
        string? encoding = null;
        async Task Run()
        {
            context.Response.Headers.Clear();
            var output = new Microsoft.AspNetCore.OutputCaching.OutputCacheContext { HttpContext = context, AllowCacheLookup = true, AllowCacheStorage = true };
            await policy.CacheRequestAsync(output, CancellationToken.None);
            encoding = output.CacheVaryByRules.VaryByValues[CompressedInertiaOutputPolicy.EncodingKey];
        }

        for (var i = 0; i < 200_000; i++) await Run();
        using var counter = new HotProbe.InstructionCounter();
        const int n = 100_000;
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var before = counter.Read();
        for (var i = 0; i < n; i++) await Run();
        Console.WriteLine($"negotiate '{accept}' -> {encoding}: {(GC.GetAllocatedBytesForCurrentThread() - bytes) / n} B/op; {(counter.Read() - before) / n} instr/op");
    }

    private static void Vary(string shape, int blocks)
    {
        IHeaderDictionary headers = new HeaderDictionary();
        StringValues initial = shape switch
        {
            "empty" => StringValues.Empty,
            "accept-encoding" => "Accept-Encoding",
            "complete" => InertiaHeaders.PageVary,
            "origin" => "Origin",
            _ => throw new ArgumentException(shape),
        };
        headers.Vary = initial;
        InertiaHeaders.AppendPageVary(headers);
        Console.WriteLine($"vary {shape}: result \"{headers.Vary}\"");
        if (blocks == 0) return;
        Block($"vary {shape} warm", 50_000, () => { headers.Vary = initial; InertiaHeaders.AppendPageVary(headers); });
        for (var b = 1; b <= blocks; b++) Block($"vary {shape} block {b}", 500_000, () => { headers.Vary = initial; InertiaHeaders.AppendPageVary(headers); });
    }

    // Measure the storage policies and the middleware's final Vary check separately from compression and cache I/O.
    private static void OutputVary(int blocks)
    {
        var services = BenchApp.CreateServices();
        var common = new InertiaOutputCachePolicy();
        var negotiated = new CompressedInertiaOutputPolicy();
        foreach (var compressed in new[] { false, true })
        {
            var http = BenchApp.CreateContext(services, "/", (InertiaHeaders.Inertia, "true"));
            var context = new OutputCacheContext { HttpContext = http, AllowCacheStorage = true };
            context.CacheVaryByRules.HeaderNames = InertiaHeaders.PageVaryHeaders.Where(h => h != InertiaHeaders.Purpose).ToArray();
            http.Response.ContentType = "application/json; charset=utf-8";
            var headers = http.Response.Headers;
            if (compressed)
            {
                context.CacheVaryByRules.VaryByValues[CompressedInertiaOutputPolicy.EncodingKey] = "gzip";
                headers.ContentEncoding = "gzip";
                headers.Vary = "Accept-Encoding";
            }
            InertiaHeaders.AppendPageVary(headers);
            Measure("store", () =>
            {
                common.ServeResponseAsync(context, default).GetAwaiter().GetResult();
                if (compressed) negotiated.ServeResponseAsync(context, default).GetAwaiter().GetResult();
            });
            if (!context.AllowCacheStorage) throw new InvalidOperationException("The public response was rejected.");

            // A cache hit restores the same text, without preserving the page writer's string references.
            headers.Vary = headers.Vary.Select(value => new string(value.AsSpan())).ToArray();
            var restored = headers.Vary;
            Measure("hit", () => InertiaHeaders.AppendVary(headers));
            if (headers.Vary != restored) throw new InvalidOperationException("The cached Vary changed.");

            void Measure(string stage, Action action)
            {
                var name = $"{(compressed ? "compressed" : "plain")} {stage}";
                Block($"{name} warm", 50_000, action);
                for (var b = 1; b <= blocks; b++) Block($"{name} block {b}", 100_000, action);
            }
        }
    }

    // The Vary header each pipeline hands to InertiaResult (and to the middleware's 409 path), and the final response header.
    private static async Task VaryShapesAsync()
    {
        foreach (var pipeline in new[] { "none", "compression-before", "compression-after", "output-cache", "cors", "response-cache-attr" })
        {
            var seen = new List<string>();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(o => o.Listen(System.Net.IPAddress.Loopback, 0));
            builder.Services.AddInertia(o => o.Version = "1");
            builder.Services.AddResponseCompression(o => o.EnableForHttps = true);
            builder.Services.AddOutputCache(o => o.AddBasePolicy(p => p.Expire(TimeSpan.FromMinutes(1))));
            builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("https://client.example", "https://other.example")));
            var app = builder.Build();
            if (pipeline == "compression-before") app.UseResponseCompression();
            if (pipeline == "cors") app.UseCors();
            if (pipeline == "output-cache") app.UseOutputCache();
            app.Use((context, next) => { seen.Add("before-middleware:" + context.Response.Headers.Vary); return next(context); });
            app.UseInertia();
            if (pipeline == "compression-after") app.UseResponseCompression();
            app.MapGet("/page", async context =>
            {
                if (pipeline == "response-cache-attr") context.Response.Headers.Vary = "Accept-Language"; // what [ResponseCache(VaryByHeader)] sets before the action
                seen.Add("at-result:" + context.Response.Headers.Vary);
                await Render("Page", new InertiaProps { ["text"] = new string('x', 2000) }).ExecuteAsync(context);
            });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.None }) { BaseAddress = new Uri(address) };
            var finals = new List<string>();
            foreach (var (inertia, version) in new[] { (true, "1"), (false, ""), (true, "stale") })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/page");
                request.Headers.Add("Accept-Encoding", "gzip, br");
                request.Headers.Add("Origin", "https://client.example");
                if (inertia) { request.Headers.Add(InertiaHeaders.Inertia, "true"); request.Headers.Add(InertiaHeaders.Version, version); }
                using var response = await http.SendAsync(request);
                finals.Add($"{(int)response.StatusCode} {(inertia ? "inertia" : "html")}{(version == "stale" ? "-stale" : "")} final Vary=\"{string.Join(", ", response.Headers.Vary)}\"");
            }

            await app.StopAsync();
            Console.WriteLine($"[{pipeline}]");
            foreach (var group in seen.GroupBy(s => s)) Console.WriteLine($"  {group.Count()}x {group.Key}");
            foreach (var line in finals) Console.WriteLine("  " + line);
        }
    }

    // ---- 4. Broadcast props ----
    private static async Task BroadcastAsync(string size, int blocks)
    {
        var services = PageServices();
        var context = BenchApp.CreateContext(services, "/broadcast");
        var text = size switch { "small" => "x", "medium" => new string('m', 2900), "large" => new string('l', 100_000), _ => throw new ArgumentException(size) };
        InertiaProps Props() => new()
        {
            ["auth.user"] = Prop(() => "Ada"),
            ["orders.count"] = 3,
            ["text"] = text,
            ["async"] = Prop(async ct => { await Task.Yield(); return 7; }),
            ["sync"] = Prop(ct => ValueTask.FromResult(8)),
            ["rescued"] = Defer<int>(() => throw new InvalidOperationException()).Rescue(),
        };
        var props = Props();
        var first = await BroadcastPropsAsync(context, props);
        var second = await BroadcastPropsAsync(context, new InertiaProps { ["other"] = new string('z', 5000) });
        var raw = first.GetRawText();
        Console.WriteLine($"broadcast {size}: len={raw.Length} sha={Sha(Encoding.UTF8.GetBytes(raw))} prefix={raw[..Math.Min(raw.Length, 60)]} other={second.GetRawText().Length}");
        if (first.GetProperty("auth.user").GetString() != "Ada" || first.TryGetProperty("rescued", out _) || first.GetProperty("async").GetInt32() != 7)
            throw new InvalidOperationException("Broadcast element changed after pool reuse.");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        context.RequestAborted = cancelled.Token;
        try { await BroadcastPropsAsync(context, props); Console.WriteLine("broadcast cancellation: not thrown"); }
        catch (OperationCanceledException) { Console.WriteLine("broadcast cancellation: thrown"); }
        context.RequestAborted = CancellationToken.None;
        if (blocks == 0) return;
        // Without the async loader so the call completes synchronously and per-call allocation is exact.
        var syncProps = new InertiaProps { ["auth.user"] = Prop(() => "Ada"), ["orders.count"] = 3, ["text"] = text, ["sync"] = Prop(ct => ValueTask.FromResult(8)) };
        void Call()
        {
            var task = BroadcastPropsAsync(context, syncProps);
            if (!task.IsCompletedSuccessfully) throw new InvalidOperationException("Expected a synchronous broadcast.");
        }

        Block($"broadcast {size} warm", 20_000, Call);
        for (var b = 1; b <= blocks; b++) Block($"broadcast {size} block {b}", size == "large" ? 20_000 : 200_000, Call);
    }

    // ---- 6. DevTools detail recording ----
    private static async Task DevToolsAsync(string mode, int kib, bool redacted, int blocks)
    {
        if (mode is not ("on" or "off" or "capped")) throw new ArgumentException("Expected on, off or capped.");
        var recording = mode != "off";
        var services = BenchApp.CreateServices(o => o.Version = "1", s => s.AddInertiaDevTools(o =>
        {
            o.Enabled = recording;
            o.Authorize = _ => true;
            o.MaxResponseBytes = mode == "capped" ? 0 : 1024 * 1024;
        }));
        var recorder = services.GetRequiredService<DevToolsRecorder>();
        var context = BenchApp.CreateContext(services, "/devtools", (InertiaHeaders.Inertia, "true"), (InertiaHeaders.Version, "1"));
        // Nested arrays of objects; with `redacted` each row carries a sensitive field.
        var rowCount = Math.Max(1, kib * 1024 / (redacted ? 120 : 90));
        object Row(int i) => redacted
            ? new Dictionary<string, object?> { ["id"] = i, ["name"] = $"Row {i}", ["tags"] = new[] { "a", "b" }, ["apiToken"] = $"t-{i}-secret" }
            : new Dictionary<string, object?> { ["id"] = i, ["name"] = $"Row {i}", ["tags"] = new[] { "a", "b" }, ["note"] = $"n-{i}" };
        var props = new InertiaProps
        {
            ["title"] = "DevTools",
            ["rows"] = Enumerable.Range(0, rowCount).Select(Row).ToArray(),
            ["nested"] = new Dictionary<string, object?> { ["groups"] = new[] { new[] { Row(1), Row(2) }, new[] { Row(3) } } },
            ["password"] = "hidden",
        };
        var result = Render("DevTools", props);

        async Task Once()
        {
            context.Features.Set<DevToolsCapture>(null);
            context.Response.Headers.Clear();
            var capture = recorder.Begin(context);
            await result.ExecuteAsync(context);
            if (capture is not null) await recorder.CompleteAsync(context, capture, failed: false);
        }

        await Once();
        Console.WriteLine($"devtools recording={recording} kib={kib} redacted={redacted}: entries={recorder.Count} retained={recorder.RetainedBytes}");
        if (recording)
        {
            var capture = recorder.Begin(context)!;
            await result.ExecuteAsync(context);
            var page = capture.PageBytes;
            if ((mode == "capped") != (capture.PageJson is null)) throw new InvalidOperationException("Unexpected detail capture.");
            await recorder.CompleteAsync(context, capture, false);
            var entryContext = new DefaultHttpContext { RequestServices = services };
            entryContext.Request.RouteValues["id"] = capture.Id;
            entryContext.Response.Body = new MemoryStream();
            await recorder.GetEntryAsync(entryContext);
            var entry = ((MemoryStream)entryContext.Response.Body).ToArray();
            // serverTimingMs, timestamps and ids vary per run: hash the entry with those removed.
            var node = System.Text.Json.Nodes.JsonNode.Parse(entry)!.AsObject();
            node["__meta"]!.AsObject().Remove("serverTimingMs");
            node["__meta"]!.AsObject().Remove("timestamp");
            node["__meta"]!.AsObject().Remove("utime");
            node["__meta"]!.AsObject().Remove("id");
            node["http"]!["responseHeaders"]!.AsObject().Remove("x-inertia-devtools-id");
            node["http"]!["responseHeaders"]!.AsObject().Remove("x-inertia-devtools-parent-out");
            if (mode == "capped")
            {
                var metadata = Encoding.UTF8.GetByteCount(node["props"]!.ToJsonString());
                var work = Encoding.UTF8.GetByteCount(node["propWork"]!.ToJsonString());
                Console.WriteLine($"devtools MaxResponseBytes=0 props={metadata} B propWork={work} B truncated={node["propWorkTruncated"]}");
            }
            var stable = Encoding.UTF8.GetBytes(node.ToJsonString());
            Console.WriteLine($"devtools page={page} B entry={entry.Length} B entry-sha(stable)={Sha(stable)} leaks={(Encoding.UTF8.GetString(entry).Contains("secret", StringComparison.Ordinal) || Encoding.UTF8.GetString(entry).Contains("hidden", StringComparison.Ordinal))} "
                + $"propValueBytes={node["propValueBytes"]?.ToJsonString() ?? "null"}");
        }

        if (blocks == 0) return;
        var calls = kib >= 128 ? 400 : kib >= 32 ? 1500 : 20_000;
        for (var i = 0; i < calls / 10; i++) await Once();
        for (var b = 1; b <= blocks; b++)
        {
            var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < calls; i++) await Once();
            var elapsed = Stopwatch.GetElapsedTime(started);
            var bytes = GC.GetTotalAllocatedBytes(precise: true) - allocated;
            process.Refresh();
            Report($"devtools recording={recording} kib={kib} redacted={redacted} block {b}", calls, bytes, elapsed, process.TotalProcessorTime - cpu);
        }
    }
}
