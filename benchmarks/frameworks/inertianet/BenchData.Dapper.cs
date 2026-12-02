using Dapper;
using Npgsql;

namespace InertiaNetBench;

/// <summary>The queries behind the routes with Dapper over Npgsql: the same SQL as BenchData.Npgsql.cs, without EF Core (BenchDb.cs is the EF Core version).</summary>
public sealed class BenchData(NpgsqlDataSource db)
{
    private sealed record TodoRow(int Id, string Title, bool Done, int Priority, string Assignee, DateOnly DueAt);

    public Task<Page<TodoItem>> TodosAsync(PageRequest request, CancellationToken ct) =>
        Pagination.PaginateAsync(request, async (skip, take, token) =>
        {
            await using var connection = await db.OpenConnectionAsync(token);
            var rows = await connection.QueryAsync<TodoRow>(new CommandDefinition(
                "SELECT id, title, done, priority, assignee, due_at AS DueAt FROM todos ORDER BY created_at DESC, id DESC LIMIT @take OFFSET @skip",
                new { take, skip }, cancellationToken: token));
            return (IReadOnlyList<TodoItem>)rows
                .Select(r => new TodoItem(r.Id, r.Title, r.Done, r.Priority, r.Assignee, r.DueAt)).ToList();
        }, ct: ct);

    public async Task<Stats> StatsAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var rows = (await connection.QueryAsync<AssigneeStats>(new CommandDefinition(
            "SELECT assignee, count(*)::int AS total, (count(*) FILTER (WHERE done))::int AS done, sum(priority)::int AS prioritySum FROM todos GROUP BY assignee ORDER BY assignee",
            cancellationToken: ct))).AsList();
        return new Stats(rows.Sum(r => r.Total), rows.Sum(r => r.Done), rows);
    }

    public async Task AddSubmissionAsync(string title, int priority, string assignee, DateOnly due, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO submissions (title, priority, assignee, due_at) VALUES (@title, @priority, @assignee, @due)",
            new { title, priority, assignee, due }, cancellationToken: ct));
    }
}

internal static class BenchDataServices
{
    public static IServiceCollection AddBenchData(this IServiceCollection services, string connectionString) =>
        services.AddSingleton(NpgsqlDataSource.Create(connectionString)).AddScoped<BenchData>();
}
