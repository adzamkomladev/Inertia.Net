using System.Threading.Channels;
using Inertia.Net.Postgres;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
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
    /// Removes expired entries in the background on the first write and after every 1,024 successful writes (the same sweep applies <see cref="MaxSsrEntries"/>). Disable when database maintenance
    /// already deletes expired rows. Expiration on reads applies either way.
    /// </summary>
    public bool AutoRemoveExpired { get; set; } = true;

    /// <summary>
    /// The most SSR renders kept at once. The render key includes the page URL with its query string, so without a cap any visitor can
    /// add rows until the disk fills. The background sweep (on the first write, then every 1,024) removes the renders closest to expiring past the cap, so
    /// the table can hold up to 1,024 more per app instance until the next sweep or until they expire. Default 10,000; null for no cap. Must be positive.
    /// </summary>
    public int? MaxSsrEntries { get; set; } = 10_000;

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
            CREATE INDEX IF NOT EXISTS {name}_ssr_expires_at_idx ON {table} (expires_at) WHERE starts_with(key, 'inertia:ssr:');
            DO $inertia$ BEGIN
              -- lz4 TOAST (PostgreSQL 14+, built with lz4) writes large values about 3x faster than pglz and reads them faster; left as is elsewhere.
              IF current_setting('server_version_num')::int >= 140000 AND EXISTS (SELECT 1 FROM pg_attribute
                  WHERE attrelid = to_regclass('{table}') AND attname = 'value' AND attcompression = '') THEN
                ALTER TABLE {table} ALTER COLUMN value SET COMPRESSION lz4;
              END IF;
            EXCEPTION WHEN feature_not_supported OR invalid_parameter_value THEN NULL;
            END $inertia$;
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
        options.Validate(static o => o.MaxSsrEntries is null or > 0, "InertiaPostgresCacheOptions.MaxSsrEntries must be positive, or null for no cap.");
        options.Validate(static o => { try { PostgresLiveBackplane.ValidTableName(o.TableName, nameof(o.TableName)); return true; } catch (ArgumentException) { return false; } },
            "InertiaPostgresCacheOptions.TableName must be an identifier, optionally schema-qualified.").ValidateOnStart();
        services.Replace(ServiceDescriptor.Singleton<IInertiaCacheStore>(static sp => new PostgresInertiaCacheStore(
            sp.GetRequiredService<IOptions<InertiaPostgresCacheOptions>>().Value, sp.GetService<NpgsqlDataSource>(),
            sp.GetService<ILogger<PostgresInertiaCacheStore>>())));
        return services;
    }
}

/// <summary>
/// Cached props and SSR renders in one <c>UNLOGGED</c> table: a row per entry with its expiry and tags (a <c>text[]</c> with a GIN index).
/// Expired rows are never read. A coalesced background sweep deletes up to 4,096 of them. The kind tags
/// (<see cref="InertiaCacheTags.Props"/>, <see cref="InertiaCacheTags.Ssr"/>) are implied by the key, so clearing a kind matches the key prefix.
/// Large values are compressed by PostgreSQL itself (TOAST).
/// </summary>
internal sealed partial class PostgresInertiaCacheStore : IInertiaCacheStore, IInertiaBulkPropStore, IDisposable, IAsyncDisposable
{
    private const int SweepEvery = 1024;
    private const int SweepBatch = 4 * SweepEvery; // more than one cadence of writes, so a backlog of expired rows shrinks
    private readonly NpgsqlDataSource _source;
    private readonly bool _ownsSource;
    private readonly InertiaPostgresCacheOptions _options;
    private readonly string _get, _getMany, _set, _remove, _removeTag, _clearKind;
    private readonly (string Sql, long Lock)[] _sweeps;
    private readonly SemaphoreSlim _tableGate = new(1, 1);
    private volatile bool _tableReady;
    private int _writes;
    private int _disposed;
    private readonly Channel<byte>? _sweepRequests;
    private readonly CancellationTokenSource? _stopping;
    private readonly Task? _sweeper;
    private readonly ILogger<PostgresInertiaCacheStore>? _logger;
    private readonly string _table;

    public PostgresInertiaCacheStore(InertiaPostgresCacheOptions options, NpgsqlDataSource? registered, ILogger<PostgresInertiaCacheStore>? logger)
    {
        _options = options;
        _logger = logger;
        var table = PostgresLiveBackplane.ValidTableName(options.TableName, nameof(options.TableName));
        if (options.ConnectionString is { } connectionString)
        {
            _source = OwnedSource(connectionString);
            _ownsSource = true;
        }
        else
        {
            _source = registered ?? throw new InvalidOperationException("Set InertiaPostgresCacheOptions.ConnectionString or register an NpgsqlDataSource.");
        }

        _get = $"SELECT value FROM {table} WHERE key = $1 AND expires_at > now()";
        _getMany = $"SELECT key, value FROM {table} WHERE key = ANY($1) AND expires_at > now()";
        _set = $"""
            INSERT INTO {table} (key, value, expires_at, tags) VALUES ($1, $2, now() + $3 * interval '1 millisecond', $4)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
            """;
        _remove = $"DELETE FROM {table} WHERE key = $1";
        _removeTag = $"DELETE FROM {table} WHERE tags @> ARRAY[$1]";
        _clearKind = $"DELETE FROM {table} WHERE starts_with(key, $1) OR tags @> ARRAY[$2]";
        // The cap first. The expiry delete skips rows another transaction holds, so it never waits behind one. Each has its own advisory lock (expiry keeps the
        // key older versions use), so an instance busy with one never makes another skip the other.
        List<(string, long)> sweeps = [];
        if (options.MaxSsrEntries is { } max)
        {
            // By row version, as the expiry sweep: a render refreshed while the sweep runs is a new row version and survives it. The surplus is
            // chosen first, at most four batches of it (FOR UPDATE would also lock every row OFFSET skips); then a batch of those that no other
            // transaction holds is locked.
            sweeps.Add(($"DELETE FROM {table} WHERE ctid = ANY(ARRAY(SELECT ctid FROM {table} WHERE ctid = ANY(ARRAY("
                + $"SELECT ctid FROM {table} WHERE starts_with(key, 'inertia:ssr:') ORDER BY expires_at DESC OFFSET {max} LIMIT {SweepBatch * 4})) "
                + $"LIMIT {SweepBatch} FOR UPDATE SKIP LOCKED))", 1L << 32));
        }

        if (options.AutoRemoveExpired)
            sweeps.Add(($"DELETE FROM {table} WHERE ctid = ANY(ARRAY(SELECT ctid FROM {table} WHERE expires_at < now() LIMIT {SweepBatch} FOR UPDATE SKIP LOCKED))", 0));

        _sweeps = [.. sweeps];
        _table = table;
        if (_sweeps.Length > 0)
        {
            _sweepRequests = Channel.CreateBounded<byte>(new BoundedChannelOptions(1) { SingleReader = true });
            _stopping = new CancellationTokenSource();
            _sweeper = SweepAsync(_sweepRequests.Reader, _stopping.Token);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping?.Cancel();
        _sweeper?.GetAwaiter().GetResult();
        _stopping?.Dispose();
        if (_ownsSource) _source.Dispose();
        _tableGate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_stopping is not null) await _stopping.CancelAsync().ConfigureAwait(false);
        if (_sweeper is not null) await _sweeper.ConfigureAwait(false);
        _stopping?.Dispose();
        if (_ownsSource) await _source.DisposeAsync().ConfigureAwait(false);
        _tableGate.Dispose();
    }

    public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        await using var command = _source.CreateCommand(_get);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        return await command.ExecuteScalarAsync(cancellationToken) as byte[];
    }

    // A handful of fixed statements on a pool only this store uses, which never changes session state: prepare them once per connection
    // (a read skips parse and plan) and skip the reset each pooled connection would otherwise run before its next command. Settings the
    // connection string names win, so "Max Auto Prepare=0" opts out (needed for PgBouncer before 1.21 in transaction mode).
    internal static NpgsqlDataSource OwnedSource(string connectionString)
    {
        var builder = new NpgsqlSlimDataSourceBuilder(connectionString).EnableTransportSecurity().EnableArrays();
        var given = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = connectionString };
        if (!given.ContainsKey("Max Auto Prepare") && !given.ContainsKey("MaxAutoPrepare")) builder.ConnectionStringBuilder.MaxAutoPrepare = 16;
        if (!given.ContainsKey("No Reset On Close") && !given.ContainsKey("NoResetOnClose")) builder.ConnectionStringBuilder.NoResetOnClose = true;
        return builder.Build();
    }

    public async ValueTask<IReadOnlyDictionary<InertiaCacheKey, ReadOnlyMemory<byte>>> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        var names = keys.ToDictionary(static key => key.ToString(), StringComparer.Ordinal);
        await using var command = _source.CreateCommand(_getMany);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. names.Keys] });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new Dictionary<InertiaCacheKey, ReadOnlyMemory<byte>>();
        while (await reader.ReadAsync(cancellationToken))
            values.Add(names[reader.GetString(0)], reader.GetFieldValue<byte[]>(1));
        return values;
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

        // On each instance's first write as well, so replicas that restart before 1,024 writes still prune a shared table.
        if (_sweepRequests is not null && (uint)Interlocked.Increment(ref _writes) % SweepEvery == 1)
            _sweepRequests.Writer.TryWrite(0);
    }

    private async Task SweepAsync(ChannelReader<byte> requests, CancellationToken stopping)
    {
        try
        {
            await foreach (var _ in requests.ReadAllAsync(stopping).ConfigureAwait(false))
            {
                // Each statement in its own transaction, so one that fails or times out (a locked expired row) never undoes the other.
                foreach (var (sql, slot) in _sweeps)
                {
                    stopping.ThrowIfCancellationRequested();
                    try
                    {
                        await using var connection = await _source.OpenConnectionAsync(stopping).ConfigureAwait(false);
                        await using var transaction = await connection.BeginTransactionAsync(stopping).ConfigureAwait(false);
                        // Resolve aliases like "cache" and "public.cache" to the same table identity.
                        await using var gate = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(6873046000000000000 + $2 + to_regclass($1)::oid::bigint)", connection, transaction);
                        gate.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _table });
                        gate.Parameters.Add(new NpgsqlParameter<long> { TypedValue = slot });
                        if (await gate.ExecuteScalarAsync(stopping).ConfigureAwait(false) is not true) continue; // another instance runs this one

                        await using var sweep = new NpgsqlCommand(sql, connection, transaction);
                        var removed = await sweep.ExecuteNonQueryAsync(stopping).ConfigureAwait(false);
                        await transaction.CommitAsync(stopping).ConfigureAwait(false);
                        // More may be left: after a full expiry batch, or after any SSR pruning (a locked victim can leave a batch short).
                        if (removed >= SweepBatch || (slot != 0 && removed > 0)) _sweepRequests!.Writer.TryWrite(0);
                    }
                    catch (Exception ex)
                    {
                        if (stopping.IsCancellationRequested) return;
                        if (_logger is not null) LogSweepFailed(_logger, ex);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The PostgreSQL Inertia cache could not remove expired or surplus SSR entries.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);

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
