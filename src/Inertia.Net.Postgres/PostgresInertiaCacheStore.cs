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
    /// Apply prop recipe byte limits in PostgreSQL before transferring the value. Useful when readers
    /// share keys with different limits. Bounded lookups bypass shared in-flight reads. Default false.
    /// </summary>
    public bool LimitPropReads { get; set; }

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
            sp.GetService<ILogger<PostgresInertiaCacheStore>>(), sp.GetService<InertiaMetrics>())));
        return services;
    }
}

/// <summary>
/// Cached props and SSR renders in one <c>UNLOGGED</c> table: a row per entry with its expiry and tags (a <c>text[]</c> with a GIN index).
/// Expired rows are never read. A coalesced background sweep deletes up to 4,096 of them. The kind tags
/// (<see cref="InertiaCacheTags.Props"/>, <see cref="InertiaCacheTags.Ssr"/>) are implied by the key, so clearing a kind matches the key prefix.
/// Large values are compressed by PostgreSQL itself (TOAST).
/// </summary>
internal sealed partial class PostgresInertiaCacheStore : IInertiaCoordinatedCacheStore, IInertiaBulkPropStore, ILimitedPropReads, IInertiaFencedPropStore, IInertiaAddStore, IDisposable, IAsyncDisposable
{
    private const int SweepEvery = 1024;
    private const int SweepBatch = 4 * SweepEvery; // more than one cadence of writes, so a backlog of expired rows shrinks
    private readonly NpgsqlDataSource _source;
    private readonly bool _ownsSource;
    private readonly InertiaPostgresCacheOptions _options;
    private readonly string _get, _getMany, _getLimited, _set, _add, _setMany, _addMany, _remove, _removeTag, _clearKind;
    private readonly Lock _queueLock = new();
    private bool _writing; // a write statement is in flight; writes that arrive meanwhile queue for the next one
    private List<Write>? _queued;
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

    private readonly InertiaMetrics? _metrics;

    public PostgresInertiaCacheStore(InertiaPostgresCacheOptions options, NpgsqlDataSource? registered, ILogger<PostgresInertiaCacheStore>? logger, InertiaMetrics? metrics = null)
    {
        _metrics = metrics;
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
        // Rows come back by their key's position in the array: no key strings to read back and look up.
        _getMany = $"SELECT array_position($1, key), value FROM {table} WHERE key = ANY($1) AND expires_at > now()";
        // Preserve the slot of a rejected value so it can be counted separately from a missing key.
        _getLimited = $"""
            SELECT array_position($1, key),
                   CASE WHEN octet_length(value) <= ($2::integer[])[array_position($1, key)] THEN value END
            FROM {table} WHERE key = ANY($1) AND expires_at > now()
            """;
        _set = $"""
            INSERT INTO {table} (key, value, expires_at, tags) VALUES ($1, $2, now() + $3 * interval '1 millisecond', $4)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
            """;
        // A fill's store: only over an expired row, or one in another format (its first byte, the kind, differs) that reads as a miss.
        _add = _set + $" WHERE {table}.expires_at <= now() OR substring({table}.value for 1) <> substring(excluded.value for 1)";
        // Writes that arrive while one is in flight go together in one statement: a page's fills, and concurrent pages.
        var many = $"""
            INSERT INTO {table} (key, value, expires_at, tags)
            SELECT r.k, r.v, now() + r.t * interval '1 millisecond', ARRAY(SELECT g.tag FROM unnest($4::int[], $5::text[]) AS g(i, tag) WHERE g.i = r.i)
            FROM unnest($1::text[], $2::bytea[], $3::bigint[]) WITH ORDINALITY AS r(k, v, t, i)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
            """;
        _setMany = many + " RETURNING key";
        _addMany = many + $" WHERE {table}.expires_at <= now() OR substring({table}.value for 1) <> substring(excluded.value for 1) RETURNING key";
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
        var bytes = await command.ExecuteScalarAsync(cancellationToken) as byte[];
        if (bytes is not null) _metrics?.Transfer(key.Kind, "postgres", bytes.Length, bytes.Length);
        return bytes;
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

    public async ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken) =>
        (await ReadManyAsync(keys, fenced: false, cancellationToken)).Values;

    // The same statement with the prop fence's row: a key read as missing needs no observation of its own before its fill.
    public ValueTask<FencedPropRead> GetFencedAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken) =>
        ReadManyAsync(keys, fenced: true, cancellationToken);

    bool ILimitedPropReads.Enabled => _options.LimitPropReads;

    // A narrower reader's miss is not an authoritative absence. The core never records a fence for it.
    public ValueTask<FencedPropRead> ReadLimitedAsync(InertiaCacheKey[] keys, int[] limits, CancellationToken token) =>
        ReadManyAsync(keys, false, token, limits);

    private async ValueTask<FencedPropRead> ReadManyAsync(InertiaCacheKey[] keys, bool fenced, CancellationToken cancellationToken, int[]? limits = null)
    {
        await EnsureTableAsync(cancellationToken);
        var offset = fenced ? 1 : 0;
        var names = new string[keys.Length + offset];
        if (fenced) names[0] = "epoch:prop";
        for (var i = 0; i < keys.Length; i++) names[i + offset] = keys[i].ToString();
        await using var command = _source.CreateCommand(limits is null ? _getMany : _getLimited);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = names });
        if (limits is not null) command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = limits });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var values = new ReadOnlyMemory<byte>?[keys.Length];
        byte[]? fence = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            var slot = reader.GetInt32(0) - 1 - offset;
            if (limits is not null && reader.IsDBNull(1))
            {
                _metrics?.OverBudget(keys[slot].Kind, "postgres", 0);
                continue;
            }
            var bytes = reader.GetFieldValue<byte[]>(1);
            if (slot < 0)
            {
                fence = bytes;
                continue;
            }
            _metrics?.Transfer(keys[slot].Kind, "postgres", bytes.Length, bytes.Length);
            values[slot] = bytes;
        }
        // Only a miss needs the fence.
        return new(values, fence is not null && Array.IndexOf(values, null) >= 0 ? Generation(fence) : null);
    }

    public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
        await StoreAsync(key, value, options, ifAbsent: false, cancellationToken);

    public ValueTask<bool> AddAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
        StoreAsync(key, value, options, ifAbsent: true, cancellationToken);

    private async ValueTask<bool> StoreAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, bool ifAbsent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        var ttl = (long)Math.Ceiling(options.Expiration.TotalMilliseconds);
        if (ttl <= 0)
        {
            if (ifAbsent) return false;
            await RemoveAsync(key, cancellationToken);
            return true;
        }

        return await EnqueueAsync(key, value, ttl, OwnTags(key, options.Tags), ifAbsent, null, 0, cancellationToken);
    }

    // The entry's own tags: the tag its kind implies is left out.
    private static string[] OwnTags(InertiaCacheKey key, IReadOnlyList<string> tags)
    {
        if (tags.Count == 0) return [];
        var implied = key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        if (tags is [var only] && only == implied) return [];
        var own = new List<string>(tags.Count);
        foreach (var tag in tags)
        {
            if (tag != implied && !own.Contains(tag)) own.Add(tag);
        }

        return [.. own];
    }

    private async ValueTask<bool> EnqueueAsync(InertiaCacheKey key, byte[] value, long ttl, string[] tags, bool ifAbsent, byte[]? generation, int stripe,
        CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        var name = key.ToString();

        // On each instance's first write as well, so replicas that restart before 1,024 writes still prune a shared table.
        if (_sweepRequests is not null && (uint)Interlocked.Increment(ref _writes) % SweepEvery == 1)
            _sweepRequests.Writer.TryWrite(0);

        var write = new Write(name, value, ttl, tags, ifAbsent, cancellationToken, generation, stripe);
        bool queued;
        lock (_queueLock)
        {
            queued = _writing;
            if (queued) (_queued ??= []).Add(write);
            else _writing = true;
        }

        if (queued) return await write.Task;
        try
        {
            return await WriteOneAsync(write);
        }
        finally
        {
            NextBatch();
        }
    }

    private async ValueTask<bool> WriteOneAsync(Write write)
    {
        if (write.Generation is not null) return await PublishOneAsync(write);
        await using var command = _source.CreateCommand(write.IfAbsent ? _add : _set);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = write.Key });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = write.Value });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = write.Ttl });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = write.Tags });
        return await command.ExecuteNonQueryAsync(write.CancellationToken) == 1;
    }

    // A fill observed as a miss, alone: the fenced statement of one.
    private async ValueTask<bool> PublishOneAsync(Write write)
    {
        await using var command = _source.CreateCommand(PublishSql);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = write.Key });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = write.Value });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = write.Ttl });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = write.Tags });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "epoch:prop" });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = write.Generation! });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "" });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = write.Stripe });
        return await command.ExecuteScalarAsync(write.CancellationToken) is true;
    }

    // Hands the writes queued meanwhile to one statement in the background; the store stays busy until the queue is empty.
    private void NextBatch()
    {
        List<Write>? batch;
        lock (_queueLock)
        {
            batch = _queued;
            _queued = null;
            if (batch is null) _writing = false;
        }

        if (batch is not null) _ = WriteBatchAsync(batch);
    }

    private async Task WriteBatchAsync(List<Write> batch)
    {
        try
        {
            batch.RemoveAll(static write => write.CancellationToken.IsCancellationRequested && write.TrySetCanceled(write.CancellationToken));
            if (batch is [var one]) one.TrySetResult(await WriteOneAsync(one));
            else if (batch.Count > 1) await WriteManyAsync(batch);
        }
        catch (PostgresException) when (batch.Count > 1)
        {
            // The server refused the statement (one row over the index size limit, a deadlock): retry each write alone, so only its own fails.
            foreach (var write in batch)
            {
                if (write.Task.IsCompleted) continue;
                try { write.TrySetResult(await WriteOneAsync(write)); }
                catch (Exception one) { write.TrySetException(one); }
            }
        }
        catch (Exception ex)
        {
            foreach (var write in batch) write.TrySetException(ex);
        }
        finally
        {
            NextBatch();
        }
    }

    // Replacements first (the last of a key wins), then fills (the first of a key; one replaced in this batch keeps its value), then fills
    // observed as misses (the first of a key, each against its own fence observation), in one round trip.
    private async Task WriteManyAsync(List<Write> batch)
    {
        // Sorted: two instances' batches over the same keys then take the row locks in the same order and cannot deadlock.
        SortedDictionary<string, Write> sets = new(StringComparer.Ordinal), adds = new(StringComparer.Ordinal), fenced = new(StringComparer.Ordinal);
        foreach (var write in batch)
        {
            if (write.Generation is not null)
            {
                if (!fenced.TryAdd(write.Key, write)) write.TrySetResult(false);
            }
            else if (!write.IfAbsent) sets[write.Key] = write;
            else if (!adds.TryAdd(write.Key, write)) write.TrySetResult(false);
        }

        await using var connection = await _source.OpenConnectionAsync().ConfigureAwait(false);
        // A Sync after each statement: replacements and fills commit apart, so locks of one are not held while the other waits.
        await using var command = new NpgsqlBatch(connection) { EnableErrorBarriers = true };
        if (sets.Count > 0) command.BatchCommands.Add(Rows(_setMany, sets.Values));
        if (adds.Count > 0) command.BatchCommands.Add(Rows(_addMany, adds.Values));
        if (fenced.Count > 0) command.BatchCommands.Add(FencedRows(fenced.Values));
        HashSet<string> added = new(StringComparer.Ordinal), published = new(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync().ConfigureAwait(false))
        {
            var statement = sets.Count > 0 ? 0 : adds.Count > 0 ? 1 : 2;
            do
            {
                var stored = statement == 1 ? added : statement == 2 ? published : null;
                while (await reader.ReadAsync().ConfigureAwait(false)) stored?.Add(reader.GetString(0));
                statement = statement == 0 && adds.Count == 0 ? 2 : statement + 1;
            }
            while (await reader.NextResultAsync().ConfigureAwait(false));
        }

        foreach (var write in batch)
        {
            write.TrySetResult(write.Generation is not null
                ? ReferenceEquals(fenced.GetValueOrDefault(write.Key), write) && published.Contains(write.Key)
                : !write.IfAbsent || (ReferenceEquals(adds.GetValueOrDefault(write.Key), write) && !sets.ContainsKey(write.Key) && added.Contains(write.Key)));
        }
    }

    private NpgsqlBatchCommand FencedRows(ICollection<Write> writes)
    {
        var command = Rows(PublishManySql, writes);
        var generations = new byte[writes.Count][];
        var stripes = new int[writes.Count];
        var i = 0;
        foreach (var write in writes)
        {
            generations[i] = write.Generation!;
            stripes[i++] = write.Stripe;
        }

        command.Parameters.Add(new NpgsqlParameter<byte[][]> { TypedValue = generations });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = stripes });
        return command;
    }

    private static NpgsqlBatchCommand Rows(string sql, ICollection<Write> writes)
    {
        var keys = new string[writes.Count];
        var values = new byte[writes.Count][];
        var ttls = new long[writes.Count];
        List<int> tagRows = [];
        List<string> tags = [];
        var i = 0;
        foreach (var write in writes)
        {
            keys[i] = write.Key;
            values[i] = write.Value;
            ttls[i++] = write.Ttl;
            foreach (var tag in write.Tags)
            {
                tagRows.Add(i); // WITH ORDINALITY counts from 1
                tags.Add(tag);
            }
        }

        var command = new NpgsqlBatchCommand(sql);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = keys });
        command.Parameters.Add(new NpgsqlParameter<byte[][]> { TypedValue = values });
        command.Parameters.Add(new NpgsqlParameter<long[]> { TypedValue = ttls });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = [.. tagRows] });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. tags] });
        return command;
    }

    private sealed class Write(string key, byte[] value, long ttl, string[] tags, bool ifAbsent, CancellationToken cancellationToken,
        byte[]? generation = null, int stripe = 0)
        : TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        // The fence observation of a fill observed as a miss, or null for a plain write.
        public byte[]? Generation { get; } = generation;
        public int Stripe { get; } = stripe;
        public string Key { get; } = key;
        public byte[] Value { get; } = value;
        public long Ttl { get; } = ttl;
        public string[] Tags { get; } = tags;
        public bool IfAbsent { get; } = ifAbsent;
        public CancellationToken CancellationToken { get; } = cancellationToken;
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
        await using var batch = _source.CreateBatch();
        NpgsqlBatchCommand fence;
        if (key.Kind == InertiaCacheEntryKind.Prop)
        {
            fence = new NpgsqlBatchCommand(RemovePropSql);
            fence.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "epoch:prop" });
            fence.Parameters.Add(new NpgsqlParameter<int> { TypedValue = CacheFence.Stripe(key) });
        }
        else
        {
            fence = new NpgsqlBatchCommand(_remove);
            fence.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Fence(key.Kind) });
        }
        var remove = new NpgsqlBatchCommand(_remove);
        remove.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        batch.BatchCommands.Add(fence);
        batch.BatchCommands.Add(remove);
        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tag);
        await EnsureTableAsync(cancellationToken);
        var kind = tag switch { InertiaCacheTags.Props => "inertia:prop:", InertiaCacheTags.Ssr => "inertia:ssr:", _ => null };
        await using var batch = _source.CreateBatch();
        // The fences first: a writer that holds one is waited for, and the deletes that follow see what it wrote.
        var fence = new NpgsqlBatchCommand(_remove);
        fence.Parameters.Add(new NpgsqlParameter<string> { TypedValue = tag == InertiaCacheTags.Ssr ? "epoch:ssr" : "epoch:prop" });
        batch.BatchCommands.Add(fence);
        if (kind is null)
        {
            var ssr = new NpgsqlBatchCommand(RemoveTaggedSsrFenceSql);
            ssr.Parameters.Add(new NpgsqlParameter<string> { TypedValue = tag });
            batch.BatchCommands.Add(ssr);
        }
        var command = new NpgsqlBatchCommand(kind is null ? _removeTag : _clearKind);
        if (kind is not null) command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = kind });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = tag });
        batch.BatchCommands.Add(command);
        await batch.ExecuteNonQueryAsync(cancellationToken);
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
