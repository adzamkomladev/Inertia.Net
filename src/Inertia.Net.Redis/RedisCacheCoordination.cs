using StackExchange.Redis;

namespace Inertia.Net;

internal sealed partial class RedisInertiaCacheStore : ICacheCoordinationValidator, ICombinedCacheReads, ILimitedPropReads
{
    public string StoreName => "redis";

    // Random epochs, not counters: eviction, flush and restore of an empty database cannot recreate an owner's fence.
    private RedisKey Fence(InertiaCacheEntryKind kind) => kind == InertiaCacheEntryKind.Ssr ? _ssrFence : _propFence;

    // A prefix of the value is enough for its header: the observation returns it instead of the whole entry.
    private const int ObservedPrefix = 512;

    private const string Epoch = """
        local epoch = redis.call('GET', KEYS[1])
        if not epoch then
          epoch = ARGV[1]
          redis.call('SET', KEYS[1], epoch)
        end

        """;

    // The prop fence is a 32-character random epoch; a single-key removal keeps the epoch and appends a removal count (16 hex digits)
    // and the stripes of the latest 64 removals (two hex digits each, newest first). A fill fenced with an older count is still current
    // unless one of the removals since then was in its own stripe. 1.14.0 compares the whole value, so any removal still fences it.
    private const string FenceFunction = """
        local function fenced(fence, epoch, stripe)
          local current = redis.call('GET', fence)
          if current == epoch then return true end
          if not current or string.sub(current, 1, 32) ~= string.sub(epoch, 1, 32) then return false end
          local seen = #epoch >= 48 and tonumber(string.sub(epoch, 33, 48), 16) or 0
          local count = #current >= 48 and tonumber(string.sub(current, 33, 48), 16) or 0
          local moves = count - seen
          if moves == 0 then return true end
          if moves < 0 or stripe == '' or moves * 2 > #current - 48 then return false end
          for i = 1, moves do
            if string.sub(current, 47 + 2 * i, 48 + 2 * i) == stripe then return false end
          end
          return true
        end

        """;

    // KEYS: fence, entry. ARGV: epoch, stripe, value, ttl (ms). An untagged fill observed as a miss.
    private const string PublishMiss = FenceFunction + """
        if not fenced(KEYS[1], ARGV[1], ARGV[2]) then return 0 end
        if redis.call('SET', KEYS[2], ARGV[3], 'PX', ARGV[4], 'NX') then return 1 end
        return 0
        """;

    private static readonly string[] StripeNames = [.. Enumerable.Range(0, CacheFence.Stripes).Select(static i => i.ToString("x2", System.Globalization.CultureInfo.InvariantCulture))];

    private static string StripeOf(InertiaCacheKey key) => key.Kind == InertiaCacheEntryKind.Prop ? StripeNames[CacheFence.Stripe(key)] : "";

    // The part of a prop fence a fill needs: the epoch and its removal count, not the removal log.
    private static string? PropGeneration(RedisValue fence)
    {
        if (fence.IsNull) return null;
        var value = (string)fence!;
        return value.Length > 48 ? value[..48] : value;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, RedisKey> _groups = new(StringComparer.Ordinal);

    private RedisKey GroupKey(string group) => _groups.GetOrAdd(group, static (tag, prefix) => Utf8(prefix + "output:" + tag), Prefix);

    public async ValueTask<string?[]?> GenerationsAsync(string[] tags, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_mgetDenied || !SharesSlots) return null;
        var keys = new RedisKey[tags.Length];
        for (var i = 0; i < keys.Length; i++) keys[i] = GroupKey(tags[i]);
        var values = await MultiGetAsync(keys);
        if (values is null) return null;
        return Array.ConvertAll(values, static v => (string?)v);
    }

    private const string RefreshRender = Epoch + """
        local value = redis.call('GET', KEYS[2])
        if not value then return {epoch} end
        return {epoch, redis.sha1hex(value), value}
        """;

    public async ValueTask<(ReadOnlyMemory<byte>? Entry, InertiaCacheObservation? Observation)> ReadRenderAsync(
        InertiaCacheKey key, bool refresh, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var name = Name(key);
        if (refresh)
        {
            var rows = (RedisResult[])(await Database.ScriptEvaluateAsync(RefreshRender, [_ssrFence, name], [Guid.NewGuid().ToString("N")]))!;
            var epoch = (string)rows[0]!;
            if (rows.Length == 1) return (null, new(key, epoch, null, 0));
            var stored = (byte[])rows[2]!;
            var entry = OverBudget(key.Kind, stored) ? null : DecodeMemory(key.Kind, stored);
            return (entry, new(key, epoch, (string)rows[1]!, entry is { } bytes ? InertiaCacheObservation.Deadline(bytes.Span) : 0));
        }
        if (!_mgetDenied && SharesSlots && await MultiGetAsync([_ssrFence, name]) is { } values)
        {
            if (values[1].IsNull)
                return (null, values[0].IsNull ? null : new(key, (string)values[0]!, null, 0));
            if (OverBudget(key.Kind, ((ReadOnlyMemory<byte>)values[1]).Span)) return (null, null);
            var entry = DecodeMemory(key.Kind, values[1]);
            if (entry is null) DropUnreadable(key, (byte[])values[1]!);
            return (entry, null);
        }
        var single = await GetAsync(key, token);
        return (single is null ? (ReadOnlyMemory<byte>?)null : single, null);
    }

    public async ValueTask<string> GenerationAsync(string group, bool advance, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = GroupKey(group);
        if (!advance && await Database.StringGetAsync(name) is { IsNull: false } current) return (string)current!;
        return (string)(await Database.ScriptEvaluateAsync(advance ? AdvanceGeneration : ReadGeneration, [name], [Guid.NewGuid().ToString("N")]))!;
    }

    private const string AdvanceGeneration = "redis.call('SET', KEYS[1], ARGV[1]); return ARGV[1]";
    private const string ReadGeneration = Epoch + "return epoch";

    private const string Observe = Epoch + """
        local value = redis.call('GET', KEYS[2])
        if not value then return {epoch} end
        return {epoch, redis.sha1hex(value), string.sub(value, 1, tonumber(ARGV[2]))}
        """;

    public async ValueTask<InertiaCacheObservation> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCoordination();
        var result = (RedisResult[])(await Database.ScriptEvaluateAsync(Observe, [Fence(key.Kind), Name(key)],
            [Guid.NewGuid().ToString("N"), ObservedPrefix]))!;
        var epoch = (string)result[0]!;
        if (key.Kind == InertiaCacheEntryKind.Prop) epoch = PropGeneration(epoch)!;
        if (result.Length < 3) return new(key, epoch, null, 0);
        var version = (string)result[1]!;
        if (TryReadDeadline((byte[])result[2]!, out var deadline)) return new(key, epoch, version, deadline);
        // The header did not fit in the prefix: read the whole value, but only trust a deadline of the observed version.
        var full = (byte[]?)await Database.ScriptEvaluateAsync(ObservedValue, [Name(key)], [version]);
        return new(key, epoch, version, OverBudget(key.Kind, full) ? 0 : InertiaCacheObservation.Deadline(Decode(full)));
    }

    private const string ObservedValue = """
        local value = redis.call('GET', KEYS[1])
        if value and redis.sha1hex(value) == ARGV[1] then return value end
        return false
        """;

    // The freshness deadline from the first bytes of a stored value, raw or Brotli-compressed.
    internal static bool TryReadDeadline(ReadOnlySpan<byte> prefix, out long deadline)
    {
        deadline = 0;
        Span<byte> header = stackalloc byte[18];
        if (prefix.Length == 0) return false;
        if (prefix[0] == Raw)
        {
            if (prefix.Length < 1 + header.Length)
            {
                // A whole value too short to have a header has no deadline; a longer one was cut short.
                return prefix.Length < ObservedPrefix;
            }
            deadline = InertiaCacheObservation.Deadline(prefix.Slice(1, header.Length));
            return true;
        }

        if (prefix[0] != Brotli || prefix.Length < 5) return prefix.Length < ObservedPrefix;
        using var decoder = new System.IO.Compression.BrotliDecoder();
        decoder.Decompress(prefix[5..], header, out _, out var written);
        if (written < header.Length) return false;
        deadline = InertiaCacheObservation.Deadline(header);
        return true;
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
        cancellationToken.ThrowIfCancellationRequested();
        // The owner's own publication recorded the entry's version and deadline: confirm them in one script.
        var completed = (int)await Database.ScriptEvaluateAsync(CompletePublished,
            [Fence(key.Kind), Prefix + "owner:" + lease.Target, Prefix + "last:" + lease.Target, Name(key)],
            [lease.Generation, lease.Generation + lease.Token, nextAttempt.ToUnixTimeMilliseconds()]);
        if (completed >= 0) return completed == 1;
        var observed = await ObserveAsync(key, cancellationToken);
        if (observed.Generation != lease.Generation || observed.Version is null) return false;
        return (int)await Database.ScriptEvaluateAsync(Complete,
            [Fence(key.Kind), Prefix + "owner:" + lease.Target, Prefix + "last:" + lease.Target, Name(key)],
            [lease.Generation, lease.Generation + lease.Token, observed.Version, observed.FreshUntil, Math.Min(nextAttempt.ToUnixTimeMilliseconds(), observed.FreshUntil)]) == 1;
    }

    // KEYS: fence, owner, last, entry. ARGV: epoch, owner value, next attempt. -1 when the last publication is not this entry's.
    private const string CompletePublished = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] or redis.call('GET', KEYS[2]) ~= ARGV[2] then return 0 end
        local value = redis.call('GET', KEYS[4])
        if not value then return 0 end
        local last = redis.call('HMGET', KEYS[3], 'epoch', 'key', 'version', 'until')
        if last[1] ~= ARGV[1] or last[2] ~= KEYS[4] or not last[4] or last[3] ~= redis.sha1hex(value) then return -1 end
        local due = ARGV[3]
        if tonumber(last[4]) < tonumber(due) then due = last[4] end
        redis.call('HSET', KEYS[3], 'next', due)
        redis.call('PEXPIRE', KEYS[3], redis.call('PTTL', KEYS[4]))
        return 1
        """;

    private const string Complete = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] or redis.call('GET', KEYS[2]) ~= ARGV[2] then return 0 end
        local value = redis.call('GET', KEYS[4])
        if not value or redis.sha1hex(value) ~= ARGV[3] then return 0 end
        redis.call('HSET', KEYS[3], 'epoch', ARGV[1], 'key', KEYS[4], 'version', ARGV[3], 'until', ARGV[4], 'next', ARGV[5])
        redis.call('PEXPIRE', KEYS[3], redis.call('PTTL', KEYS[4]))
        return 1
        """;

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
    private const string Publish = CapFunction + FenceFunction + """
        local fence, owner, last = KEYS[1], KEYS[2], KEYS[3]
        local epoch, version, token, deadline, stripe = ARGV[1], ARGV[2], ARGV[3], ARGV[4], ARGV[5]
        if not fenced(fence, epoch, stripe) then return 0 end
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
        for i = 6, #ARGV do args[i-5] = ARGV[i] end
        local admitted = store(keys, args)
        if admitted == 1 and token ~= '' then
          redis.call('HSET', last, 'epoch', epoch, 'key', keys[1], 'version', redis.sha1hex(args[1]), 'until', deadline, 'next', '0')
          redis.call('PEXPIRE', last, args[2])
        end
        return admitted
        """;
}
