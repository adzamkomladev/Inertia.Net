using System.Buffers.Binary;
using System.Text;
using Npgsql;

namespace Inertia.Net;

internal sealed partial class PostgresInertiaCacheStore
{
    // Keep metadata outside the legacy entry prefixes. Old and new clients can use the same schema during rollout.
    private static string Fence(InertiaCacheEntryKind kind) => kind == InertiaCacheEntryKind.Ssr ? "epoch:ssr" : "epoch:prop";

    public ValueTask<string> GenerationAsync(string group, bool advance, CancellationToken cancellationToken) =>
        EpochAsync("output:" + group, advance, cancellationToken);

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
        var update = advance ? "excluded.value" : "old.value";
        await using var command = _source.CreateCommand($"""
            INSERT INTO {_table} AS old (key, value, expires_at, tags) VALUES ($1, $2, 'infinity', ARRAY[]::text[])
            ON CONFLICT (key) DO UPDATE SET value = {update} RETURNING value
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Guid.NewGuid().ToByteArray() });
        var epoch = await command.ExecuteScalarAsync(cancellationToken) as byte[];
        return epoch is null ? throw new InvalidOperationException("The cache generation was cleared during observation.") : Convert.ToHexString(epoch);
    }

    public async ValueTask<InertiaCacheObservation> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        var epoch = await EpochAsync(Fence(key.Kind), false, cancellationToken);
        await using var command = _source.CreateCommand($"SELECT encode(sha256(value), 'hex'), substring(value for 18) FROM {_table} WHERE key = $1 AND expires_at > now()");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(key, epoch, reader.GetString(0), InertiaCacheObservation.Deadline(reader.GetFieldValue<byte[]>(1)))
            : new(key, epoch, null, 0);
    }

    public async ValueTask<InertiaCacheLease?> TryAcquireAsync(string target, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        var epoch = await EpochAsync("epoch:ssr", false, cancellationToken);
        var token = Guid.NewGuid().ToString("N");
        await using var command = _source.CreateCommand($"""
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
        await using var command = _source.CreateCommand($"""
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
        await using var command = _source.CreateCommand($"DELETE FROM {_table} WHERE key = $1 AND value = $2");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "owner:" + lease.Target });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.ASCII.GetBytes(lease.Generation + lease.Token) });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<bool> TryPublishAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options,
        InertiaCacheObservation? observed, InertiaCacheLease? lease, CancellationToken cancellationToken)
    {
        if (!InertiaCacheObservation.CanPublish(key, options, observed, lease)) return false;
        await EnsureTableAsync(cancellationToken);
        // Never hold a lock across a client round trip: an owner can disappear at any point. Clear takes the
        // epoch lock first, then a new READ COMMITTED snapshot for its deletes so it sees any writer it waited for.
        var claim = lease is null ? "SELECT 1 FROM fence" : $"""
            SELECT owner.key FROM {_table} AS owner, fence
            WHERE owner.key = $8 AND owner.value = $9 AND owner.expires_at > clock_timestamp() FOR UPDATE OF owner
            """;
        var remember = lease is null ? "" : $"""
            , pointer AS (
              INSERT INTO {_table} (key, value, expires_at, tags)
              SELECT $10, $6 || int8send(0::bigint) || sha256($2) || convert_to($1, 'UTF8'), expires_at, ARRAY[]::text[] FROM written
              ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at
            )
            """;
        // An observed hit can be updated but not recreated; an observed miss can displace only an expired row.
        var sql = $"""
            WITH fence AS (SELECT key FROM {_table} WHERE key = $5 AND value = $6 FOR SHARE),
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
        var ttl = (long)Math.Ceiling(options.Expiration.TotalMilliseconds);
        var implied = key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        await using var write = _source.CreateCommand(sql);
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = key.ToString() });
        write.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = value });
        write.Parameters.Add(new NpgsqlParameter<long> { TypedValue = ttl });
        write.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. options.Tags.Where(t => t != implied).Distinct(StringComparer.Ordinal)] });
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = Fence(key.Kind) });
        write.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Convert.FromHexString(observed?.Generation ?? lease!.Generation) });
        write.Parameters.Add(new NpgsqlParameter<string> { TypedValue = observed is null ? "*" : observed.Version ?? "" });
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
}
