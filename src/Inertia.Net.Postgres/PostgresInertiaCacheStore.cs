using Inertia.Net.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Inertia.Net;

/// <summary>Settings of the PostgreSQL <see cref="IInertiaCacheStore"/> (see <see cref="InertiaPostgresCacheExtensions.AddInertiaPostgresCache"/>).</summary>
public sealed class InertiaPostgresCacheOptions
{
    /// <summary>The connection string. Null uses the <see cref="NpgsqlDataSource"/> registered in the services.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>The table, one per app sharing a database. Default <c>inertia_cache</c>; a schema-qualified name (<c>cache.inertia</c>) is allowed.</summary>
    public string TableName { get; set; } = "inertia_cache";

    /// <summary>
    /// Creates the table on first use (<c>CREATE UNLOGGED TABLE IF NOT EXISTS</c>). Default true. Set false when migrations manage the
    /// schema, and run <see cref="CreateTableSql"/> from one.
    /// </summary>
    public bool AutoCreateTable { get; set; } = true;

    /// <summary>
    /// The SQL that creates the cache table and its indexes, for a migration when <see cref="AutoCreateTable"/> is off
    /// (EF Core: <c>migrationBuilder.Sql(InertiaPostgresCacheOptions.CreateTableSql())</c>). Safe to run more than once. The table is
    /// <c>UNLOGGED</c>: a cache needs no crash safety, and skipping the WAL makes writes cheaper.
    /// </summary>
    /// <param name="tableName">The table, optionally schema-qualified.</param>
    public static string CreateTableSql(string tableName = "inertia_cache")
    {
        var table = PostgresLiveBackplane.ValidTableName(tableName, nameof(tableName));
        var name = table.Contains('.', StringComparison.Ordinal) ? table[(table.IndexOf('.', StringComparison.Ordinal) + 1)..] : table;
        return $"""
            CREATE UNLOGGED TABLE IF NOT EXISTS {table} (
                key text PRIMARY KEY,
                value bytea NOT NULL,
                expires_at timestamptz NOT NULL,
                tags text[] NOT NULL
            );
            CREATE INDEX IF NOT EXISTS {name}_tags_idx ON {table} USING gin (tags);
            CREATE INDEX IF NOT EXISTS {name}_expires_at_idx ON {table} (expires_at);
            """;
    }
}

/// <summary>Registers the PostgreSQL cache store.</summary>
public static class InertiaPostgresCacheExtensions
{
    /// <summary>
    /// Keeps cached props (<see cref="InertiaProp.Cache(string, TimeSpan)"/>) and SSR renders in a PostgreSQL table, shared by every app
    /// instance, so a deployment that already has PostgreSQL needs no Redis: <c>services.AddInertiaPostgresCache(o =&gt; o.ConnectionString = pg)</c>,
    /// or leave <c>ConnectionString</c> unset to use the registered <see cref="NpgsqlDataSource"/>. It replaces the in-memory store.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">Sets the connection and table.</param>
    public static IServiceCollection AddInertiaPostgresCache(this IServiceCollection services, Action<InertiaPostgresCacheOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<InertiaPostgresCacheOptions>();
        if (configure is not null) options.Configure(configure);
        options.Validate(static o => { try { PostgresLiveBackplane.ValidTableName(o.TableName, nameof(o.TableName)); return true; } catch (ArgumentException) { return false; } },
            "InertiaPostgresCacheOptions.TableName must be an identifier, optionally schema-qualified.").ValidateOnStart();
        services.Replace(ServiceDescriptor.Singleton<IInertiaCacheStore>(static sp => new PostgresInertiaCacheStore(
            sp.GetRequiredService<IOptions<InertiaPostgresCacheOptions>>().Value, sp.GetService<NpgsqlDataSource>())));
        return services;
    }
}

/// <summary>
/// Cached props and SSR renders in one <c>UNLOGGED</c> table: a row per entry with its expiry and tags (a <c>text[]</c> with a GIN index).
/// Each operation is one statement. Expired rows are never read, and every 1,024th write deletes up to 1,000 of them. The kind tags
/// (<see cref="InertiaCacheTags.Props"/>, <see cref="InertiaCacheTags.Ssr"/>) are implied by the key, so clearing a kind matches the key prefix.
/// Large values are compressed by PostgreSQL itself (TOAST).
/// </summary>
internal sealed class PostgresInertiaCacheStore : IInertiaCacheStore, IDisposable
{
    private const int SweepEvery = 1024;
    private const int SweepBatch = 4 * SweepEvery; // more than one cadence of writes, so a backlog of expired rows shrinks
    private readonly NpgsqlDataSource _source;
    private readonly bool _ownsSource;
    private readonly InertiaPostgresCacheOptions _options;
    private readonly string _get, _set, _remove, _removeTag, _clearKind, _sweep;
    private readonly SemaphoreSlim _tableGate = new(1, 1);
    private volatile bool _tableReady;
    private int _writes;

    public PostgresInertiaCacheStore(InertiaPostgresCacheOptions options, NpgsqlDataSource? registered)
    {
        _options = options;
        var table = PostgresLiveBackplane.ValidTableName(options.TableName, nameof(options.TableName));
        if (options.ConnectionString is { } connectionString)
        {
            _source = new NpgsqlSlimDataSourceBuilder(connectionString).EnableTransportSecurity().EnableArrays().Build();
            _ownsSource = true;
        }
        else
        {
            _source = registered ?? throw new InvalidOperationException("Set InertiaPostgresCacheOptions.ConnectionString or register an NpgsqlDataSource.");
        }

        _get = $"SELECT value FROM {table} WHERE key = $1 AND expires_at > now()";
        _set = $"""
            INSERT INTO {table} (key, value, expires_at, tags) VALUES ($1, $2, now() + $3 * interval '1 millisecond', $4)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
            """;
        _remove = $"DELETE FROM {table} WHERE key = $1";
        _removeTag = $"DELETE FROM {table} WHERE tags @> ARRAY[$1]";
        _clearKind = $"DELETE FROM {table} WHERE starts_with(key, $1) OR tags @> ARRAY[$2]";
        _sweep = $"DELETE FROM {table} WHERE ctid = ANY(ARRAY(SELECT ctid FROM {table} WHERE expires_at < now() LIMIT {SweepBatch}))";
    }

    public void Dispose()
    {
        if (_ownsSource) _source.Dispose();
        _tableGate.Dispose();
    }

    public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        await using var command = _source.CreateCommand(_get);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        return await command.ExecuteScalarAsync(cancellationToken) as byte[];
    }

    public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        var ttl = (long)Math.Ceiling(options.Expiration.TotalMilliseconds);
        if (ttl <= 0)
        {
            await RemoveAsync(key, cancellationToken);
            return;
        }

        await EnsureTableAsync(cancellationToken);
        var implied = key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        await using (var command = _source.CreateCommand(_set))
        {
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
            command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = value });
            command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = ttl });
            command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. options.Tags.Where(t => t != implied).Distinct(StringComparer.Ordinal)] });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (Interlocked.Increment(ref _writes) % SweepEvery == 0)
        {
            await using var sweep = _source.CreateCommand(_sweep);
            await sweep.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        await using var command = _source.CreateCommand(_remove);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tag);
        await EnsureTableAsync(cancellationToken);
        var kind = tag switch { InertiaCacheTags.Props => "inertia:prop:", InertiaCacheTags.Ssr => "inertia:ssr:", _ => null };
        await using var command = _source.CreateCommand(kind is null ? _removeTag : _clearKind);
        if (kind is not null) command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = kind });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = tag });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async ValueTask EnsureTableAsync(CancellationToken cancellationToken)
    {
        if (_tableReady || !_options.AutoCreateTable) return;
        await _tableGate.WaitAsync(cancellationToken);
        try
        {
            if (_tableReady) return;
            // CREATE ... IF NOT EXISTS still races between app instances on a fresh database: a transaction-scoped advisory lock
            // keyed on the table name lets one instance create it while the others wait.
            await using var connection = await _source.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext($1))", connection, transaction))
            {
                gate.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "inertia-cache:" + _options.TableName });
                await gate.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var create = new NpgsqlCommand(InertiaPostgresCacheOptions.CreateTableSql(_options.TableName), connection, transaction))
            {
                await create.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            _tableReady = true;
        }
        finally
        {
            _tableGate.Release();
        }
    }
}
