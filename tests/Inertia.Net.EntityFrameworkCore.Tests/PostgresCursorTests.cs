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
