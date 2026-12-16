using StackExchange.Redis;

namespace Inertia.Net;

internal sealed partial class RedisInertiaCacheStore : ICacheCoordinationValidator
{
    // Random epochs, not counters: eviction, flush and restore of an empty database cannot recreate an owner's fence.
    private RedisKey Fence(InertiaCacheEntryKind kind) => Prefix + (kind == InertiaCacheEntryKind.Ssr ? "epoch:ssr" : "epoch:prop");

    private const string Epoch = """
        local epoch = redis.call('GET', KEYS[1])
        if not epoch then
          epoch = ARGV[1]
          redis.call('SET', KEYS[1], epoch)
        end

        """;

    public async ValueTask<string> GenerationAsync(string group, bool advance, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return (string)(await Database.ScriptEvaluateAsync(advance ? "redis.call('SET', KEYS[1], ARGV[1]); return ARGV[1]" : Epoch + "return epoch",
            [Prefix + "output:" + group], [Guid.NewGuid().ToString("N")]))!;
    }

    public async ValueTask<InertiaCacheObservation> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCoordination();
        var result = (RedisResult[])(await Database.ScriptEvaluateAsync(Epoch + """
            local value = redis.call('GET', KEYS[2])
            return {epoch, value and redis.sha1hex(value), value}
            """, [Fence(key.Kind), Name(key)], [Guid.NewGuid().ToString("N")]))!;
        return new(key, (string)result[0]!, (string?)result[1], InertiaCacheObservation.Deadline(Decode((byte[]?)result[2])));
    }

    public async ValueTask<InertiaCacheLease?> TryAcquireAsync(string target, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        ValidateCoordination();
        var token = Guid.NewGuid().ToString("N");
        var result = (RedisResult[]?)await Database.ScriptEvaluateAsync(Epoch + """
            local owner = epoch .. ARGV[2]
            local current = redis.call('GET', KEYS[2])
            if current and string.sub(current, 1, #epoch) == epoch then return {} end
            redis.call('SET', KEYS[2], owner, 'PX', ARGV[3])
            local last = redis.call('HMGET', KEYS[3], 'epoch', 'key', 'version', 'until', 'next')
            if last[1] == epoch then
              local value = redis.call('GET', last[2])
              if value and redis.sha1hex(value) == last[3] then return {epoch, last[4], last[5] or 0} end
            end
            return {epoch, 0}
            """, [Fence(InertiaCacheEntryKind.Ssr), Prefix + "owner:" + target, Prefix + "last:" + target],
            [Guid.NewGuid().ToString("N"), token, (long)Math.Ceiling(lifetime.TotalMilliseconds)]);
        return result is not { Length: > 0 } ? null : new(target, token, (string)result[0]!, (long)result[1],
            result.Length == 3 && (long)result[2] != 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)result[2]) : null);
    }

    public async ValueTask<bool> CompleteAsync(InertiaCacheLease lease, InertiaCacheKey key, DateTimeOffset nextAttempt, CancellationToken cancellationToken)
    {
        if (key.Kind != InertiaCacheEntryKind.Ssr) return false;
        var observed = await ObserveAsync(key, cancellationToken);
        if (observed.Generation != lease.Generation || observed.Version is null) return false;
        return (int)await Database.ScriptEvaluateAsync("""
            if redis.call('GET', KEYS[1]) ~= ARGV[1] or redis.call('GET', KEYS[2]) ~= ARGV[2] then return 0 end
            local value = redis.call('GET', KEYS[4])
            if not value or redis.sha1hex(value) ~= ARGV[3] then return 0 end
            redis.call('HSET', KEYS[3], 'epoch', ARGV[1], 'key', KEYS[4], 'version', ARGV[3], 'until', ARGV[4], 'next', ARGV[5])
            redis.call('PEXPIRE', KEYS[3], redis.call('PTTL', KEYS[4]))
            return 1
            """, [Fence(key.Kind), Prefix + "owner:" + lease.Target, Prefix + "last:" + lease.Target, Name(key)],
            [lease.Generation, lease.Generation + lease.Token, observed.Version, observed.FreshUntil, Math.Min(nextAttempt.ToUnixTimeMilliseconds(), observed.FreshUntil)]) == 1;
    }

    public async ValueTask ReleaseAsync(InertiaCacheLease lease, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Database.ScriptEvaluateAsync("if redis.call('GET', KEYS[1]) == ARGV[1] then return redis.call('DEL', KEYS[1]) end",
            [Prefix + "owner:" + lease.Target], [lease.Generation + lease.Token]);
    }

    public ValueTask<bool> TryPublishAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options,
        InertiaCacheObservation? observed, InertiaCacheLease? lease, CancellationToken cancellationToken)
    {
        if (!InertiaCacheObservation.CanPublish(key, options, observed, lease)) return new(false);
        return StoreAsync(key, value, options, false, cancellationToken, observed, lease);
    }

    // Untagged cluster keys still support single-key reads and SET NX. Do not downgrade
    // a connection failure to an unfenced write while topology is unknown.
    bool ICacheCoordinationValidator.SupportsCoordination => SharesSlots || _sharesSlots is null;

    public void ValidateCoordination()
    {
        if (!SharesSlots) throw new InvalidOperationException("Redis Cluster cache coordination requires a shared hash tag in InertiaRedisCacheOptions.KeyPrefix.");
    }

    // Strip the coordination arguments, then reuse the normal tag and capacity script verbatim.
    private const string Publish = CapFunction + """
        local fence, owner, last = KEYS[1], KEYS[2], KEYS[3]
        local epoch, version, token, deadline = ARGV[1], ARGV[2], ARGV[3], ARGV[4]
        if redis.call('GET', fence) ~= epoch then return 0 end
        if token ~= '' and redis.call('GET', owner) ~= epoch .. token then return 0 end
        local function store(KEYS, ARGV)
          if version ~= '*' then
            local value = redis.call('GET', KEYS[1])
            if (value and redis.sha1hex(value) or '') ~= version then return 0 end
          end

        """ + SetBody + """

        end
        local keys, args = {}, {}
        for i = 4, #KEYS do keys[i-3] = KEYS[i] end
        for i = 5, #ARGV do args[i-4] = ARGV[i] end
        local admitted = store(keys, args)
        if admitted == 1 and token ~= '' then
          redis.call('HSET', last, 'epoch', epoch, 'key', keys[1], 'version', redis.sha1hex(args[1]), 'until', deadline, 'next', '0')
          redis.call('PEXPIRE', last, args[2])
        end
        return admitted
        """;
}
