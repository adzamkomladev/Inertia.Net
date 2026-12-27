using System.Buffers.Binary;
using System.Text;
using Npgsql;

namespace Inertia.Net;

internal sealed partial class PostgresInertiaCacheStore : ICombinedCacheReads
{
    public string StoreName => "postgres";

    // Keep metadata outside the legacy entry prefixes. Old and new clients can use the same schema during rollout.
    private static string Fence(InertiaCacheEntryKind kind) => kind == InertiaCacheEntryKind.Ssr ? "epoch:ssr" : "epoch:prop";

    // The prop fence is a 16-byte random epoch; a single-key removal keeps the epoch and appends a removal count (int8) and the stripes of
    // the latest 64 removals (a byte each, newest first). A fill fenced with an older count is still current unless one of the removals
    // since then was in its own stripe. 1.14.0 compares the whole value, so any removal still fences it.
    private static string Count(string value) =>
        $"(CASE WHEN length({value}) >= 24 THEN ('x' || encode(substring({value} from 17 for 8), 'hex'))::bit(64)::bigint ELSE 0 END)";

    private static string Accepts(string fence, string generation, string stripe) => $"""
        substring({fence} for 16) = substring({generation} for 16) AND ({Count(fence)} = {Count(generation)} OR ({stripe} >= 0
          AND {Count(fence)} > {Count(generation)} AND {Count(fence)} - {Count(generation)} <= length({fence}) - 24
          AND position(set_byte('\x00'::bytea, 0, {stripe}) in substring({fence} from 25 for ({Count(fence)} - {Count(generation)})::int)) = 0))
        """;

    // The part of a prop fence a fill needs: the epoch and its removal count, not the removal log.
    private static string Generation(byte[] fence) => Convert.ToHexString(fence.AsSpan(0, Math.Min(fence.Length, 24)));

    private string? _epochSql, _observeSql, _acquireSql, _completeSql, _releaseSql, _publishSql, _publishLeaseSql, _publishManySql,
        _removePropSql, _removeTaggedSsrFenceSql, _advanceSql;

    private string EpochSql => _epochSql ??= $"""
        INSERT INTO {_table} AS old (key, value, expires_at, tags) VALUES ($1, $2, 'infinity', ARRAY[]::text[])
        ON CONFLICT (key) DO UPDATE SET value = old.value RETURNING value
        """;

    private string AdvanceSql => _advanceSql ??= $"""
        INSERT INTO {_table} AS old (key, value, expires_at, tags) VALUES ($1, $2, 'infinity', ARRAY[]::text[])
        ON CONFLICT (key) DO UPDATE SET value = excluded.value RETURNING value
        """;

    private string ObserveSql => _observeSql ??= $"""
        SELECT fence.value, encode(sha256(entry.value), 'hex'), substring(entry.value for 18) FROM (SELECT 1) AS one
        LEFT JOIN {_table} AS fence ON fence.key = $2
        LEFT JOIN {_table} AS entry ON entry.key = $1 AND entry.expires_at > now()
        """;

    // A removal of one prop logs its stripe in the fence instead of deleting it (see Accepts).
    private string RemovePropSql => _removePropSql ??= $"""
        UPDATE {_table} SET value = substring(value for 16) || int8send({Count("value")} + 1) || set_byte('\x00'::bytea, 0, $2)
          || substring(value from 25 for 63)
        WHERE key = $1
        """;

    // An application tag resets the SSR fence only when an SSR entry carries it.
    private string RemoveTaggedSsrFenceSql => _removeTaggedSsrFenceSql ??=
        $"DELETE FROM {_table} WHERE key = 'epoch:ssr' AND EXISTS (SELECT 1 FROM {_table} WHERE tags @> ARRAY[$1] AND starts_with(key, 'inertia:ssr:'))";

    public ValueTask<string> GenerationAsync(string group, bool advance, CancellationToken cancellationToken) =>
        EpochAsync("output:" + group, advance, cancellationToken);

    public async ValueTask<string?[]?> GenerationsAsync(string[] tags, CancellationToken token)
    {
        await EnsureTableAsync(token);
        await using var command = _source.CreateCommand(_getMany);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = Array.ConvertAll(tags, static t => "output:" + t) });
        await using var reader = await command.ExecuteReaderAsync(token);
        var result = new string?[tags.Length];
        while (await reader.ReadAsync(token))
            result[reader.GetInt32(0) - 1] = Convert.ToHexString(reader.GetFieldValue<byte[]>(1));
        return result;
    }

    private string? _renderSql;

    public async ValueTask<(ReadOnlyMemory<byte>? Entry, InertiaCacheObservation? Observation)> ReadRenderAsync(
        InertiaCacheKey key, bool refresh, CancellationToken token)
    {
        await EnsureTableAsync(token);
        await using var command = _source.CreateCommand(_renderSql ??= $"""
            SELECT fence.value, entry.value, CASE WHEN $2 THEN encode(sha256(entry.value), 'hex') END
            FROM (SELECT 1) AS one
            LEFT JOIN {_table} AS fence ON fence.key = 'epoch:ssr'
            LEFT JOIN {_table} AS entry ON entry.key = $1 AND entry.expires_at > now()
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = refresh });
        await using var reader = await command.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);
        var bytes = reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1);
        if (bytes is not null) _metrics?.Transfer(key.Kind, "postgres", bytes.Length, bytes.Length);
        var observation = reader.IsDBNull(0) || (bytes is not null && !refresh) ? null
            : new InertiaCacheObservation(key, Convert.ToHexString(reader.GetFieldValue<byte[]>(0)),
                bytes is null ? null : reader.GetString(2), InertiaCacheObservation.Deadline(bytes));
        return (bytes is null ? (ReadOnlyMemory<byte>?)null : bytes, observation);
    }

    private async ValueTask<string> EpochAsync(string name, bool advance, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        // Avoid taking a write lock on a shared epoch for every output lookup and fill.
        if (!advance)
        {
            await using var read = _source.CreateCommand(_get);
            read.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
            if (await read.ExecuteScalarAsync(cancellationToken) is byte[] existing) return Convert.ToHexString(existing);
        }
        await using var command = _source.CreateCommand(advance ? AdvanceSql : EpochSql);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Guid.NewGuid().ToByteArray() });
        var epoch = await command.ExecuteScalarAsync(cancellationToken) as byte[];
        return epoch is null ? throw new InvalidOperationException("The cache generation was cleared during observation.") : Convert.ToHexString(epoch);
    }

    public async ValueTask<InertiaCacheObservation> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        // The fence and the entry in one statement; a missing fence is created, then both are read again.
        for (var attempt = 0; ; attempt++)
        {
            await using var command = _source.CreateCommand(ObserveSql);
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Fence(key.Kind) });
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                if (!reader.IsDBNull(0))
                {
                    var fence = reader.GetFieldValue<byte[]>(0);
                    var epoch = key.Kind == InertiaCacheEntryKind.Prop ? Generation(fence) : Convert.ToHexString(fence);
                    return reader.IsDBNull(1) ? new(key, epoch, null, 0)
                        : new(key, epoch, reader.GetString(1), InertiaCacheObservation.Deadline(reader.GetFieldValue<byte[]>(2)));
                }
            }

            if (attempt > 0) throw new InvalidOperationException("The cache generation was cleared during observation.");
            await EpochAsync(Fence(key.Kind), false, cancellationToken);
        }
    }

    public async ValueTask<InertiaCacheLease?> TryAcquireAsync(string target, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        var epoch = await EpochAsync("epoch:ssr", false, cancellationToken);
        var token = Guid.NewGuid().ToString("N");
        await using var command = _source.CreateCommand(_acquireSql ??= $"""
            WITH claim AS (
              INSERT INTO {_table} AS old (key, value, expires_at, tags)
              SELECT $1, $2, clock_timestamp() + $3 * interval '1 millisecond', ARRAY[]::text[]
              FROM {_table} WHERE key = 'epoch:ssr' AND value = $4 FOR SHARE
              ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at
              WHERE old.expires_at <= clock_timestamp() OR substring(old.value for 32) <> substring(excluded.value for 32)
              RETURNING key)
            SELECT substring(entry.value for 18), substring(last.value from 17 for 8) FROM claim
            LEFT JOIN {_table} AS last ON last.key = $5 AND last.expires_at > now() AND substring(last.value for 16) = $4
            LEFT JOIN {_table} AS entry ON entry.key = convert_from(substring(last.value from 57), 'UTF8') AND entry.expires_at > now()
                AND sha256(entry.value) = substring(last.value from 25 for 32)
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "owner:" + target });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.ASCII.GetBytes(epoch + token) });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = (long)Math.Ceiling(lifetime.TotalMilliseconds) });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Convert.FromHexString(epoch) });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "last:" + target });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        if (reader.IsDBNull(0)) return new(target, token, epoch, 0);
        var deadline = InertiaCacheObservation.Deadline(reader.GetFieldValue<byte[]>(0));
        var next = Math.Min(deadline, BinaryPrimitives.ReadInt64BigEndian(reader.GetFieldValue<byte[]>(1)));
        return new(target, token, epoch, deadline, next > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(next) : null);
    }

    // Pointer layout: epoch (16), next Unix ms (8), digest (32), UTF-8 entry name. Never trust a pointer after eviction or replacement.
    public async ValueTask<bool> CompleteAsync(InertiaCacheLease lease, InertiaCacheKey key, DateTimeOffset nextAttempt, CancellationToken cancellationToken)
    {
        if (key.Kind != InertiaCacheEntryKind.Ssr) return false;
        await EnsureTableAsync(cancellationToken);
        await using var command = _source.CreateCommand(_completeSql ??= $"""
            INSERT INTO {_table} (key, value, expires_at, tags)
            SELECT $1, $2 || int8send($3) || sha256(entry.value) || convert_to(entry.key, 'UTF8'), entry.expires_at, ARRAY[]::text[]
            FROM {_table} AS epoch, {_table} AS owner, {_table} AS entry
            WHERE epoch.key = 'epoch:ssr' AND epoch.value = $2 AND owner.key = $4 AND owner.value = $5
              AND entry.key = $6 AND entry.expires_at > clock_timestamp() AND owner.expires_at > clock_timestamp()
            FOR SHARE
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "last:" + lease.Target });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Convert.FromHexString(lease.Generation) });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = nextAttempt.ToUnixTimeMilliseconds() });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "owner:" + lease.Target });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.ASCII.GetBytes(lease.Generation + lease.Token) });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async ValueTask ReleaseAsync(InertiaCacheLease lease, CancellationToken cancellationToken)
    {
        await EnsureTableAsync(cancellationToken);
        await using var command = _source.CreateCommand(_releaseSql ??= $"DELETE FROM {_table} WHERE key = $1 AND value = $2");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "owner:" + lease.Target });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.ASCII.GetBytes(lease.Generation + lease.Token) });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<bool> TryPublishAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options,
        InertiaCacheObservation? observed, InertiaCacheLease? lease, CancellationToken cancellationToken)
    {
        if (!InertiaCacheObservation.CanPublish(key, options, observed, lease)) return false;
        var ttl = (long)Math.Ceiling(options.Expiration.TotalMilliseconds);
        var tags = OwnTags(key, options.Tags);
        if (lease is null && observed is { Version: null } && key.Kind == InertiaCacheEntryKind.Prop)
        {
            // A fill observed as a miss joins the group-committed writes.
            return await EnqueueAsync(key, value, ttl, tags, ifAbsent: false, Convert.FromHexString(observed.Generation), CacheFence.Stripe(key), cancellationToken);
        }

        await EnsureTableAsync(cancellationToken);
        await using var write = _source.CreateCommand(lease is null ? PublishSql : PublishLeaseSql);
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        write.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = value });
        write.Parameters.Add(new NpgsqlParameter<long> { TypedValue = ttl });
        write.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = tags });
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Fence(key.Kind) });
        write.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Convert.FromHexString(observed?.Generation ?? lease!.Generation) });
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = observed is null ? "*" : observed.Version ?? "" });
        write.Parameters.Add(new NpgsqlParameter<int> { TypedValue = observed is not null && key.Kind == InertiaCacheEntryKind.Prop ? CacheFence.Stripe(key) : -1 });
        if (lease is not null)
        {
            write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "owner:" + lease.Target });
            write.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.ASCII.GetBytes(lease.Generation + lease.Token) });
            write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "last:" + lease.Target });
        }
        if (await write.ExecuteScalarAsync(cancellationToken) is not true) return false;
        if (_sweepRequests is not null && (uint)Interlocked.Increment(ref _writes) % SweepEvery == 1) _sweepRequests.Writer.TryWrite(0);
        return true;
    }

    private string PublishSql => _publishSql ??= BuildPublish(lease: false);

    private string PublishLeaseSql => _publishLeaseSql ??= BuildPublish(lease: true);

    // Never hold a lock across a client round trip: an owner can disappear at any point. Clear takes the
    // epoch lock first, then a new READ COMMITTED snapshot for its deletes so it sees any writer it waited for.
    private string BuildPublish(bool lease)
    {
        var claim = !lease ? "SELECT 1 FROM fence" : $"""
            SELECT owner.key FROM {_table} AS owner, fence
            WHERE owner.key = $9 AND owner.value = $10 AND owner.expires_at > clock_timestamp() FOR UPDATE OF owner
            """;
        var remember = !lease ? "" : $"""
            , pointer AS (
              INSERT INTO {_table} (key, value, expires_at, tags)
              SELECT $11, $6 || int8send(0::bigint) || sha256($2) || convert_to($1, 'UTF8'), expires_at, ARRAY[]::text[] FROM written
              ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at
            )
            """;
        // An observed hit can be updated but not recreated; an observed miss can displace only an expired row.
        return $"""
            WITH fence AS (SELECT key FROM {_table} AS current WHERE key = $5 AND {Accepts("current.value", "$6", "$8")} FOR SHARE),
            claim AS ({claim}),
            written AS (
              INSERT INTO {_table} AS old (key, value, expires_at, tags)
              SELECT $1, $2, clock_timestamp() + $3 * interval '1 millisecond', $4 FROM claim
              WHERE $7 IN ('', '*') OR EXISTS (SELECT 1 FROM {_table} WHERE key = $1 AND expires_at > clock_timestamp() FOR UPDATE)
              ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
              WHERE $7 = '*' OR ($7 = '' AND old.expires_at <= clock_timestamp())
                OR (old.expires_at > clock_timestamp() AND encode(sha256(old.value), 'hex') = $7)
              RETURNING expires_at
            ) {remember}
            SELECT EXISTS (SELECT 1 FROM written)
            """;
    }

    // Fills observed as misses, several in one statement: each row is checked against the fence it observed, and displaces only an
    // expired row. Returns the keys written.
    private string PublishManySql => _publishManySql ??= $"""
        WITH fence AS (SELECT value FROM {_table} WHERE key = 'epoch:prop' FOR SHARE),
        rows AS (
          SELECT r.k, r.v, r.t, r.i FROM fence, unnest($1::text[], $2::bytea[], $3::bigint[], $6::bytea[], $7::int[]) WITH ORDINALITY AS r(k, v, t, g, s, i)
          WHERE {Accepts("fence.value", "r.g", "r.s")})
        INSERT INTO {_table} AS old (key, value, expires_at, tags)
        SELECT rows.k, rows.v, clock_timestamp() + rows.t * interval '1 millisecond', ARRAY(SELECT g.tag FROM unnest($4::int[], $5::text[]) AS g(i, tag) WHERE g.i = rows.i)
        FROM rows
        ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at, tags = excluded.tags
        WHERE old.expires_at <= clock_timestamp()
        RETURNING key
        """;
}
