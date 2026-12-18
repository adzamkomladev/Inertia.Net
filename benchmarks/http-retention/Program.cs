using System.Diagnostics;

var scenario = args[0];
var enabled = args[1] == "on";
var output = scenario == "output";
var integers = scenario == "integers";
var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddInertia(o =>
{
    o.Version = "1";
    o.PreserveBigIntegers = integers;
#if CURRENT
    o.SegmentLargeStrings = enabled && scenario == "text";
    o.Props.ReuseCachedIntegerJson = enabled && integers;
#else
    if (enabled) throw new InvalidOperationException("Opt-ins require 1.14.0");
#endif
});
if (output)
{
    builder.Services.AddOutputCache();
    builder.Services.AddResponseCompression();
}
await using var app = builder.Build();
app.UseInertia();
if (output)
{
    // Ordinary output cache holds identity bytes and compresses on every request.
    if (!enabled) app.UseResponseCompression();
    app.UseOutputCache();
    if (enabled) app.UseResponseCompression();
}
long handlers = 0, producers = 0;
var texts = scenario == "text"
    ? new[] { 256, 350, 512, 1024 }.Select(k => new string('x', k * 1024)).ToArray()
    : [];
var catalog = output ? string.Join(',', Enumerable.Range(1, 10000).Select(i => $"item-{i}")) : "";
var route = app.MapGet("/page/{id:int}", (int id) =>
{
    Interlocked.Increment(ref handlers);
    var props = new InertiaProps();
    if (integers)
    {
        props["data"] = Prop(() =>
        {
            Interlocked.Increment(ref producers);
            return Enumerable.Range(id * 1000, 1000).ToArray();
        }).Cache($"ids:{id}", TimeSpan.FromMinutes(5));
    }
    else props["data"] = output ? catalog : texts[id];
    return Render("Probe", props);
});
#if CURRENT
if (output && enabled) route.CacheCompressedInertiaOutput(TimeSpan.FromMinutes(5));
else
#endif
if (output) route.CacheInertiaOutput(TimeSpan.FromMinutes(5));

app.MapGet("/stats", (bool collect) =>
{
    using var process = Process.GetCurrentProcess();
    var heap = GC.GetTotalMemory(collect);
    return new
    {
        handlers, producers, heap, rss = process.WorkingSet64, peak = process.PeakWorkingSet64,
        cpu = process.TotalProcessorTime.TotalMilliseconds, allocated = GC.GetTotalAllocatedBytes(true),
        pause = GC.GetTotalPauseDuration().TotalMilliseconds, gen2 = GC.CollectionCount(2),
        runtime = Environment.Version.ToString(), serverGc = System.Runtime.GCSettings.IsServerGC,
    };
});
await app.StartAsync();
Console.WriteLine($"READY {app.Urls.Single()}");
await app.WaitForShutdownAsync();
