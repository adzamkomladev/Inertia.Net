using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

var repeat = args.Single() switch
{
    "default" => false,
#if HAS_ADMISSION
    "repeat" => true,
#endif
    _ => throw new ArgumentException("Unsupported admission mode"),
};
var builder = WebApplication.CreateBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddInertia(o =>
{
    o.Version = "fixed";
    o.Ssr.Mode = SsrMode.Required;
    o.Ssr.Cache.Duration = TimeSpan.FromMinutes(5);
    o.Ssr.Cache.MaxBytes = 64L << 20;
#if HAS_ADMISSION
    if (repeat) o.Ssr.Cache.AdmitOnRepeat = static _ => true;
#endif
});
var renderer = new CountingRenderer();
builder.Services.AddHttpClient(InertiaSsr.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer);
await using var app = builder.Build();
app.UseInertia();
long handlers = 0;
app.MapGet("/page/{id}", () =>
{
    Interlocked.Increment(ref handlers);
    return Render("Article");
});
var version = typeof(SsrMode).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
app.MapGet("/stats", (bool collect) =>
{
    using var process = Process.GetCurrentProcess();
    var heap = GC.GetTotalMemory(collect);
    return new
    {
        version, repeat, cpus = Environment.ProcessorCount, handlers, renders = renderer.Calls,
        heap, rss = process.WorkingSet64, allocated = GC.GetTotalAllocatedBytes(true),
        cpuMs = process.TotalProcessorTime.TotalMilliseconds,
    };
});
await app.StartAsync();
Console.WriteLine($"READY {app.Urls.Single()}");
await app.WaitForShutdownAsync();

sealed class CountingRenderer : HttpMessageHandler
{
    private static readonly string Payload = new('x', 4096);
    internal long Calls;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        using var page = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(cancellationToken));
        var url = page.RootElement.GetProperty("url").GetString();
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { head = Array.Empty<string>(), body = $"<article>{url}:{Payload}</article>" }),
        };
    }
}
