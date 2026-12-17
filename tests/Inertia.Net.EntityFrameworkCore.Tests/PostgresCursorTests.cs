#if NET10_0
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Inertia.Net.EntityFrameworkCore.Tests;

public sealed class PostgresCursorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Composite_pages_seek_to_a_deep_boundary_with_a_tenant_filter(bool descending)
    {
        var connectionString = Environment.GetEnvironmentVariable("POSTGRES_URL");
        Assert.SkipWhen(string.IsNullOrEmpty(connectionString), "POSTGRES_URL is not set");
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using (var setup = new NpgsqlCommand("""
            CREATE TEMP TABLE cursor_rows ("Id" integer, "Tenant" integer, "Created" integer);
            INSERT INTO cursor_rows SELECT id, id % 2, id / 100000 FROM generate_series(1, 250000) AS id;
            CREATE INDEX ON cursor_rows ("Tenant", "Created", "Id");
            ANALYZE cursor_rows;
            """, connection))
        {
            await setup.ExecuteNonQueryAsync(ct);
        }

        using var capture = new Capture();
        await using var db = new CursorDb(new DbContextOptionsBuilder<CursorDb>()
            .UseNpgsql(connection).AddInterceptors(capture).Options);
        const int boundary = 195_005;
        var step = descending ? -2 : 2;
        var query = db.Set<Row>().Where(row => row.Tenant == 1);
        Task<CursorPage<Row>> Load(IQueryable<Row> source, string? cursor = null, int size = 25) =>
            source.ToCursorPageAsync(row => row.Created, row => row.Id, new CursorRequest(cursor, size), descending, ct: ct);
        var anchor = await Load(query.Where(row => row.Id == boundary || row.Id == boundary + step), size: 1);
        Assert.Equal(boundary, Assert.Single(anchor.Data).Id);
        Assert.NotNull(anchor.NextCursor);

        var next = await Load(query, anchor.NextCursor);
        Assert.Equal(Enumerable.Range(1, 25).Select(n => boundary + n * step), next.Data.Select(row => row.Id));
        Assert.NotNull(next.PreviousCursor);
        async Task AssertSeekAsync()
        {
            await using var explain = capture.TakeCommand();
            explain.CommandText = "EXPLAIN (ANALYZE, COSTS OFF, TIMING OFF) " + explain.CommandText;
            await using var reader = await explain.ExecuteReaderAsync(ct);
            var plan = new List<string>();
            while (await reader.ReadAsync(ct)) plan.Add(reader.GetString(0));
            Assert.Contains(plan, line => line.Contains("Index Cond:", StringComparison.Ordinal)
                && line.Contains(descending ? "\"Created\" <=" : "\"Created\" >=", StringComparison.Ordinal));
            TestContext.Current.TestOutputHelper!.WriteLine(string.Join('\n', plan));
        }

        await AssertSeekAsync();
        var previous = await Load(query, next.PreviousCursor);
        Assert.Equal(Enumerable.Range(-24, 25).Select(n => boundary + n * step), previous.Data.Select(row => row.Id));
        var compiled = InertiaCompiledPager.CreateCursor((CursorDb context, int tenant) =>
            context.Set<Row>().Where(row => row.Tenant == tenant), row => row.Created, row => row.Id, descending, descending);
        var compiledNext = await compiled.ToCursorPageAsync(db, 1, new CursorRequest(anchor.NextCursor, 25), ct: ct);
        Assert.Equal(next.Data.Select(row => row.Id), compiledNext.Data.Select(row => row.Id));
        Assert.Equal(next.GetScrollMetadata(), compiledNext.GetScrollMetadata());
        await AssertSeekAsync();
        var compiledPrevious = await compiled.ToCursorPageAsync(db, 1, new CursorRequest(compiledNext.PreviousCursor, 25), ct: ct);
        Assert.Equal(previous.Data.Select(row => row.Id), compiledPrevious.Data.Select(row => row.Id));
        var other = await compiled.ToCursorPageAsync(db, 0, new CursorRequest(anchor.NextCursor, 25), ct: ct);
        Assert.Equal(25, other.Data.Count);
        Assert.All(other.Data, row => Assert.Equal(0, row.Tenant));
        Task<CursorPage<Row>> LoadComparison(string? cursor) => query.ToCursorPageWithComparisonAsync(
            row => row.Created, row => row.Id, new CursorRequest(cursor, 25),
            (left, leftId, right, rightId) => EF.Functions.GreaterThan(ValueTuple.Create(left, leftId), ValueTuple.Create(right, rightId)),
            descending, ct: ct);
        var comparison = await LoadComparison(anchor.NextCursor);
        Assert.Equal(next.Data.Select(row => row.Id), comparison.Data.Select(row => row.Id));
        Assert.Equal(next.PreviousCursor, comparison.PreviousCursor);
        await using (var explain = capture.TakeCommand())
        {
            explain.CommandText = "EXPLAIN (ANALYZE, COSTS OFF, TIMING OFF) " + explain.CommandText;
            await using var reader = await explain.ExecuteReaderAsync(ct);
            var plan = new List<string>();
            while (await reader.ReadAsync(ct)) plan.Add(reader.GetString(0));
            Assert.Contains(plan, line => line.Contains("Index Cond:", StringComparison.Ordinal) && line.Contains("ROW(", StringComparison.Ordinal));
            Assert.DoesNotContain(plan, line => line.Contains("Rows Removed by Filter:", StringComparison.Ordinal));
        }

        Assert.Equal(previous.Data.Select(row => row.Id), (await LoadComparison(comparison.PreviousCursor)).Data.Select(row => row.Id));
    }

    // Npgsql refuses a DateTime that is not UTC, or a DateTimeOffset with an offset, for timestamptz. A hand-edited cursor with one
    // loads the first page, like any invalid cursor, on every EF path.
    [Theory]
    [InlineData("2026-01-01T00:00:05")]
    [InlineData("2026-01-01T00:00:05+02:00")]
    public async Task A_cursor_value_the_provider_rejects_loads_the_first_page(string stamp)
    {
        var connectionString = Environment.GetEnvironmentVariable("POSTGRES_URL");
        Assert.SkipWhen(string.IsNullOrEmpty(connectionString), "POSTGRES_URL is not set");
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var db = new StampDb(new DbContextOptionsBuilder<StampDb>().UseNpgsql(connection).Options);
        var rows = db.Set<StampRow>();
        var json = stamp.Contains('+', StringComparison.Ordinal);
        string Cursor(params object[] values) => System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(new object[] { "a" }.Concat(values).ToArray())));
        var single = Cursor(stamp);
        var composite = Cursor(stamp, 5);
        int[] first = [1, 2, 3];
        void AssertFirst<T>(CursorPage<T> page, Func<T, int> id)
        {
            Assert.Equal(first, page.Data.Select(id));
            Assert.Null(page.PreviousCursor);
        }

        // The cursors the library writes still work.
        var valid = await rows.ToCursorPageAsync(r => r.Created, r => r.Id, new CursorRequest(null, 3), ct: ct);
        Assert.Equal([4, 5, 6], (await rows.ToCursorPageAsync(r => r.Created, r => r.Id, new CursorRequest(valid.NextCursor, 3), ct: ct)).Data.Select(r => r.Id));

        if (json)
        {
            AssertFirst(await rows.ToCursorPageAsync(r => r.Stamp, new CursorRequest(single, 3), ct: ct), r => r.Id);
            AssertFirst(await rows.ToCursorPageAsync(r => r.Stamp, r => r.Id, new CursorRequest(composite, 3), ct: ct), r => r.Id);
            AssertFirst(await rows.ToCursorPageAsync(new CursorOrder<StampRow>().Ascending(r => r.Stamp).Ascending(r => r.Id),
                new CursorRequest(composite, 3), ct: ct), r => r.Id);
            var pager = InertiaCompiledPager.CreateCursor((StampDb context, int tenant) =>
                context.Set<StampRow>().Where(r => r.Tenant == tenant), r => r.Stamp, r => r.Id);
            AssertFirst(await pager.ToCursorPageAsync(db, 1, new CursorRequest(composite, 3), ct: ct), r => r.Id);
        }
        else
        {
            AssertFirst(await rows.ToCursorPageAsync(r => r.Created, new CursorRequest(single, 3), ct: ct), r => r.Id);
            AssertFirst(await rows.ToCursorPageAsync(r => r.Created, r => r.Id, new CursorRequest(composite, 3), ct: ct), r => r.Id);
            AssertFirst(await rows.ToCursorPageAsync(new CursorOrder<StampRow>().Ascending(r => r.Created).Ascending(r => r.Id),
                new CursorRequest(composite, 3), ct: ct), r => r.Id);
            AssertFirst(await rows.ToCursorPageWithComparisonAsync(r => r.Created, r => r.Id, new CursorRequest(composite, 3),
                (left, leftId, right, rightId) => EF.Functions.GreaterThan(ValueTuple.Create(left, leftId), ValueTuple.Create(right, rightId)),
                ct: ct), r => r.Id);
            var pager = InertiaCompiledPager.CreateCursor((StampDb context, int tenant) =>
                context.Set<StampRow>().Where(r => r.Tenant == tenant), r => r.Created, r => r.Id);
            AssertFirst(await pager.ToCursorPageAsync(db, 1, new CursorRequest(composite, 3), ct: ct), r => r.Id);
        }
    }

    private sealed class StampDb(DbContextOptions<StampDb> options) : DbContext(options)
    {
        // A failed parameter write can discard the physical connection and its temporary tables.
        protected override void OnModelCreating(ModelBuilder builder) => builder.Entity<StampRow>().ToSqlQuery("""
            SELECT id AS "Id", 1 AS "Tenant",
                timestamptz '2026-01-01 00:00:00+00' + id * interval '1 second' AS "Created",
                timestamptz '2026-01-01 00:00:00+00' + id * interval '1 second' AS "Stamp"
            FROM generate_series(1, 10) AS id
            """);
    }

    private sealed class StampRow
    {
        public int Id { get; set; }
        public int Tenant { get; set; }
        public DateTime Created { get; set; }
        public DateTimeOffset Stamp { get; set; }
    }

    private sealed class Capture : DbCommandInterceptor, IDisposable
    {
        private NpgsqlCommand? _command;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _command?.Dispose();
            _command = ((NpgsqlCommand)command).Clone();
            return ValueTask.FromResult(result);
        }

        public NpgsqlCommand TakeCommand()
        {
            var command = _command!;
            _command = null;
            return command;
        }

        public void Dispose() => _command?.Dispose();
    }

    private sealed class CursorDb(DbContextOptions<CursorDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder) => builder.Entity<Row>().ToTable("cursor_rows");
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public int Tenant { get; set; }
        public int Created { get; set; }
    }
}
#endif
