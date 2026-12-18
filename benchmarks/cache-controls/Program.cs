using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using StackExchange.Redis;

var recovery = args[0] == "recovery";
var enabled = args[1] == "on";
var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddInertia(o =>
{
    o.Props.CacheMaxBytes = 32L << 20;
#if OPT_INS
    if (enabled && recovery) o.Props.ShareCacheRecovery = true;
    if (enabled && !recovery) o.SharePendingCacheReads = true;
    if (o.Props.ShareCacheRecovery != (enabled && recovery) || o.SharePendingCacheReads != (enabled && !recovery))
        throw new InvalidOperationException("Unexpected option defaults");
#else
    if (enabled) throw new InvalidOperationException("No opt-ins on baseline");
#endif
});
if (!recovery)
{
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect($"127.0.0.1:{args[2]},allowAdmin=true"));
    builder.Services.AddInertiaRedisCache(o => o.KeyPrefix = "{controls}:");
}

// As in cache-matched, observe counters without decorating the store.
var counts = new ConcurrentDictionary<string, long>();
using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, l) =>
{
    if (instrument.Name.StartsWith("inertia.cache.", StringComparison.Ordinal) && instrument is Counter<long>)
        l.EnableMeasurementEvents(instrument);
};
listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
{
    var key = instrument.Name;
    foreach (var tag in tags)
        if (tag.Key is "inertia.cache.layer" or "outcome") key += "/" + tag.Value;
    counts.AddOrUpdate(key, static (_, n) => n, static (_, n, delta) => n + delta, value);
});
listener.Start();

await using var app = builder.Build();
app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (LeaderException) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = 503;
        await context.Response.WriteAsync("leader");
    }
});
app.UseInertia();
var waves = new ConcurrentDictionary<int, Wave>();
long handlers = 0, producers = 0;
var payload = new string('x', 2048);
app.MapGet("/page", (int id) =>
{
    Interlocked.Increment(ref handlers);
    var wave = recovery ? waves.GetOrAdd(id, static _ => new Wave()) : null;
    if (wave != null && Interlocked.Increment(ref wave.Arrivals) == 16) wave.Ready.SetResult();
    var props = new InertiaProps
    {
        ["a"] = Prop(async ct =>
        {
            Interlocked.Increment(ref producers);
            if (wave != null)
            {
                var start = Stopwatch.GetTimestamp();
                if (Interlocked.Increment(ref wave.Attempts) == 1)
                {
                    await wave.Ready.Task.WaitAsync(TimeSpan.FromSeconds(3), ct);
                    await Task.Delay(25, ct);
                    wave.Failure = Stopwatch.GetTimestamp();
                    throw new LeaderException();
                }
                wave.Gaps.Add(Stopwatch.GetElapsedTime(wave.Failure, start).TotalMilliseconds);
                await Task.Delay(20, ct);
            }
            return $"a:{id}:{payload}";
        }).Cache($"a:{id}", TimeSpan.FromMinutes(5))
    };
    return Render("Cache", props);
});
app.MapGet("/stats", async () =>
{
    var info = new Dictionary<string, string>();
    if (app.Services.GetService<IConnectionMultiplexer>() is { } redis)
    {
        var server = redis.GetServer(redis.GetEndPoints().Single());
        foreach (var section in await server.InfoAsync())
        foreach (var pair in section)
            info[pair.Key] = pair.Value;
        foreach (var section in await server.InfoAsync("commandstats"))
        foreach (var pair in section)
            info[pair.Key] = pair.Value.Split(',')[0].Split('=')[1];
    }
    using var process = Process.GetCurrentProcess();
    return new
    {
        handlers, producers, info, metrics = counts,
        waves = waves.Where(p => p.Key >= 0).OrderBy(p => p.Key)
            .Select(p => new { id = p.Key, attempts = p.Value.Attempts, gaps = p.Value.Gaps }),
        heap = GC.GetTotalMemory(false), rss = process.WorkingSet64, peakRss = process.PeakWorkingSet64,
        allocated = GC.GetTotalAllocatedBytes(true), cpuMs = process.TotalProcessorTime.TotalMilliseconds
    };
});
await app.StartAsync();
Console.WriteLine($"READY {app.Urls.Single()}");
await app.WaitForShutdownAsync();

sealed class LeaderException : Exception;
sealed class Wave
{
    public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly ConcurrentBag<double> Gaps = new();
    public int Arrivals, Attempts;
    public long Failure;
}
