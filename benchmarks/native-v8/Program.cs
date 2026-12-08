using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Inertia.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

internal static class Program
{
#if DIRECT
    [UnmanagedCallersOnly(EntryPoint = "run_benchmark")]
    public static unsafe int RunNative(nint* argv, nint init, nint create, nint render, nint free)
    {
        try
        {
            var args = new string[7];
            for (var i = 0; i < args.Length; i++) args[i] = Marshal.PtrToStringUTF8(argv[i])!;
            V8Engine.Bind(init, create, render, free);
            Main(args).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
#endif
    private static async Task Main(string[] args)
    {
        var (engine, framework, fixture) = (args[0], args[1], args[2]);
        var mode = RuntimeFeature.IsDynamicCodeCompiled ? "jit" : "aot";
        if (args[6] != mode) throw new InvalidOperationException($"Expected {args[6]}, running {mode}");
        int workers = int.Parse(args[3]), seconds = int.Parse(args[4]);
        var fixtures = Path.GetFullPath(args[5]);
        var bundle = Path.Join(fixtures, framework, "embedded.js");
        var page = File.ReadAllBytes(Path.Join(fixtures, "pages", fixture + ".json"));
        var expected = File.ReadAllText(Path.Join(fixtures, framework, fixture + ".html")).TrimEnd('\r', '\n');
        var parts = expected.Split("\n<!--inertia-body-->\n");
        var goldenHead = Encoding.UTF8.GetBytes(parts[0]);
        var goldenBody = Encoding.UTF8.GetBytes(parts[1]);
        var component = JsonDocument.Parse(page).RootElement.GetProperty("component").GetString()!;
        var url = Environment.GetEnvironmentVariable("BENCH_URL");
        var web = url is null ? null : WebApplication.CreateSlimBuilder();
        IHostApplicationBuilder builder = web is null ? Host.CreateApplicationBuilder() : web;
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true).SetMinimumLevel(LogLevel.Warning);
        builder.Services.Configure<ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        if (engine != "bare") builder.Services.AddInertia(o =>
        {
            var ssr = o.Ssr;
            ssr.Mode = SsrMode.Required;
            ssr.Timeout = TimeSpan.FromSeconds(web is null ? 15 : 5);
            if (web is not null)
            {
                ssr.Concurrency.MaxQueued = 128;
                ssr.Concurrency.QueueTimeout = TimeSpan.FromSeconds(5);
            }
            ssr.Concurrency.MaxActive = 1;
            switch (engine)
            {
                case "off" when web is not null:
                    ssr.Mode = SsrMode.Disabled;
                    break;
                case "precomputed" when web is not null:
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseEngine("Precomputed", _ => new PrecomputedEngine(goldenHead, goldenBody), workers);
                    break;
                case "quickjs":
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseQuickJs(q => { q.Workers = workers; q.BundlePath = bundle; });
                    break;
#if V8_PREVIEW
                case "v8-preview":
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseV8(v =>
                    {
                        v.Workers = workers;
                        v.BundlePath = bundle;
                        v.HeapLimitBytes = 128L * 1024 * 1024;
                    });
                    break;
#endif
#if !BASIC && !CLEAR_ONLY
                case "v8":
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseEngine("NativeV8", _ => new V8Engine(bundle, workers), workers);
                    break;
#endif
#if CLEAR_ONLY || !AOT
                case "clearscript":
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseEngine("ClearScript", _ => new V8Engine(bundle, workers, true), workers);
                    break;
#endif
                case "bun":
                case "node":
                    ssr.UseNodeProcess(n =>
                    {
                        n.BundlePath = Path.GetFullPath(engine == "bun" ? "bun.mjs" : "server.mjs");
                        n.Executable = engine;
                        var normalHealth = Environment.GetEnvironmentVariable("BENCH_NORMAL_HEALTH") == "1";
                        if (!normalHealth)
                            n.LivenessInterval = TimeSpan.FromSeconds(30);
                        n.Instances = workers;
                        n.BasePort = 27283;
                        n.ReadyOutput = "fixture ready";
                        n.Environment["NODE_ENV"] = "production";
                        n.Environment["BENCH_BUNDLE"] = bundle;
                        n.Environment["BENCH_NORMAL_HEALTH"] = normalHealth ? "1" : "0";
                        if (Environment.GetEnvironmentVariable("BENCH_BUN_LONG_IDLE") == "1")
                            n.Environment["BENCH_BUN_LONG_IDLE"] = "1";
                    });
                    break;
                default: throw new ArgumentException(engine);
            }
        });
        if (Environment.GetEnvironmentVariable("BENCH_ISOLATE_HEALTH") == "1")
        {
            // Diagnostic only. Give loopback liveness probes their own transport
            // while retaining the renderer's normal client and connection pool.
            builder.Services.AddHttpClient(SsrGateway.HttpClientName)
                .AddHttpMessageHandler(services => new SeparateHealthProbeHandler(SsrHttpTransport.Create(services)));
        }
        if (web is not null)
        {
            web.WebHost.UseUrls(url!);
            await using var app = web.Build();
            var gateway = engine == "bare" ? null : app.Services.GetRequiredService<SsrGateway>();
            var client = Encoding.UTF8.GetBytes("<script data-page=\"app\" type=\"application/json\">" +
                Encoding.UTF8.GetString(page) + "</script><div id=\"app\"></div>");
            app.Run(async http =>
            {
                if (!HttpMethods.IsGet(http.Request.Method) || http.Request.Path != "/")
                {
                    http.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                using var rendered = engine == "off" || gateway is null
                    ? null
                    : await gateway.RenderAsync(new InertiaRootViewContext(http, component, "app",
                        InertiaRootViewContext.EmptyViewData, page, "app"));
                if (gateway is not null && engine != "off" &&
                    (rendered is null || !rendered.Head.Span.SequenceEqual(goldenHead)
                        || !rendered.Body.Span.SequenceEqual(goldenBody)))
                    throw new InvalidOperationException("SSR output changed or fell back");
                http.Response.ContentType = "text/html; charset=utf-8";
                var writer = http.Response.BodyWriter;
                writer.Write("<!doctype html><html><head>"u8);
                if (rendered is not null) writer.Write(rendered.Head.Span);
                writer.Write("</head><body>"u8);
                writer.Write((rendered?.Body ?? client).Span);
                writer.Write("</body></html>"u8);
                await writer.FlushAsync();
            });
            await app.StartAsync();
            Console.WriteLine("READY");
            while (await Console.In.ReadLineAsync() == "STATS")
            {
                long[] counters = [GC.GetTotalAllocatedBytes(precise: true), GC.GetGCMemoryInfo().HeapSizeBytes,
                    GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration().Ticks];
                Console.WriteLine("STATS " + JsonSerializer.Serialize(counters, ProbeJson.Default.Int64Array));
            }
            await app.StopAsync();
            return;
        }
        using var host = ((HostApplicationBuilder)builder).Build();
        await host.StartAsync();
        try
        {
            var gateway = host.Services.GetRequiredService<SsrGateway>();
            var contexts = Enumerable.Range(0, workers).Select(_ => new InertiaRootViewContext(
                new DefaultHttpContext { RequestServices = host.Services }, component, "app",
                InertiaRootViewContext.EmptyViewData, page, "app")).ToArray();
            using var first = await gateway.RenderAsync(contexts[0]) ?? throw new InvalidOperationException("SSR fallback");
            var actual = Encoding.UTF8.GetString(first.Head.Span) + "\n<!--inertia-body-->\n" + Encoding.UTF8.GetString(first.Body.Span);
            if (actual != expected) throw new InvalidOperationException($"Golden mismatch: {actual.Length} vs {expected.Length}");
            var head = first.Head.ToArray();
            var body = first.Body.ToArray();

            async Task<double[]> Round(double duration)
            {
                var times = contexts.Select(_ => new List<double>(8192)).ToArray();
                var start = Stopwatch.GetTimestamp();
                await Task.WhenAll(contexts.Select(async (ctx, index) =>
                {
                    do
                    {
                        var before = Stopwatch.GetTimestamp();
                        using var result = await gateway.RenderAsync(ctx) ?? throw new InvalidOperationException("SSR fallback");
                        if (!result.Head.Span.SequenceEqual(head) || !result.Body.Span.SequenceEqual(body))
                            throw new InvalidOperationException("Output changed");
                        times[index].Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
                    } while (Stopwatch.GetElapsedTime(start).TotalSeconds < duration);
                }));
                var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
                var sorted = times.SelectMany(x => x).Order().ToArray();
                return [sorted.Length, elapsed, sorted[sorted.Length / 2], sorted[(int)(sorted.Length * 0.99)]];
            }

            await Round(Math.Min(2, seconds));
            Console.WriteLine("BEGIN");
            var values = await Round(seconds);
            Console.WriteLine("END " + JsonSerializer.Serialize(values, ProbeJson.Default.DoubleArray));
            await Console.In.ReadLineAsync();
        }
        finally { await host.StopAsync(); }
    }

    private sealed class PrecomputedEngine(byte[] head, byte[] body) : ISsrEngine
    {
        public string Name => "precomputed";
        public bool IsReady { get; private set; }
        public Task StartAsync(CancellationToken cancellationToken)
        {
            IsReady = true;
            return Task.CompletedTask;
        }
        public ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(SsrEngineResult.Rendered(new SsrRender(head, body)));
        }
        public void Dispose() => IsReady = false;
    }

    private sealed class SeparateHealthProbeHandler(HttpMessageHandler transport) : DelegatingHandler
    {
        private readonly HttpMessageInvoker _probes = new(transport);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get && request.Headers.ConnectionClose == true &&
                request.RequestUri is { IsLoopback: true, AbsolutePath: "/health" })
                return _probes.SendAsync(request, cancellationToken);
            return base.SendAsync(request, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _probes.Dispose();
            base.Dispose(disposing);
        }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(double[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(long[]))]
internal partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext;
