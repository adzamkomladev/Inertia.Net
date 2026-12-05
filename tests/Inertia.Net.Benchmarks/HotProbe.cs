using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net.Benchmarks;

/// <summary>
/// Research probe for the per-request hot path. `--hot-probe` prints exact B/op and µs/op per scenario (render level and a full
/// routing + UseInertia pipeline with a new HttpContext per request). `--hot-loop NAME N` runs one scenario N times (for perf stat /
/// perf record). `--hot-types NAME N` prints AllocationTick type shares. `--hot-check` prints a hash of status, headers and body of every scenario.
/// </summary>
internal static class HotProbe
{
    private static RenderBenchmarks _render = null!;
    private static RequestDelegate _withInertia = null!, _withoutInertia = null!, _web = null!;
    private static IServiceScopeFactory _scopes = null!, _plainScopes = null!, _webScopes = null!;
    private static string _version = "";
    private static readonly Dictionary<string, object?> PlainPage = BenchApp.PlainPage();
    private static readonly InertiaProps Props = BenchApp.Props20();

    private static Dictionary<string, Func<Task>> Setup()
    {
        _render = new RenderBenchmarks();
        _render.Setup();
        (_withInertia, _scopes, _version) = Build(useInertia: true);
        (_withoutInertia, _plainScopes, _) = Build(useInertia: false);
        (_web, _webScopes, _) = Build(useInertia: true, web: true);
        (string, string) x = (InertiaHeaders.Inertia, "true"), v = (InertiaHeaders.Version, _version);
        return new()
        {
            ["r-json"] = _render.Json20Props,
            ["r-poco"] = _render.JsonTypedPoco,
            ["r-partial"] = _render.PartialReload,
            ["r-html"] = _render.Html20Props,
            ["r-stj"] = () => { _render.PlainSerialize(); return Task.CompletedTask; },
            ["p-plain-json"] = () => Run(_withInertia, _scopes, "GET", "/api/plain"),
            ["p-inertia-json"] = () => Run(_withInertia, _scopes, "GET", "/users", x, v),
            ["p-inertia-html"] = () => Run(_withInertia, _scopes, "GET", "/users"),
            ["p-partial"] = () => Run(_withInertia, _scopes, "GET", "/users", x, v, (InertiaHeaders.PartialComponent, BenchApp.Component), (InertiaHeaders.PartialData, "users,count")),
            ["p-409"] = () => Run(_withInertia, _scopes, "GET", "/users", x, (InertiaHeaders.Version, "stale")),
            ["p-redirect"] = () => Run(_withInertia, _scopes, "PUT", "/users", x, v),
            ["p-health"] = () => Run(_withInertia, _scopes, "GET", "/healthz"),
            ["p-health-noinertia"] = () => Run(_withoutInertia, _plainScopes, "GET", "/healthz"),
            ["p-api"] = () => Run(_withInertia, _scopes, "GET", "/api/plain"),
            ["p-api-noinertia"] = () => Run(_withoutInertia, _plainScopes, "GET", "/api/plain"),
            ["p-empty"] = () => Run(_withInertia, _scopes, "GET", "/empty"),
            ["pw-inertia-json"] = () => Run(_web, _webScopes, "GET", "/users", x, v),
            ["pw-inertia-html"] = () => Run(_web, _webScopes, "GET", "/users"),
            ["p-health-cookies"] = () => Run(_withInertia, _scopes, "GET", "/healthz", ("Cookie", Cookies)),
            ["p-health-cookies-noinertia"] = () => Run(_withoutInertia, _plainScopes, "GET", "/healthz", ("Cookie", Cookies)),
            ["p-empty-noinertia"] = () => Run(_withoutInertia, _plainScopes, "GET", "/empty"),
        };
    }

    // A signed-in browser: auth cookie, antiforgery cookie and the XSRF token (no Inertia state cookie).
    private static readonly string Cookies = ".AspNetCore.Cookies=" + new string('a', 600) + "; .AspNetCore.Antiforgery.Xy1=" + new string('b', 190)
        + "; XSRF-TOKEN=" + new string('c', 160) + "; theme=dark";

    private static (RequestDelegate, IServiceScopeFactory, string) Build(bool useInertia, bool web = false)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = BenchApp.CreateContentRoot(), EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default);
            if (web) o.SerializerOptions.TypeInfoResolverChain.Insert(0, HotWebJsonContext.Default); // Web defaults: the generated fast path applies
        });
        builder.Services.AddInertia(o =>
        {
            o.Share("appName", "Bench");
            o.Share("auth", ctx => new AuthInfo(ctx.Request.Headers["X-User"].ToString() is { Length: > 0 } user ? user : null));
        });
        var app = builder.Build();
        app.UseRouting();
        if (useInertia) app.UseInertia();
        var plainInfo = app.Services.GetRequiredService<InertiaPageWriter>().SerializerOptions.GetTypeInfo(typeof(Dictionary<string, object?>));
        app.MapGet("/healthz", () => "ok");
        app.MapGet("/empty", () => Results.Ok());
        app.MapGet("/api/plain", () => Results.Json(PlainPage, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Dictionary<string, object?>>)plainInfo));
        app.MapGet("/users", () => Render(BenchApp.Component, Props));
        app.MapPut("/users", () => Results.Redirect("/users"));
        app.UseEndpoints(_ => { });
        var version = app.Services.GetRequiredService<VersionProvider>().GetVersion(new DefaultHttpContext());
        return (((IApplicationBuilder)app).Build(), app.Services.GetRequiredService<IServiceScopeFactory>(), version);
    }

    private static Stream _body = Stream.Null;
    private static HttpContext? _last;

    private static async Task Run(RequestDelegate pipeline, IServiceScopeFactory scopes, string method, string path, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext { ServiceScopeFactory = scopes };
        context.Request.Method = method;
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("example.com");
        context.Request.Path = path;
        context.Response.Body = _body;
        foreach (var (name, value) in headers) context.Request.Headers[name] = value;
        await pipeline(context);
        await context.Response.CompleteAsync(); // runs OnStarting
        _last = context;
        if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IServiceProvidersFeature>() is IAsyncDisposable d) await d.DisposeAsync();
    }

    internal static async Task RunAsync(string[] args)
    {
        var scenarios = Setup();
        if (args is ["--hot-check"])
        {
            foreach (var (name, run) in scenarios)
            {
                if (!name.StartsWith("p", StringComparison.Ordinal)) continue;
                _body = new MemoryStream();
                await run();
                var r = _last!.Response;
                var text = new StringBuilder().Append(r.StatusCode).Append('\n');
                foreach (var h in r.Headers.OrderBy(h => h.Key, StringComparer.Ordinal)) text.Append(h.Key).Append(": ").Append(h.Value.ToString()).Append('\n');
                text.Append(Encoding.UTF8.GetString(((MemoryStream)_body).ToArray()));
                Console.WriteLine($"{name}: {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16]}");
                if (Environment.GetEnvironmentVariable("HOT_VERBOSE") == "1") Console.WriteLine(text);
            }

            // render-level bodies
            foreach (var (name, ctxName) in new[] { ("r-json", "json"), ("r-html", "html"), ("r-partial", "partial"), ("r-poco", "json") })
            {
                var ms = new MemoryStream();
                await RenderBody(name, ms);
                Console.WriteLine($"{name}: {Convert.ToHexString(SHA256.HashData(ms.ToArray()))[..16]}");
            }
            return;
        }

        if (args is ["--hot-loop", var only, var count])
        {
            var run = scenarios[only];
            var n = int.Parse(count, System.Globalization.CultureInfo.InvariantCulture);
            for (var i = 0; i < n; i++) await run();
            return;
        }

        if (args is ["--hot-instr", var instrOf, var instrCount])
        {
            // User-mode instructions retired by this thread only (perf_event_open), after warm-up: no JIT/startup threads in the count.
            var run = scenarios[instrOf];
            var n = int.Parse(instrCount, System.Globalization.CultureInfo.InvariantCulture);
            for (var i = 0; i < 50000; i++) await run();
            using var counter = new InstructionCounter();
            var samples = new List<double>();
            for (var round = 0; round < 7; round++)
            {
                var before = counter.Read();
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < n; i++) await run();
                samples.Add((counter.Read() - before) / (double)n);
                if (round == 0) Console.Write($"{instrOf}: {(GC.GetAllocatedBytesForCurrentThread() - bytes) / n} B/op; instr/op ");
            }
            samples.Sort();
            Console.WriteLine($"min {samples[0]:F0} median {samples[3]:F0} max {samples[^1]:F0}");
            return;
        }

        if (args is ["--hot-types", var typesOf, var typeCount])
        {
            var run = scenarios[typesOf];
            for (var i = 0; i < 20000; i++) await run();
            using var listener = new AllocListener();
            var n = int.Parse(typeCount, System.Globalization.CultureInfo.InvariantCulture);
            var before = GC.GetTotalAllocatedBytes(true);
            for (var i = 0; i < n; i++) await run();
            var total = (GC.GetTotalAllocatedBytes(true) - before) / (double)n;
            listener.Dispose();
            var sum = listener.Bytes.Values.Sum();
            Console.WriteLine($"{typesOf}: {total:F0} B/op; type shares from {listener.Samples} AllocationTick samples:");
            foreach (var (type, bytes) in listener.Bytes.OrderByDescending(p => p.Value).Take(25))
                Console.WriteLine($"  {bytes * 100.0 / sum,5:F1}%  ~{bytes * total / sum,6:F0} B  {type}");
            return;
        }

        var filter = args.Length > 1 ? args[1] : null;
        for (var repetition = 1; repetition <= 3; repetition++)
        {
            foreach (var (name, run) in scenarios)
            {
                if (filter is not null && !name.Contains(filter, StringComparison.Ordinal)) continue;
                for (var i = 0; i < 5000; i++) await run();
                const int n = 100000;
                var before = GC.GetTotalAllocatedBytes(true);
                var started = Stopwatch.GetTimestamp();
                for (var i = 0; i < n; i++) await run();
                var elapsed = Stopwatch.GetElapsedTime(started);
                Console.WriteLine($"run={repetition} {name}: {elapsed.TotalMicroseconds / n:F3} us/op; {(GC.GetTotalAllocatedBytes(true) - before) / n} B/op");
            }
        }
    }

    private static async Task RenderBody(string name, MemoryStream ms)
    {
        var services = BenchApp.CreateServices();
        var version = BenchApp.Version(services);
        (string, string) x = (InertiaHeaders.Inertia, "true"), v = (InertiaHeaders.Version, version);
        var context = name switch
        {
            "r-html" => BenchApp.CreateContext(services),
            "r-partial" => BenchApp.CreateContext(services, "/users", x, v, (InertiaHeaders.PartialComponent, BenchApp.Component), (InertiaHeaders.PartialData, "users,count")),
            _ => BenchApp.CreateContext(services, "/users", x, v),
        };
        context.Response.Body = ms;
        await Render(BenchApp.Component, name == "r-poco" ? BenchApp.Poco() : BenchApp.Props20()).ExecuteAsync(context);
    }

    internal sealed unsafe class InstructionCounter : IDisposable
    {
        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern long syscall(long number, byte* attr, int pid, int cpu, int group, ulong flags);

        [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
        private static extern long read(int fd, long* buffer, nint count);

        [System.Runtime.InteropServices.DllImport("libc")]
        private static extern int close(int fd);

        private readonly int _fd;

        public InstructionCounter()
        {
            var attr = stackalloc byte[128];
            new Span<byte>(attr, 128).Clear();
            *(uint*)attr = 0; // PERF_TYPE_HARDWARE
            *(uint*)(attr + 4) = 128;
            *(ulong*)(attr + 8) = 1; // PERF_COUNT_HW_INSTRUCTIONS
            *(ulong*)(attr + 40) = (1UL << 5) | (1UL << 6); // exclude_kernel, exclude_hv
            _fd = (int)syscall(298, attr, 0, -1, -1, 0);
            if (_fd < 0) throw new InvalidOperationException("perf_event_open failed: " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        }

        public long Read()
        {
            long value;
            if (read(_fd, &value, 8) != 8) throw new InvalidOperationException("read failed");
            return value;
        }

        public void Dispose() => close(_fd);
    }

    private sealed class AllocListener : EventListener
    {
        public readonly Dictionary<string, double> Bytes = new();
        public int Samples;
        private bool _on;

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
            {
                _on = true;
                EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1); // GC keyword: AllocationTick every ~100 KB
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (!_on || e.EventName is not "GCAllocationTick_V4" and not "GCAllocationTick_V3" || e.Payload is null) return;
            var type = e.PayloadNames!.IndexOf("TypeName") is var t and >= 0 ? e.Payload[t] as string ?? "?" : "?";
            var amount = e.PayloadNames.IndexOf("AllocationAmount64") is var a and >= 0 ? Convert.ToDouble(e.Payload[a], System.Globalization.CultureInfo.InvariantCulture) : 100000;
            lock (Bytes)
            {
                Bytes[type] = Bytes.GetValueOrDefault(type) + amount;
                Samples++;
            }
        }
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[System.Text.Json.Serialization.JsonSerializable(typeof(User[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Stat[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(AuthInfo))]
[System.Text.Json.Serialization.JsonSerializable(typeof(Filters))]
[System.Text.Json.Serialization.JsonSerializable(typeof(UsersPage))]
internal sealed partial class HotWebJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
