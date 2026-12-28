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

internal sealed class SqlLimits(string scope, Func<DbConnection> connect, bool autoCreate, bool postgres = false) : SharedLimits(scope, postgres ? "postgres" : "sqlite")
{
    private volatile bool _ready = !autoCreate;

    // A write touches just one partition. PostgreSQL serializes its conditional upsert on the primary key.
    // Always exclude the current key from the bounded sweep so the CTE cannot also delete the updated row.
    protected override async ValueTask<TimeSpan> WriteAsync(string key, int limit, TimeSpan window, CancellationToken token)
    {
        if (!postgres) return await base.WriteAsync(key, limit, window, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        using var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
        await using var db = connect();
        await db.OpenAsync(token).ConfigureAwait(false);
        if (!_ready) await InitializeAsync(db, token).ConfigureAwait(false);
        await using var cmd = db.CreateCommand();
        Add(cmd, "key", key);
        Add(cmd, "maximum", limit);
        Add(cmd, "windowMs", (long)window.TotalMilliseconds);
        cmd.CommandText = """
            WITH clock AS (SELECT floor(extract(epoch FROM statement_timestamp())*1000)::bigint AS ms),
            sweep AS (
              DELETE FROM inertia_pwa_limits WHERE id IN
                (SELECT id FROM inertia_pwa_limits WHERE expires <= (SELECT ms FROM clock) AND id <> @key
                 ORDER BY expires,id LIMIT 4 FOR UPDATE SKIP LOCKED)
            )
            INSERT INTO inertia_pwa_limits AS w (id,payload,expires)
            VALUES (@key, '1', (SELECT ms FROM clock) + @windowMs)
            ON CONFLICT(id) DO UPDATE SET
              payload = CASE WHEN w.expires <= (SELECT ms FROM clock) THEN '1' ELSE (w.payload::integer + 1)::text END,
              expires = CASE WHEN w.expires <= (SELECT ms FROM clock) THEN excluded.expires ELSE w.expires END
            WHERE w.expires <= (SELECT ms FROM clock) OR w.payload::integer < @maximum
            """;
        if (await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) == 1) return TimeSpan.Zero;
        // A separate statement sees the winner of a concurrent insert, even if it committed during the upsert.
        cmd.Parameters.Clear();
        Add(cmd, "key", key);
        cmd.CommandText = """
            SELECT expires - floor(extract(epoch FROM statement_timestamp())*1000)::bigint
            FROM inertia_pwa_limits WHERE id=@key
            """;
        return TimeSpan.FromMilliseconds(Math.Clamp(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false) is long retry ?
            retry : 1, 1, (long)window.TotalMilliseconds));
    }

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
            const string sweep = """
                WITH sweep AS (
                  DELETE FROM inertia_pwa_limits WHERE id IN
                    (SELECT id FROM inertia_pwa_limits WHERE expires<=@now AND id NOT IN (@first,@second,@third)
                     ORDER BY expires,id LIMIT 4 FOR UPDATE SKIP LOCKED)
                )
                """;
            Add(cmd, "now", now);
            if (!postgres)
            {
                cmd.CommandText = """
                    DELETE FROM inertia_pwa_limits WHERE id IN
                        (SELECT id FROM inertia_pwa_limits WHERE expires<=@now ORDER BY expires,id LIMIT 4)
                    """;
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                cmd.Parameters.Clear();
            }
            // Only the day, event and (for new owners) rate rows change. Send them as a single command.
            var rowsChanged = 0;
            foreach (var (index, change) in batch.Changes)
            {
                Add(cmd, "id" + rowsChanged, keys[index]);
                Add(cmd, "data" + rowsChanged, change.Data);
                Add(cmd, "expires" + rowsChanged, change.Expires);
                rowsChanged++;
            }
            cmd.CommandText = (postgres ? sweep : "") + """
                 INSERT INTO inertia_pwa_limits (id,payload,expires) VALUES (@id0,@data0,@expires0)
                """ + (rowsChanged >= 2 ? ",(@id1,@data1,@expires1)" : "") +
                (rowsChanged == 3 ? ",(@id2,@data2,@expires2)" : "") +
                " ON CONFLICT(id) DO UPDATE SET payload=excluded.payload, expires=excluded.expires";
            if (await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) != rowsChanged)
                throw new InvalidOperationException("Failed to persist a PWA limit reservation.");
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
