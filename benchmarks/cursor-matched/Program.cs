using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Inertia.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

var postgres = args[0] == "postgres";
var compiled = args[1] == "compiled";
var seconds = int.Parse(args[2]);
var capture = new Capture();
var options = new DbContextOptionsBuilder<Feed>().AddInterceptors(capture);
if (postgres) options.UseNpgsql(Environment.GetEnvironmentVariable("CURSOR_DB"));
else options.UseSqlite("Data Source=:memory:");
await using var db = new Feed(options.Options);
await db.Database.OpenConnectionAsync();
var connection = db.Database.GetDbConnection();
var source = postgres ? "generate_series(0,199999) AS i" :
    "(WITH RECURSIVE seq(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM seq WHERE i<199999) SELECT i FROM seq)";
await using (var setup = connection.CreateCommand())
{
    setup.CommandText = $$"""
        CREATE TEMP TABLE feed ("Id" integer PRIMARY KEY, "Tenant" integer NOT NULL, "Score" integer NOT NULL);
        INSERT INTO feed SELECT i, i%2, i/128 FROM {{source}};
        CREATE INDEX feed_seek ON feed ("Tenant", "Score" DESC, "Id" ASC);
        ANALYZE feed;
        """;
    await setup.ExecuteNonQueryAsync();
}

var order = new CursorOrder<Row>().Descending(r => r.Score).Ascending(r => r.Id);
#if CURRENT
var pager = compiled ? InertiaCompiledPager.CreateCursor((Feed context, int tenant) =>
    context.Set<Row>().AsNoTracking().Where(r => r.Tenant == tenant), r => r.Score, r => r.Id, true, false) : null;
#else
if (compiled) throw new InvalidOperationException();
#endif
Task<CursorPage<Row>> Load(int tenant, string? cursor)
{
    var request = new CursorRequest(cursor, 25);
#if CURRENT
    if (pager != null) return pager.ToCursorPageAsync(db, tenant, request);
#endif
    return db.Set<Row>().AsNoTracking().Where(r => r.Tenant == tenant).ToCursorPageAsync(order, request);
}

var cases = new List<Probe>();
var plans = new List<object>();
for (var tenant = 0; tenant < 2; tenant++)
{
    var ids = Enumerable.Range(0, 200000).Where(i => i % 2 == tenant).OrderByDescending(i => i / 128).ThenBy(i => i).ToArray();
    const int depth = 75000;
    var boundary = ids[depth - 1];
    var following = ids[depth];
    var anchor = await db.Set<Row>().Where(r => r.Id == boundary || r.Id == following)
        .ToCursorPageAsync(order, new CursorRequest(null, 1));
    var next = anchor.NextCursor ?? throw new InvalidOperationException();
    var previous = "";
    foreach (var direction in new[] { "first", "next", "previous" })
    {
        var cursor = direction switch { "first" => null, "next" => next, _ => previous };
        var offset = direction switch { "first" => 0, "next" => depth, _ => depth - 25 };
        capture.Record = true;
        var page = await Load(tenant, cursor);
        capture.Record = false;
        var probe = new Probe(tenant, cursor, ids[offset..(offset + 25)], page.NextCursor, page.PreviousCursor);
        probe.Check(page);
        if (page.NextCursor == null || (page.PreviousCursor == null) != (direction == "first")) throw new InvalidOperationException(direction);
        if (direction == "next") previous = page.PreviousCursor!;
        if (direction == "previous" && page.NextCursor != next) throw new InvalidOperationException("round trip");
        if (cursor != null) cases.Add(probe);
        var plan = await capture.Explain(connection, postgres);
        plans.Add(new { direction, probe, capture.Sql, capture.Parameters, plan });
    }
}

// Preallocate a microsecond histogram outside the allocation window.
var histogram = new int[1_000_001];
using var process = Process.GetCurrentProcess();
async Task<object> Window(int duration)
{
    var count = 0;
    var queries = capture.Count;
    var cpu = process.TotalProcessorTime;
    var bytes = GC.GetTotalAllocatedBytes(true);
    var start = Stopwatch.GetTimestamp();
    do
    {
        foreach (var probe in cases)
        {
            var before = Stopwatch.GetTimestamp();
            var page = await Load(probe.Tenant, probe.Cursor);
            var us = Stopwatch.GetElapsedTime(before).Ticks / 10;
            histogram[Math.Min(us, histogram.Length - 1)]++;
            probe.Check(page);
            count++;
        }
    } while (Stopwatch.GetElapsedTime(start).TotalSeconds < duration);
    var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
    var allocated = GC.GetTotalAllocatedBytes(true) - bytes;
    var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
    var sql = capture.Count - queries;
    if (sql != count) throw new InvalidOperationException("query count");
    int Percentile(double p)
    {
        var remaining = (int)Math.Ceiling(count * p);
        for (var i = 0; i < histogram.Length; i++) if ((remaining -= histogram[i]) <= 0) return i;
        throw new InvalidOperationException();
    }
    return new { elapsed, count, sql, allocated, cpuMs, p50 = Percentile(.5), p95 = Percentile(.95), p99 = Percentile(.99) };
}
await Window(seconds == 1 ? 1 : 5);
Array.Clear(histogram);
var metrics = await Window(seconds);
Console.WriteLine(JsonSerializer.Serialize(new {
    run = Guid.NewGuid(), runtime = Environment.Version.ToString(), engine = connection.ServerVersion,
    adapter = typeof(InertiaQueryableExtensions).Assembly.GetName().Version!.ToString(3),
    core = typeof(CursorRequest).Assembly.GetName().Version!.ToString(3),
    affinity = OperatingSystem.IsLinux() ? process.ProcessorAffinity.ToInt64() : 0, compiled, postgres, plans, metrics
}));

sealed record Probe(int Tenant, string? Cursor, int[] Ids, string? Next, string? Previous)
{
    public void Check(CursorPage<Row> page)
    {
        if (page.Data.Count != Ids.Length || page.NextCursor != Next || page.PreviousCursor != Previous)
            throw new InvalidOperationException("pagination mismatch");
        for (var i = 0; i < Ids.Length; i++)
        {
            var row = page.Data[i];
            if (row.Id != Ids[i] || row.Tenant != Tenant || row.Score != row.Id / 128)
                throw new InvalidOperationException("row mismatch");
        }
    }
}

sealed class Capture : DbCommandInterceptor
{
    public bool Record { get; set; }
    public int Count { get; private set; }
    public string Sql { get; private set; } = "";
    public Dictionary<string, object?> Parameters { get; private set; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count++;
        if (Record)
        {
            Sql = command.CommandText;
            Parameters = command.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName, p => p.Value);
        }
        return ValueTask.FromResult(result);
    }

    public async Task<List<string>> Explain(DbConnection connection, bool postgres)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = (postgres ? "EXPLAIN (ANALYZE, BUFFERS, TIMING OFF, COSTS OFF) " : "EXPLAIN QUERY PLAN ") + Sql;
        foreach (var (name, value) in Parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync()) lines.Add(reader.GetString(postgres ? 0 : 3));
        return lines;
    }
}

sealed class Feed(DbContextOptions<Feed> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder) => builder.Entity<Row>().ToTable("feed");
}

sealed record Row(int Id, int Tenant, int Score);
