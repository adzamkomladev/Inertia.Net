using System.Runtime.CompilerServices;
using System.Text.Json;
using Inertia.Net;
using static Inertia.Net.Inertia;

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(10));

var bundle = Environment.GetEnvironmentVariable("V8_SMOKE_BUNDLE") ?? "faults.js";
var reloadBundle = Environment.GetEnvironmentVariable("V8_SMOKE_RELOAD") == "1";
builder.Services.AddInertia(options =>
{
    options.Ssr.UseV8(v8 =>
    {
        v8.BundlePath = bundle;
        // The fault checks rely on one worker: its replacement must lose the old mark.
        v8.Workers = 1;
        v8.HeapLimitBytes = 32L * 1024 * 1024;
        v8.ReloadBundleOnChange = reloadBundle;
        v8.LogJavaScriptConsole = reloadBundle;
        if (bundle == "startup-loop.js")
            v8.StartupTimeout = TimeSpan.FromSeconds(2);
    });
    options.Ssr.Mode = Environment.GetEnvironmentVariable("V8_SMOKE_REQUIRED") == "1" ? SsrMode.Required : SsrMode.Preferred;
    options.Ssr.Timeout = TimeSpan.FromSeconds(4);
    if (Environment.GetEnvironmentVariable("V8_SMOKE_WARMUP") == "1")
    {
        options.Ssr.WorkerWarmupPath = "/warmup";
        options.Ssr.WorkerWarmupTimeout = TimeSpan.FromSeconds(2);
    }
    options.Ssr.MaxResponseBytes = 1024 * 1024;
    if (reloadBundle) options.Ssr.Cache.Duration = TimeSpan.FromMinutes(5);
    // Keep the circuit breaker from obscuring the separate recovery checks.
    options.Ssr.CircuitBreaker.Enabled = false;
    options.Ssr.OnRenderFailed = failure => Console.WriteLine("SSR failure " + failure.Type);
});
string[] frameworks = Environment.GetEnvironmentVariable("V8_SMOKE_CORE_ONLY") == "1" ? [] : ["react", "vue", "svelte"];
foreach (var framework in frameworks)
{
    builder.Services.AddInertia(framework, options =>
    {
        options.Version = "1";
        options.Share("appName", "Probe");
        options.Ssr.UseV8(v8 => v8.BundlePath = Path.Join("fixtures", framework, "embedded.js"));
        options.Ssr.Mode = SsrMode.Required;
    });
}
await using var app = builder.Build();

var propsFile = Path.Join(AppContext.BaseDirectory, "fixtures", "home.json");
using var propsDocument = JsonDocument.Parse(File.ReadAllBytes(propsFile));
var features = propsDocument.RootElement.GetProperty("props").GetProperty("features").Clone();

foreach (var framework in frameworks)
{
    app.Map("/" + framework, branch =>
    {
        branch.UseInertia(framework);
        branch.UseRouting();
        branch.UseEndpoints(endpoints =>
        {
            endpoints.MapGet("/", () => Render("Home", new InertiaProps { ["features"] = features }));
            endpoints.MapGet("/soak/{label}", (string label) =>
                Render("Home", new InertiaProps { ["features"] = features, ["appName"] = label }));
        });
    });
}

app.UseInertia();
app.UseRouting();
app.MapGet("/health", () => RuntimeFeature.IsDynamicCodeCompiled ? "jit" : "aot");
app.MapGet("/warmup", () => Render("Warm", new InertiaProps { ["label"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }));
app.MapGet("/abort-render", (RequestDelegate)(async context =>
{
    var requestAborted = context.RequestAborted;
    using var abort = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
    context.RequestAborted = abort.Token;
    abort.CancelAfter(TimeSpan.FromMilliseconds(250));
    try
    {
        await Render("Loop").ExecuteAsync(context);
    }
    catch (OperationCanceledException) when (abort.IsCancellationRequested && !requestAborted.IsCancellationRequested)
    {
        // Surface the simulated disconnect to the test client while that connection remains open.
        context.Response.StatusCode = 499;
    }
    finally
    {
        context.RequestAborted = requestAborted;
    }
}));
app.MapGet("/{component}/{label}", (string component, string label) => Render(component,
    new InertiaProps { ["label"] = label }));
try
{
    await app.StartAsync();
}
catch (InertiaSsrException error)
{
    Console.Error.WriteLine("SSR startup failure " + error.Type);
    return 2;
}
Console.WriteLine("LISTENING " + app.Urls.Single());
await app.WaitForShutdownAsync();
return 0;
