using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Npgsql;
using StackExchange.Redis;

var backend = args[0];
var scope = args[1];
var builder = WebApplication.CreateBuilder();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls("http://127.0.0.1:0");
var services = builder.Services;
services.AddInertia(o => o.Props.CacheMaxBytes = 32L << 20);
if (backend == "postgres")
{
    services.AddInertiaPostgresCache(o =>
    {
        o.ConnectionString = Environment.GetEnvironmentVariable("CACHE_PG");
        o.TableName = "cache_matched";
    });
}
else if (backend == "outage")
{
    services.AddSingleton<IInertiaCacheStore, FailedStore>();
}
else if (backend != "memory")
{
    var config = Environment.GetEnvironmentVariable(backend == "cluster" ? "CACHE_CLUSTER" : "CACHE_REDIS");
    services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(config!));
    services.AddInertiaRedisCache(o => o.KeyPrefix = $"{{matched}}:{scope}:");
    if (backend == "local") services.AddInertiaLocalCache(o => o.MaxBytes = 32L << 20);
}

// Preserve the built-in bulk, add-if-absent and coordination interfaces.
var counts = new ConcurrentDictionary<(string Name, string Layer, string Outcome), long>();
using var listener = new MeterListener();
listener.InstrumentPublished = (instrument, l) =>
{
    if (instrument.Name.StartsWith("inertia.cache.", StringComparison.Ordinal) && instrument is Counter<long>)
        l.EnableMeasurementEvents(instrument);
};
listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
{
    string layer = "", outcome = "";
    foreach (var tag in tags)
    {
        if (tag.Key == "inertia.cache.layer") layer = tag.Value as string ?? "";
        if (tag.Key == "outcome") outcome = tag.Value as string ?? "";
    }
    counts.AddOrUpdate((instrument.Name, layer, outcome), static (_, n) => n, static (_, n, delta) => n + delta, value);
});
listener.Start();

await using var app = builder.Build();
app.UseInertia();
long handlers = 0, producers = 0;
var payload = new string('x', 2048);
app.MapGet("/page", (int id, int revision, bool batch, bool expire) =>
{
    Interlocked.Increment(ref handlers);
    var props = new InertiaProps();
    foreach (var name in batch ? new[] { "a", "b", "c", "d" } : new[] { "a" })
    {
        // Revision deliberately excluded from the key: a stale hit must fail validation.
        props[name] = Prop(() =>
        {
            Interlocked.Increment(ref producers);
            return $"{name}:{id}:{revision}:{payload}";
        }).Cache($"{scope}:{name}:{id}", expire ? TimeSpan.FromMilliseconds(250) : TimeSpan.FromMinutes(5));
    }
    return Render("Cache", props);
});
app.MapPost("/clear", async (IInertiaCache cache) =>
{
    await cache.ClearPropsAsync();
    return Results.Ok();
});
app.MapGet("/stats", (bool collect) =>
{
    using var process = Process.GetCurrentProcess();
    var heap = GC.GetTotalMemory(collect);
    return new
    {
        handlers, producers, heap, rss = process.WorkingSet64, peakRss = process.PeakWorkingSet64,
        allocated = GC.GetTotalAllocatedBytes(true), gcPauseMs = GC.GetTotalPauseDuration().TotalMilliseconds,
        cpuMs = process.TotalProcessorTime.TotalMilliseconds,
        gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2),
        metrics = counts.ToDictionary(p => $"{p.Key.Name}/{p.Key.Layer}/{p.Key.Outcome}", p => p.Value),
    };
});
app.MapGet("/commands", async () =>
{
    var result = new Dictionary<string, long>();
    if (backend == "postgres" && Environment.GetEnvironmentVariable("CACHE_PG_STATS") == "1")
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("CACHE_PG"));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT lower(split_part(ltrim(query), ' ', 1)), sum(calls)::bigint
            FROM pg_stat_statements
            WHERE dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
              AND query LIKE '%cache_matched%' AND query NOT LIKE '%pg_stat_statements%'
            GROUP BY 1
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result[reader.GetString(0)] = reader.GetInt64(1);
    }
    if (app.Services.GetService<IConnectionMultiplexer>() is { } redis)
    {
        foreach (var endpoint in redis.GetEndPoints())
        {
            var server = redis.GetServer(endpoint);
            if (server.IsReplica) continue;
            if ((server.ServerType == ServerType.Cluster) != (backend == "cluster"))
                throw new InvalidOperationException("Redis topology mismatch");
            foreach (var section in await server.InfoAsync("commandstats"))
            foreach (var pair in section)
            {
                var name = pair.Key;
                var calls = pair.Value.Split(',')[0].Split('=')[1];
                result[name] = result.GetValueOrDefault(name) + long.Parse(calls);
            }
        }
    }
    return result;
});
await app.StartAsync();
Console.WriteLine($"READY {app.Urls.Single()}");
await app.WaitForShutdownAsync();

sealed class FailedStore : IInertiaCacheStore
{
    public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) =>
        ValueTask.FromException<byte[]?>(new IOException("Injected cache outage"));

    public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
        ValueTask.FromException(new IOException("Injected cache outage"));

    public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => throw new NotSupportedException();
    public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => throw new NotSupportedException();
}
