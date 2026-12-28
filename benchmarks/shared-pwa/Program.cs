// Disposable databases only. No provider, device registry or network push is involved.
using System.Diagnostics;
using System.Globalization;
using Inertia.Net.Pwa;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3 || args[0] is not ("postgres" or "redis" or "sqlite"))
    throw new ArgumentException("Expected provider, network label and repeat count.");
var provider = args[0];
var directory = Directory.CreateTempSubdirectory("pwa-");
var path = Path.Join(directory.FullName, "state.db");
string Env(string name) => Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException(name);
await using var pg = provider == "postgres" ? NpgsqlDataSource.Create(Env("POSTGRES_URL")) : null;
await using var redis = provider == "redis" ? await ConnectionMultiplexer.ConnectAsync(Env("REDIS_URL")) : null;
if (pg != null)
{
    await using var cmd = pg.CreateCommand("""
        CREATE TABLE IF NOT EXISTS bench_write_window (id text PRIMARY KEY, used int NOT NULL, reset_at timestamptz NOT NULL)
        """);
    await cmd.ExecuteNonQueryAsync();
}
var options = new PushOptions();
var device = new PushDevice("https://example.invalid/", "", "", "");
var rows = Enumerable.Range(0, 40).Select(i =>
    new PushBinding($"p{i}", Guid.NewGuid(), Guid.NewGuid(), device)).ToArray();
const int Count = 160;
const int Warm = 32;
var ids = Enumerable.Range(0, Count + Warm).Select(_ => Guid.NewGuid()).ToArray();
var cases = new[] { "sync", "denied", "event", "fanout10", "burst8", "one-call" };
for (var round = 1; round <= int.Parse(args[2]); round++)
{
    foreach (var workload in round % 2 == 0 ? cases.Reverse() : cases)
    {
        if (provider == "sqlite" && workload is ("one-call" or "burst8")) continue;
        var scope = Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        if (pg != null) services.AddInertiaPwaPostgresLimits(_ => pg.CreateConnection(), scope);
        else if (redis != null) services.AddSingleton<IConnectionMultiplexer>(redis).AddInertiaPwaRedisLimits(scope);
        else services.AddInertiaPwaSqliteLimits(_ => new SqliteConnection("Data Source=" + path), scope);
        await using var host = services.BuildServiceProvider();
        var limits = host.GetRequiredService<SharedLimits>();
        var expires = DateTimeOffset.UtcNow.AddMinutes(4);
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        if (workload == "denied") await limits.ReserveWriteAsync("p", WriteKind.Sync, 1, TimeSpan.FromMinutes(1), default);

        async Task<double> Measure(int i)
        {
            var start = Stopwatch.GetTimestamp();
            if (workload is "sync" or "denied")
            {
                var delay = await limits.ReserveWriteAsync("p", WriteKind.Sync, workload == "denied" ? 1 : 1000,
                    TimeSpan.FromMinutes(1), default);
                if ((delay > TimeSpan.Zero) != (workload == "denied")) throw new Exception("Unexpected write result.");
            }
            else if (workload == "one-call")
            {
                if (!await WriteFloorAsync(scope, 1000)) throw new Exception("Unexpected control refusal.");
            }
            else
            {
                // In fanout10, each independent event reaches ten different installations in one partition.
                var binding = workload == "fanout10" ? rows[i % 10] with { Partition = $"batch{i / 10}" } : rows[i % rows.Length];
                var result = await limits.ReserveDeliveryAsync(options, binding, ids[workload == "fanout10" ? i / 10 : i],
                    expires, day, default);
                if (result.Refusal != null) throw new Exception(result.Refusal.ToString());
            }
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        // Match ten-device boundaries across the warmup and timed section.
        var warmup = workload == "fanout10" ? 30 : Warm;
        for (var i = 0; i < warmup; i++) await Measure(i);
        var times = new double[Count];
        var scripts = await ScriptCount();
        var bytes = GC.GetTotalAllocatedBytes(true);
        var timer = Stopwatch.StartNew();
        var width = workload == "burst8" ? 8 : 1;
        for (var i = 0; i < Count; i += width)
        {
            if (width == 1) times[i] = await Measure(i + warmup);
            else
            {
                var tasks = Enumerable.Range(i + warmup, width).Select(Measure);
                (await Task.WhenAll(tasks)).CopyTo(times, i);
            }
        }
        timer.Stop();
        var perOp = (GC.GetTotalAllocatedBytes(true) - bytes) / Count;
        var calls = (await ScriptCount() - scripts) / (double)Count;
        Array.Sort(times);
        double P(double p) => times[(int)Math.Ceiling(p * Count) - 1];
        Console.WriteLine($"{provider},{args[1]},{round},{workload},{Count},{P(.50):F4},{P(.95):F4},{P(.99):F4},{perOp},{calls:F3},{Count / timer.Elapsed.TotalSeconds:F1}");
        if (workload == "one-call" && await WriteFloorAsync(scope, 1)) throw new Exception("Control overspent.");
    }
}
if (provider == "sqlite") SqliteConnection.ClearAllPools();
directory.Delete(true);

async Task<long> ScriptCount()
{
    if (redis == null) return 0;
    var server = redis.GetServer(redis.GetEndPoints()[0]);
    var info = await server.InfoAsync("commandstats");
    return info.SelectMany(group => group).Where(p => p.Key is "cmdstat_eval" or "cmdstat_evalsha")
        .Sum(p => long.Parse(p.Value.Split(',')[0].Split('=')[1]));
}

// A latency comparison only. No cleanup, Retry-After or migration path for these independent counters.
async Task<bool> WriteFloorAsync(string scope, int cap)
{
    if (pg != null)
    {
        await using var cmd = pg.CreateCommand("""
            INSERT INTO bench_write_window AS w (id, used, reset_at)
            VALUES ($1, 1, statement_timestamp() + interval '1 minute')
            ON CONFLICT(id) DO UPDATE SET
              used = CASE WHEN w.reset_at<=statement_timestamp() THEN 1 ELSE w.used+1 END,
              reset_at = CASE WHEN w.reset_at<=statement_timestamp() THEN excluded.reset_at ELSE w.reset_at END
            WHERE w.reset_at<=statement_timestamp() OR w.used<$2
            """);
        cmd.Parameters.AddWithValue(scope);
        cmd.Parameters.AddWithValue(cap);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
    const string script = """
        local count = tonumber(redis.call('GET',KEYS[1]) or '0')
        if count >= tonumber(ARGV[1]) then return 0 end
        if count == 0 then redis.call('SET',KEYS[1],1,'PX',60000)
        else redis.call('INCR',KEYS[1]) end
        return 1
        """;
    return (long)await redis!.GetDatabase().ScriptEvaluateAsync(script, ["bench:" + scope], [cap]) == 1;
}
