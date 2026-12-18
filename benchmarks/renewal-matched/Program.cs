using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Inertia.Net;

var enabled = args[0] == "on";
var targets = int.Parse(args[1]);
var interval = TimeSpan.FromSeconds(int.Parse(args[2]));
var clock = new FillClock();
var sample = new Sample();
using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, meter) =>
{
    if (instrument.Name.StartsWith("inertia.ssr.", StringComparison.Ordinal))
        meter.EnableMeasurementEvents(instrument);
};
listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
{
    foreach (var tag in tags)
    {
        if (instrument.Name == "inertia.ssr.outcomes" && tag.Key == "inertia.ssr.reason")
            sample.Render.AddOrUpdate($"{tag.Value}", value, (_, old) => old + value);
        if (instrument.Name == "inertia.ssr.prewarm.events" && tag.Key == "inertia.ssr.prewarm.outcome")
        {
            sample.Events.AddOrUpdate($"{tag.Value}", value, (_, old) => old + value);
            if (tag.Value is "stored") sample.StoredAt.Enqueue(Stopwatch.GetTimestamp());
        }
    }
});
listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
{
    switch (instrument.Name)
    {
        case "inertia.ssr.queue.duration": sample.QueueMs.Enqueue(value * 1000); break;
        case "inertia.ssr.prewarm.lag": sample.LagMs.Enqueue(value * 1000); break;
    }
});
listener.Start();

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton<TimeProvider>(clock);
builder.Services.AddInertia(o =>
{
    o.Version = "catalog";
    o.Ssr.Mode = SsrMode.Required;
    o.Ssr.UseV8(v =>
    {
        v.Workers = 2;
        v.BundlePath = Path.GetFullPath("embedded.js");
    });
    o.Ssr.Concurrency.MaxActive = 2;
    o.Ssr.Concurrency.MaxQueued = 128;
    o.Ssr.Concurrency.QueueTimeout = TimeSpan.FromSeconds(2);
    var cache = o.Ssr.Cache;
    for (var i = 0; i < targets; i++) cache.PrewarmPaths.Add($"/target/{i}");
#if RENEWAL
    cache.AutoPrewarm = enabled;
    cache.RefreshAhead = interval;
    cache.RefreshJitter = TimeSpan.Zero;
    cache.PrewarmConcurrency = 2;
#else
    if (enabled) throw new InvalidOperationException();
#endif
});
await using var app = builder.Build();
app.UseInertia();
var prices = Enumerable.Range(1, 256).Select(i => 123 * i).ToArray();
app.MapGet("/visit/{id:int}", () => Inertia.Net.Inertia.Render("Catalog", new { prices }));
app.MapGet("/target/{id:int}", () => Inertia.Net.Inertia.Render("Catalog", new { prices }).WithSsrCache(interval * 2));
app.MapGet("/status", () =>
{
    var confirmed = 0;
    var aligned = 0;
    var advanced = 0;
#if RENEWAL
    var status = app.Services.GetRequiredService<IInertiaSsrPrewarmDiagnostics>().GetStatus();
    confirmed = status.Count(s => s.Confirmed && s.LastResult == "stored");
    aligned = status.Count(s => s.NextAttempt == clock.Anchor + interval);
    advanced = status.Count(s => s.NextAttempt >= clock.Anchor + interval * 2);
#endif
    return new { sample, confirmed, aligned, advanced };
});
app.MapGet("/arm", () =>
{
    sample = new Sample();
    return clock.Start().ToString();
});
await app.StartAsync();
Console.WriteLine(app.Urls.Single());
await app.WaitForShutdownAsync();

sealed class Sample
{
    public ConcurrentDictionary<string, long> Render { get; } = new();
    public ConcurrentDictionary<string, long> Events { get; } = new();
    public ConcurrentQueue<double> QueueMs { get; } = new();
    public ConcurrentQueue<double> LagMs { get; } = new();
    public ConcurrentQueue<long> StoredAt { get; } = new();
}

// Hold only UTC during setup. Real timers can wake early and recheck the same deadline.
sealed class FillClock : TimeProvider
{
    private long _start;
    public DateTimeOffset Anchor { get; } = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    public long Start()
    {
        var start = Stopwatch.GetTimestamp();
        if (Interlocked.CompareExchange(ref _start, start, 0) != 0) throw new InvalidOperationException();
        return start;
    }
    public override DateTimeOffset GetUtcNow()
    {
        var start = Volatile.Read(ref _start);
        return start == 0 ? Anchor : Anchor + Stopwatch.GetElapsedTime(start);
    }
}
