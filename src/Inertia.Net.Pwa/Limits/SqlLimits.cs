using System.Data.Common;
using System.Transactions;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Pwa;

/// <summary>Registers a shared PWA limit store. Use one scope and the same limits on all workers.</summary>
public static class InertiaPwaSqlLimits
{
    /// <summary>Schema for installations that create the tables in a migration.</summary>
    public static string CreateTableSql => """
        CREATE TABLE IF NOT EXISTS inertia_pwa_limits (
            id TEXT PRIMARY KEY, payload TEXT NOT NULL, expires BIGINT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS inertia_pwa_expires ON inertia_pwa_limits (expires, id);
        """;

    /// <summary>Share limits across processes using a persistent SQLite file on the same host.</summary>
    /// <param name="services">The application services.</param>
    /// <param name="createConnection">Create a new, closed Microsoft.Data.Sqlite connection per reservation.</param>
    /// <param name="scope">Stable identifier for the application and environment.</param>
    /// <param name="autoCreateTable">Create the schema on first use. Disable after applying <see cref="CreateTableSql"/>.</param>
    public static IServiceCollection AddInertiaPwaSqliteLimits(this IServiceCollection services,
        Func<IServiceProvider, DbConnection> createConnection, string scope = "default", bool autoCreateTable = true)
    {
        ArgumentNullException.ThrowIfNull(createConnection);
        return SharedLimits.Register(services, scope, sp => new SqlLimits(scope, () => createConnection(sp), autoCreateTable));
    }

    /// <summary>Share limits across workers using one PostgreSQL database.</summary>
    /// <param name="services">The application services.</param>
    /// <param name="createConnection">Create a new, closed Npgsql connection per reservation.</param>
    /// <param name="scope">Stable identifier for the application and environment.</param>
    /// <param name="autoCreateTable">Create the schema on first use. Disable after applying <see cref="CreateTableSql"/>.</param>
    public static IServiceCollection AddInertiaPwaPostgresLimits(this IServiceCollection services,
        Func<IServiceProvider, DbConnection> createConnection, string scope = "default", bool autoCreateTable = true)
    {
        ArgumentNullException.ThrowIfNull(createConnection);
        return SharedLimits.Register(services, scope, sp => new SqlLimits(scope, () => createConnection(sp), autoCreateTable, postgres: true));
    }
}

internal sealed class SqlLimits(string scope, Func<DbConnection> connect, bool autoCreate, bool postgres = false) : SharedLimits(scope)
{
    private volatile bool _ready = !autoCreate;

    protected override async ValueTask<T> UpdateAsync<T>(string[] keys, Func<LimitBatch, T> decide, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // An ambient transaction must never roll back a reservation after a provider call.
        using var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
        await using var db = connect();
        await db.OpenAsync(token).ConfigureAwait(false);
        if (!_ready) await InitializeAsync(db, token).ConfigureAwait(false);
        // Microsoft.Data.Sqlite begins an immediate write transaction before we read.
        await using var tx = await db.BeginTransactionAsync(token).ConfigureAwait(false);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        Add(cmd, "first", keys[0]);
        if (postgres)
        {
            // All push reservations in this scope share the day key. Independent write
            // partitions have separate locks. Read after acquiring the lock for a fresh snapshot.
            cmd.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@first,0))";
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        cmd.CommandText = postgres ? """
            SELECT floor(extract(epoch FROM statement_timestamp())*1000)::bigint, l.id, l.payload
            FROM (VALUES (1)) AS clock(n)
            LEFT JOIN inertia_pwa_limits l ON l.id IN (@first,@second,@third)
                AND l.expires>floor(extract(epoch FROM statement_timestamp())*1000)::bigint
            """ : """
            SELECT clock.ms, l.id, l.payload
            FROM (SELECT CAST(unixepoch('subsec')*1000 AS INTEGER) AS ms FROM pragma_database_list
                  WHERE name='main' AND file<>'') AS clock
            LEFT JOIN inertia_pwa_limits l ON l.id IN (@first,@second,@third) AND l.expires>clock.ms
            """;
        Add(cmd, "second", keys.Length > 1 ? keys[1] : keys[0]);
        Add(cmd, "third", keys.Length > 2 ? keys[2] : keys[0]);
        var values = new string?[keys.Length];
        long now;
        await using (var rows = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await rows.ReadAsync(token).ConfigureAwait(false))
                throw new InvalidOperationException("PWA limits require a persistent database file.");
            now = rows.GetInt64(0);
            do
            {
                if (!rows.IsDBNull(1)) values[Array.IndexOf(keys, rows.GetString(1))] = rows.GetString(2);
            } while (await rows.ReadAsync(token).ConfigureAwait(false));
        }

        var batch = new LimitBatch(now, values);
        var result = decide(batch);
        if (batch.Changes.Count != 0)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = postgres ? """
                DELETE FROM inertia_pwa_limits WHERE id IN
                    (SELECT id FROM inertia_pwa_limits WHERE expires<=@now ORDER BY expires,id LIMIT 4 FOR UPDATE SKIP LOCKED)
                """ : """
                DELETE FROM inertia_pwa_limits WHERE id IN
                    (SELECT id FROM inertia_pwa_limits WHERE expires<=@now ORDER BY expires,id LIMIT 4)
                """;
            Add(cmd, "now", now);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

            foreach (var (index, change) in batch.Changes)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT INTO inertia_pwa_limits (id,payload,expires) VALUES (@id,@data,@expires)
                    ON CONFLICT(id) DO UPDATE SET payload=excluded.payload, expires=excluded.expires
                    """;
                Add(cmd, "id", keys[index]);
                Add(cmd, "data", change.Data);
                Add(cmd, "expires", change.Expires);
                if (await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
                    throw new InvalidOperationException("Failed to persist a PWA limit reservation.");
            }
        }
        await tx.CommitAsync(token).ConfigureAwait(false);
        return result;
    }

    private async Task InitializeAsync(DbConnection db, CancellationToken token)
    {
        // Release CREATE INDEX's table lock before taking any budget lock. Otherwise a
        // concurrent reservation can hold the budget lock while waiting to write the table.
        await using var tx = await db.BeginTransactionAsync(token).ConfigureAwait(false);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (postgres)
        {
            // CREATE TABLE IF NOT EXISTS alone can race during concurrent first use.
            cmd.CommandText = "SELECT pg_advisory_xact_lock(hashtext('inertia_pwa_limits'))";
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        if (!_ready)
        {
            cmd.CommandText = InertiaPwaSqlLimits.CreateTableSql;
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }
        await tx.CommitAsync(token).ConfigureAwait(false);
        _ready = true;
    }

    private static void Add(DbCommand cmd, string name, object value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }
}
