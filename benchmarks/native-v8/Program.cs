using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Inertia.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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
        var component = JsonDocument.Parse(page).RootElement.GetProperty("component").GetString()!;
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true).SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddInertia(o =>
        {
            var ssr = o.Ssr;
            ssr.Mode = SsrMode.Required;
            ssr.Timeout = TimeSpan.FromSeconds(15);
            ssr.Concurrency.MaxActive = 1;
            switch (engine)
            {
                case "quickjs":
                    ssr.Concurrency.MaxActive = workers;
                    ssr.UseQuickJs(q => { q.Workers = workers; q.BundlePath = bundle; });
                    break;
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
                        // Avoid a connection-closing health request during the timed interval.
                        n.LivenessInterval = TimeSpan.FromSeconds(30);
                        n.Instances = workers;
                        n.BasePort = 27283;
                        n.ReadyOutput = "fixture ready";
                        n.Environment["NODE_ENV"] = "production";
                        n.Environment["BENCH_BUNDLE"] = bundle;
                    });
                    break;
                default: throw new ArgumentException(engine);
            }
        });
        using var host = builder.Build();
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
}

[System.Text.Json.Serialization.JsonSerializable(typeof(double[]))]
internal partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext;
