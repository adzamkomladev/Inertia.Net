using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Inertia.Net;

/// <summary>Settings of the Redis <see cref="IInertiaCacheStore"/> (see <see cref="InertiaRedisServiceCollectionExtensions.AddInertiaRedisCache"/>).</summary>
public sealed class InertiaRedisCacheOptions
{
    /// <summary>
    /// The StackExchange.Redis configuration string, e.g. <c>localhost:6379</c>. Leave null to use the <see cref="IConnectionMultiplexer"/>
    /// registered in the services.
    /// </summary>
    public string? Configuration { get; set; }

    /// <summary>
    /// Put before every key, to keep apps (or cache versions) that share a server apart. Default <c>inertia.net:</c>. On Redis Cluster, use a
    /// hash tag such as <c>{myapp}:</c>: an entry, its tag index and its tag sets are changed together in one script, so they must share a slot.
    /// </summary>
    public string KeyPrefix { get; set; } = "inertia.net:";

    /// <summary>
    /// Maintain tag sets for full prop and SSR clears instead of scanning the database. Trades write cost and memory for
    /// faster clears. Uses a separate cache namespace. Enable on all hosts together with a noeviction Redis policy.
    /// </summary>
    public bool IndexKindTags { get; set; }

    /// <summary>The Redis database number; -1 for the connection's default.</summary>
    public int Database { get; set; } = -1;

    /// <summary>
    /// Values of at least this many bytes are stored Brotli-compressed when that makes them smaller: SSR HTML and large props shrink
    /// several times, in Redis memory and on the network. Default 1024; null stores every value as it is.
    /// </summary>
    public int? CompressionThreshold { get; set; } = 1024;

    /// <summary>Maximum decoded bytes per prop read, including the cache envelope. Larger entries are misses.
    /// Null leaves the existing format limit in force. Does not limit writes or network traffic.</summary>
    public int? MaxPropReadBytes { get; set; }

    /// <summary>Maximum decoded bytes per SSR read, including the cache envelope. Larger entries are misses.
    /// Null leaves the existing format limit in force. Does not limit writes or network traffic.</summary>
    public int? MaxSsrReadBytes { get; set; }

    /// <summary>
    /// The most SSR renders kept at once. The render key includes the page URL with its query string, so without a cap any visitor can
    /// add entries until Redis runs out of memory. Past the cap, the renders closest to expiring are removed. Default 10,000; null for no cap.
    /// Must be positive.
    /// </summary>
    public int? MaxSsrEntries { get; set; } = 10_000;
}

/// <summary>
/// Keeps cached props and SSR renders in Redis, so every app instance shares them. An entry is a string with the entry's expiration;
/// each tag is a set of entry keys that lives as long as its longest entry, and each entry has an index of its tags. Storing an entry
/// and removing one (or a batch of a tag's entries) are each a single script, so an entry is never left half stored or half removed.
/// By default the kind tags (<see cref="InertiaCacheTags.Props"/>, <see cref="InertiaCacheTags.Ssr"/>) are not stored, since the key already says
/// the kind: an entry with no other tag is one <c>SET</c>, and clearing a kind scans its keys. Keys live under
/// <c>{KeyPrefix}v2:</c>; the version changes whenever the stored format does, so instances of an older version are never confused.
/// Errors are not swallowed: while a page renders, Inertia.Net logs a failing store and renders without the cache, and
/// <see cref="IInertiaCache"/> reports a failed removal to its caller.
/// </summary>
internal sealed partial class RedisInertiaCacheStore : IInertiaCoordinatedCacheStore, IInertiaBulkPropStore, IInertiaFencedPropStore, IInertiaAddStore, IDisposable
{
    private const int RemoveBatch = 256;
    private const int ScanPage = 1024; // keys per SCAN reply when clearing a kind: fewer round trips; deletes still go 256 at a time
    private const string SsrIndex = "ssr-index"; // never matches a kind's SCAN pattern (inertia:ssr:*)
    private const string Version = "v2:";
    private const byte Raw = 0, Brotli = 1; // the first byte of every stored value
    private const int MaxDecodedLength = 512 * 1024 * 1024; // Redis's own string limit; a corrupt length past it is a miss

    // Records an SSR entry in the SSR index (a sorted set scored by expiry), drops expired members, and removes the entries closest to
    // expiring past the cap with their tag memberships (as RemoveMany does). Runs first in each store script, so a failing index command
    // (an ACL that denies it) fails the write before anything is stored. Returns true when the new entry is itself the one removed.
    private const string CapFunction = """
        local function cap(set, prefix, ttl, member, max)
          local time = redis.call('TIME')
          local now = tonumber(time[1]) * 1000 + math.floor(tonumber(time[2]) / 1000)
          redis.call('ZADD', set, now + ttl, member)
          redis.call('ZREMRANGEBYSCORE', set, '-inf', now)
          if redis.call('PTTL', set) < ttl then redis.call('PEXPIRE', set, ttl) end
          -- At most 256 per write, so lowering the cap on a full cache never blocks the server in one long script; each write still
          -- removes more than it adds, so the index comes back under the cap.
          local over = math.min(redis.call('ZCARD', set) - max, 256)
          if over <= 0 then return false end
          local popped = redis.call('ZPOPMIN', set, over)
          local self = false
          for i = 1, #popped, 2 do
            local old = popped[i]
            if old == member then self = true end
            local index = prefix .. 'tags:' .. old
            for _, tag in ipairs(redis.call('SMEMBERS', index)) do
              redis.call('SREM', prefix .. 'tag:' .. tag, old)
            end
            redis.call('UNLINK', prefix .. old, index)
          end
          return self
        end

        """;

    // KEYS: entry, tag index, [SSR index]. ARGV: value, entry ttl (ms), prefix, [SSR cap]. An untagged entry leaves the tags a tagged one
    // of the same key had.
    private const string SetUntaggedBody = """
        local member = string.sub(KEYS[1], string.len(ARGV[3]) + 1)
        if KEYS[3] and cap(KEYS[3], ARGV[3], tonumber(ARGV[2]), member, tonumber(ARGV[4])) then return 0 end
        for _, old in ipairs(redis.call('SMEMBERS', KEYS[2])) do
          redis.call('SREM', ARGV[3] .. 'tag:' .. old, member)
        end
        redis.call('UNLINK', KEYS[2])
        redis.call('SET', KEYS[1], ARGV[1], 'PX', ARGV[2])
        return 1
        """;

    // A fill's store: nothing changes when the entry exists (another instance stored it since the fill's read).
    private const string IfAbsent = """
        if redis.call('EXISTS', KEYS[1]) == 1 then return 0 end

        """;

    private static readonly LuaScript SetUntagged = LuaScript.Prepare(CapFunction + SetUntaggedBody);
    private static readonly LuaScript AddUntagged = LuaScript.Prepare(CapFunction + IfAbsent + SetUntaggedBody);

    // KEYS: entries. ARGV: prefix, '1' when the SSR index is kept. Removes each entry with its tag index and tag memberships (clearing a kind after a SCAN).
    private static readonly LuaScript RemoveMany = LuaScript.Prepare("""
        for _, entry in ipairs(KEYS) do
          local member = string.sub(entry, string.len(ARGV[1]) + 1)
          local index = ARGV[1] .. 'tags:' .. member
          for _, tag in ipairs(redis.call('SMEMBERS', index)) do
            redis.call('SREM', ARGV[1] .. 'tag:' .. tag, member)
          end
          redis.call('UNLINK', entry, index)
          if ARGV[2] == '1' and string.sub(member, 1, 12) == 'inertia:ssr:' then redis.pcall('ZREM', ARGV[1] .. 'ssr-index', member) end
        end
        return #KEYS
        """);

    // KEYS: entry, tag index, tag sets, [SSR index]. ARGV: value, entry ttl (ms), prefix, tag set ttl (ms), SSR cap (0 for none),
    // tags (one per tag set).
    private const string SetBody = """
        local entry, index = KEYS[1], KEYS[2]
        local max = tonumber(ARGV[5])
        local last = max > 0 and #KEYS - 1 or #KEYS
        local member = string.sub(entry, string.len(ARGV[3]) + 1)
        if max > 0 and cap(KEYS[#KEYS], ARGV[3], tonumber(ARGV[2]), member, max) then return 0 end
        for _, old in ipairs(redis.call('SMEMBERS', index)) do
          redis.call('SREM', ARGV[3] .. 'tag:' .. old, member)
        end
        redis.call('DEL', index)
        redis.call('SET', entry, ARGV[1], 'PX', ARGV[2])
        for i = 3, last do
          -- An entry that expires on its own stays in its tag sets; sweep two members per add to keep long-lived sets bounded.
          for _, old in ipairs(redis.call('SRANDMEMBER', KEYS[i], 2)) do
            if redis.call('EXISTS', ARGV[3] .. old) == 0 then redis.call('SREM', KEYS[i], old) end
          end
          redis.call('SADD', index, ARGV[i + 3])
          redis.call('SADD', KEYS[i], member)
          local ttl = redis.call('PTTL', KEYS[i])
          if ttl < tonumber(ARGV[4]) then redis.call('PEXPIRE', KEYS[i], ARGV[4]) end
        end
        if last > 2 then redis.call('PEXPIRE', index, ARGV[2]) end
        return 1
        """;

    private static readonly LuaScript Set = LuaScript.Prepare(CapFunction + SetBody);
    private static readonly LuaScript Add = LuaScript.Prepare(CapFunction + IfAbsent + SetBody);

    // KEYS: entry, tag index. ARGV: prefix, '1' when the SSR index is kept.
    private const string RemoveBody = """
        local member = string.sub(KEYS[1], string.len(ARGV[1]) + 1)
        for _, tag in ipairs(redis.call('SMEMBERS', KEYS[2])) do
          redis.call('SREM', ARGV[1] .. 'tag:' .. tag, member)
        end
        if ARGV[2] == '1' and string.sub(member, 1, 12) == 'inertia:ssr:' then redis.pcall('ZREM', ARGV[1] .. 'ssr-index', member) end
        return redis.call('UNLINK', KEYS[1], KEYS[2])
        """;

    // KEYS: entry, tag index. ARGV: prefix, '1' when the SSR index is kept, the unreadable value. Removes the entry only while it still
    // holds that value, so a fill's "write if absent" can replace it and a value stored since is left alone.
    private static readonly LuaScript RemoveUnreadable = LuaScript.Prepare("""
        if redis.call('GET', KEYS[1]) ~= ARGV[3] then return 0 end
        """ + "\n" + RemoveBody); // a raw string ends without its last line break

    // KEYS: tag set, prop fence, SSR fence. ARGV: prefix, batch size, tag, '1' when the SSR index is kept, the kind whose fence is always
    // reset ('prop' or 'ssr'). Removes up to a batch of the tag's entries with their other memberships; returns how many members it took
    // from the set. A member whose entry's current index lacks the tag is obsolete (the entry expired with its index, then the key was
    // stored again under other tags): it is dropped from the set, and the live entry is left alone. The other kind's fence is reset only
    // when an entry of that kind was removed, so removing an application tag leaves SSR fills alone.
    private static readonly LuaScript RemoveTagged = LuaScript.Prepare("""
        local removed = {}
        removed[ARGV[5]] = true
        local members = redis.call('SPOP', KEYS[1], ARGV[2])
        for _, member in ipairs(members) do
          local index = ARGV[1] .. 'tags:' .. member
          if redis.call('SISMEMBER', index, ARGV[3]) == 1 then
            for _, tag in ipairs(redis.call('SMEMBERS', index)) do
              redis.call('SREM', ARGV[1] .. 'tag:' .. tag, member)
            end
            redis.call('UNLINK', ARGV[1] .. member, index)
            if string.sub(member, 1, 12) == 'inertia:ssr:' then
              removed['ssr'] = true
              if ARGV[4] == '1' then redis.pcall('ZREM', ARGV[1] .. 'ssr-index', member) end
            else
              removed['prop'] = true
            end
          end
        end
        if removed['prop'] then redis.call('DEL', KEYS[2]) end
        if removed['ssr'] then redis.call('DEL', KEYS[3]) end
        return #members
        """);

    private readonly IConnectionMultiplexer _connection;
    private readonly bool _ownsConnection;
    private readonly InertiaRedisCacheOptions _options;
    private bool? _sharesSlots;
    private volatile bool _mgetDenied;
    private readonly string _prefix;
    private readonly InertiaMetrics? _metrics;

    // Each key's fixed start, encoded once: Prepend keeps it as bytes in front of the key's own text, so no key string is built per call.
    private readonly RedisKey _propKey, _ssrKey, _propTagsKey, _ssrTagsKey, _propFence, _ssrFence, _ssrIndex, _tagKey;

    public RedisInertiaCacheStore(IOptions<InertiaRedisCacheOptions> options, IServiceProvider services)
    {
        _metrics = (InertiaMetrics?)services.GetService(typeof(InertiaMetrics));
        _options = options.Value;
        _ownsConnection = _options.Configuration is not null;
        _prefix = _options.KeyPrefix + (_options.IndexKindTags ? "v2-indexed:" : Version);
        _propKey = Utf8(_prefix + "inertia:prop:");
        _ssrKey = Utf8(_prefix + "inertia:ssr:");
        _propTagsKey = Utf8(_prefix + "tags:inertia:prop:");
        _ssrTagsKey = Utf8(_prefix + "tags:inertia:ssr:");
        _propFence = Utf8(_prefix + "epoch:prop");
        _ssrFence = Utf8(_prefix + "epoch:ssr");
        _ssrIndex = Utf8(_prefix + SsrIndex);
        _tagKey = Utf8(_prefix + "tag:");
        _connection = _options.Configuration is { } configuration
            ? ConnectionMultiplexer.Connect(configuration)
            : (IConnectionMultiplexer?)services.GetService(typeof(IConnectionMultiplexer))
              ?? throw new InvalidOperationException("Set InertiaRedisCacheOptions.Configuration or register an IConnectionMultiplexer.");
    }

    public void Dispose()
    {
        if (_ownsConnection) _connection.Dispose();
    }

    private IDatabase Database => _connection.GetDatabase(_options.Database);

    private string Prefix => _prefix;

    private static RedisKey Utf8(string value) => System.Text.Encoding.UTF8.GetBytes(value);

    // The entry's Redis key, and the key of its tag index: the same bytes as Prefix + key.ToString() (+ "tags:"), without building them.
    private RedisKey Name(InertiaCacheKey key) => ((RedisKey)key.Value).Prepend(key.Kind == InertiaCacheEntryKind.Ssr ? _ssrKey : _propKey);

    private RedisKey TagsName(InertiaCacheKey key) => ((RedisKey)key.Value).Prepend(key.Kind == InertiaCacheEntryKind.Ssr ? _ssrTagsKey : _propTagsKey);

    // Without a cap no SSR index is kept, and removals send no sorted-set command (a cache ACL need not allow one). With it, removals
    // drop index members with pcall: a denied ZREM leaves a stale member that expires, never a half-done removal.
    private string IndexesSsr => _options.MaxSsrEntries is null ? "0" : "1";

    public async ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // A lease: the reply is read into a pooled buffer and copied once, into the exact array the caller keeps.
        using var lease = await Database.StringGetLeaseAsync(Name(key));
        if (lease is null || OverBudget(key.Kind, lease.Span)) return null;
        var value = Decode(lease.Span);
        _metrics?.Transfer(key.Kind, "redis", lease.Span.Length, value?.Length ?? 0);
        if (value is not null) return value;
        DropUnreadable(key, lease.Span.ToArray());
        return null;
    }

    // A value that cannot be decoded (damaged, or written by an incompatible build under this format) is removed in the background,
    // so the next fill's "write if absent" stores a fresh one instead of finding the key taken until it expires.
    private void DropUnreadable(InertiaCacheKey key, byte[] stored)
    {
        _ = DropAsync();

        async Task DropAsync()
        {
            try
            {
                await Database.ScriptEvaluateAsync(RemoveUnreadable.ExecutableScript, [Name(key), TagsName(key)], [Prefix, IndexesSsr, stored]);
            }
            catch (Exception)
            {
                // Best effort: the entry still expires on its own.
            }
        }
    }

    // One MGET for a page's cached props instead of a GET each. On Redis Cluster the keys share a slot only through a hash tag in KeyPrefix;
    // without one, or when an ACL or the client's CommandMap denies MGET, each key is read on its own (pipelined, as before).
    public async ValueTask<ReadOnlyMemory<byte>?[]> GetManyAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken) =>
        (await ReadManyAsync(keys, fenced: false, cancellationToken)).Values;

    // The same MGET with the prop fence in front: a key read as missing needs no observation of its own before its fill.
    public ValueTask<FencedPropRead> GetFencedAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken) =>
        ReadManyAsync(keys, fenced: true, cancellationToken);

    public ValueTask<FencedPropRead> ReadLimitedAsync(InertiaCacheKey[] keys, int[] limits, CancellationToken token) =>
        ReadManyAsync(keys, true, token, limits);

    // A wide reader can still use an entry rejected by a narrower one during a rolling deployment.
    private bool OverBudget(InertiaCacheEntryKind kind, ReadOnlySpan<byte> stored, int? recipe = null)
    {
        var configured = kind == InertiaCacheEntryKind.Ssr ? _options.MaxSsrReadBytes : _options.MaxPropReadBytes;
        if (configured is null && recipe is null) return false;
        var limit = Math.Min(configured ?? int.MaxValue, recipe ?? int.MaxValue);
        var exceeds = stored.Length != 0 && (stored[0] == Raw ? stored.Length - 1 > limit :
            stored[0] == Brotli && stored.Length >= 5 && BinaryPrimitives.ReadInt32LittleEndian(stored[1..]) > limit);
        if (exceeds) _metrics?.OverBudget(kind, "redis", stored.Length);
        return exceeds;
    }

    private async ValueTask<FencedPropRead> ReadManyAsync(InertiaCacheKey[] keys, bool fenced, CancellationToken cancellationToken, int[]? limits = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = Database;
        var values = new ReadOnlyMemory<byte>?[keys.Length];
        if (!_mgetDenied && SharesSlots && (fenced || keys.Length > 1))
        {
            var offset = fenced ? 1 : 0;
            var names = new RedisKey[keys.Length + offset];
            if (fenced) names[0] = _propFence;
            for (var i = 0; i < keys.Length; i++) names[i + offset] = Name(keys[i]);
            if (await MultiGetAsync(names) is { } stored)
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    var item = stored[i + offset];
                    // This key may be valid for another reader. Never drop it for a recipe-specific limit.
                    if (!item.IsNull && OverBudget(keys[i].Kind, ((ReadOnlyMemory<byte>)item).Span, limits?[i])) continue;
                    if (DecodeMemory(keys[i].Kind, item) is { } value) values[i] = value;
                    else if (!item.IsNull) DropUnreadable(keys[i], (byte[])item!);
                }

                // Only a miss needs the fence: a page of hits allocates no string for it.
                return new(values, fenced && Array.IndexOf(values, null) >= 0 ? PropGeneration(stored[0]) : null);
            }
        }

        if (keys.Length == 1 && limits is null)
        {
            var one = await GetAsync(keys[0], cancellationToken);
            values[0] = one is null ? (ReadOnlyMemory<byte>?)null : one;
            return new(values, null);
        }

        // Each key on its own: a failed read (one shard timing out) misses only its own prop. All failing is reported as a failed read.
        var reads = new Task<RedisValue>[keys.Length];
        for (var i = 0; i < keys.Length; i++) reads[i] = database.StringGetAsync(Name(keys[i]));
        Exception? failure = null;
        var succeeded = 0;
        for (var i = 0; i < reads.Length; i++)
        {
            try
            {
                var stored = await reads[i];
                if (!stored.IsNull && OverBudget(keys[i].Kind, ((ReadOnlyMemory<byte>)stored).Span, limits?[i]))
                {
                    succeeded++;
                    continue;
                }
                if (DecodeMemory(keys[i].Kind, stored) is { } value) values[i] = value;
                else if (!stored.IsNull) DropUnreadable(keys[i], (byte[])stored!);
                succeeded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failure ??= ex;
            }
        }

        if (succeeded == 0 && failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        return new(values, null);
    }

    // Cached once known: a server is not switched between standalone and cluster mode under a running app. Before the first connection
    // the topology is unknown (servers report standalone), so keys are read one by one until then.
    private bool SharesSlots
    {
        get
        {
            if (_sharesSlots is { } shares) return shares;
            if (HasHashTag(_options.KeyPrefix)) return (_sharesSlots = true).Value;
            if (!_connection.IsConnected) return false;
            return (_sharesSlots = !_connection.GetServers().Any(server => server.ServerType == ServerType.Cluster)).Value;
        }
    }

    private async ValueTask<RedisValue[]?> MultiGetAsync(RedisKey[] keys)
    {
        try { return await Database.StringGetAsync(keys); }
        catch (Exception ex) when (ex is RedisCommandException || ex is RedisServerException
            && (ex.Message.StartsWith("NOPERM", StringComparison.Ordinal) || ex.Message.StartsWith("ERR unknown command", StringComparison.Ordinal)))
        {
            // Either the client's CommandMap or the server disallows MGET. Use individual reads from now on.
            _mgetDenied = true;
            return null;
        }
    }

    // Redis hashes only the part between the first '{' and the next '}', when it is not empty.
    internal static bool HasHashTag(string prefix) =>
        prefix.IndexOf('{', StringComparison.Ordinal) is var open and >= 0 && prefix.IndexOf('}', open + 1) is var close && close > open + 1;

    // A raw value is a slice of the reply's own array: no second copy.
    private ReadOnlyMemory<byte>? DecodeMemory(InertiaCacheEntryKind kind, RedisValue stored)
    {
        if (stored.IsNull) return null;
        var memory = (ReadOnlyMemory<byte>)stored;
        if (memory.Length > 0 && memory.Span[0] == Raw)
        {
            _metrics?.Transfer(kind, "redis", memory.Length, memory.Length - 1);
            return memory[1..];
        }
        // Typed: a null byte[] would convert to an empty value, a hit, instead of a miss.
        var decoded = Decode(memory.Span);
        _metrics?.Transfer(kind, "redis", memory.Length, decoded?.Length ?? 0);
        return decoded is not null ? decoded : (ReadOnlyMemory<byte>?)null;
    }

    internal static byte[]? Decode(byte[]? stored) => stored is null ? null : Decode(stored.AsSpan());

    internal static byte[]? Decode(ReadOnlySpan<byte> stored)
    {
        if (stored.Length == 0) return null;
        if (stored[0] == Raw) return stored[1..].ToArray();
        if (stored[0] != Brotli || stored.Length < 5) return null; // not a format this version wrote: a miss
        var length = BinaryPrimitives.ReadInt32LittleEndian(stored[1..]);
        if (length is < 0 or > MaxDecodedLength) return null;
        var value = new byte[length];
        return BrotliDecoder.TryDecompress(stored[5..], value, out var written) && written == value.Length ? value : null;
    }

    internal static byte[] Encode(byte[] value, int? threshold)
    {
        if (threshold is { } min && value.Length >= min)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(BrotliEncoder.GetMaxCompressedLength(value.Length) + 5);
            try
            {
                // Quality 4 compresses HTML and JSON several times over at a small fraction of the default quality's cost.
                if (BrotliEncoder.TryCompress(value, buffer.AsSpan(5), out var written, quality: 2, window: 22) && written + 5 < value.Length)
                {
                    buffer[0] = Brotli;
                    BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), value.Length);
                    return buffer.AsSpan(0, written + 5).ToArray();
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        var raw = new byte[value.Length + 1];
        value.CopyTo(raw.AsSpan(1));
        return raw;
    }

    public async ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
        await StoreAsync(key, value, options, ifAbsent: false, cancellationToken);

    public ValueTask<bool> AddAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) =>
        StoreAsync(key, value, options, ifAbsent: true, cancellationToken);

    private async ValueTask<bool> StoreAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, bool ifAbsent, CancellationToken cancellationToken,
        InertiaCacheObservation? observed = null, InertiaCacheLease? lease = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        cancellationToken.ThrowIfCancellationRequested();
        var ttl = (long)Math.Ceiling(options.Expiration.TotalMilliseconds);
        if (ttl <= 0)
        {
            if (ifAbsent) return false;
            await RemoveAsync(key, cancellationToken);
            return true;
        }

        var stored = Encode(value, _options.CompressionThreshold);
        var tags = OwnTags(key, options.Tags);

        // The SSR index joins the entry's own script, so an entry and its place under the cap change together.
        var cap = key.Kind == InertiaCacheEntryKind.Ssr && _options.MaxSsrEntries is { } max ? max : 0;
        if (tags.Count == 0 && ifAbsent && cap == 0 && observed is null && lease is null)
        {
            // A fill of an untagged entry: one SET NX instead of the script. It leaves a tag index that Redis kept after evicting the
            // entry (maxmemory), so removing one of those old tags later also drops this entry: at worst one extra reload.
            return await Database.StringSetAsync(Name(key), stored, TimeSpan.FromMilliseconds(ttl), When.NotExists);
        }

        if (tags.Count == 0 && cap == 0 && lease is null && observed is { Version: null })
        {
            // The same SET NX for a fill observed as a miss, behind the fence check.
            return (int)await Database.ScriptEvaluateAsync(PublishMiss, [Fence(key.Kind), Name(key)],
                [observed.Generation, StripeOf(key), stored, ttl]) == 1;
        }

        if (tags.Count == 0 && observed is null && lease is null)
        {
            return (int)await Database.ScriptEvaluateAsync((ifAbsent ? AddUntagged : SetUntagged).ExecutableScript,
                cap > 0 ? [Name(key), TagsName(key), _ssrIndex] : [Name(key), TagsName(key)],
                cap > 0 ? [stored, ttl, Prefix, cap] : [stored, ttl, Prefix]) == 1;
        }

        var coordinated = observed is not null || lease is not null;
        var start = coordinated ? 3 : 0;
        var keys = new RedisKey[start + tags.Count + (cap > 0 ? 3 : 2)];
        var args = new RedisValue[(coordinated ? 5 : 0) + tags.Count + 5];
        var at = coordinated ? 5 : 0;
        if (coordinated)
        {
            keys[0] = Fence(key.Kind);
            keys[1] = Prefix + "owner:" + lease?.Target;
            keys[2] = Prefix + "last:" + lease?.Target;
            args[0] = observed?.Generation ?? lease!.Generation;
            args[1] = observed is null ? "*" : observed.Version ?? "";
            args[2] = lease?.Token ?? "";
            args[3] = InertiaCacheObservation.Deadline(value);
            args[4] = observed is null ? "" : StripeOf(key);
        }

        keys[start] = Name(key);
        keys[start + 1] = TagsName(key);
        args[at] = stored;
        args[at + 1] = ttl;
        args[at + 2] = Prefix;
        args[at + 3] = ttl;
        args[at + 4] = cap;
        for (var i = 0; i < tags.Count; i++)
        {
            keys[start + i + 2] = ((RedisKey)tags[i]).Prepend(_tagKey);
            args[at + i + 5] = tags[i];
        }

        if (cap > 0) keys[^1] = _ssrIndex;
        if (coordinated) return (int)await Database.ScriptEvaluateAsync(Publish, keys, args) == 1;
        return (int)await Database.ScriptEvaluateAsync((ifAbsent ? Add : Set).ExecutableScript, keys, args) == 1;
    }

    // By default the tag its kind implies is left out (a prop explicitly tagged inertia:ssr is indexed like any other tag).
    private IReadOnlyList<string> OwnTags(InertiaCacheKey key, IReadOnlyList<string> tags)
    {
        var implied = key.Kind == InertiaCacheEntryKind.Ssr ? InertiaCacheTags.Ssr : InertiaCacheTags.Props;
        if (tags.Count == 0) return _options.IndexKindTags ? [implied] : tags;
        if (tags is [var only] && only == implied) return _options.IndexKindTags ? tags : [];
        var own = new List<string>(_options.IndexKindTags ? tags.Count + 1 : tags.Count);
        if (_options.IndexKindTags) own.Add(implied);
        foreach (var tag in tags)
        {
            if (tag != implied && !own.Contains(tag)) own.Add(tag);
        }

        return own;
    }

    public async ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (key.Kind == InertiaCacheEntryKind.Prop)
            await Database.ScriptEvaluateAsync(RemoveProp, [Name(key), TagsName(key), _propFence], [Prefix, IndexesSsr, StripeOf(key)]);
        else await Database.ScriptEvaluateAsync(RemoveFenced, [Name(key), TagsName(key), _ssrFence], [Prefix, IndexesSsr]);
    }

    // KEYS: entry, tag index, SSR fence. ARGV: prefix, '1' when the SSR index is kept.
    private static readonly string RemoveFenced = "redis.call('DEL', KEYS[3])\n" + RemoveBody;

    // KEYS: entry, tag index, prop fence. ARGV: prefix, '1' when the SSR index is kept, the key's stripe. Logs the removal in the fence
    // (see FenceFunction): fills of other stripes stay current, and peers that compare the whole fence see it change.
    private static readonly string RemoveProp = """
        local current = redis.call('GET', KEYS[3])
        if current then
          local count = #current >= 48 and tonumber(string.sub(current, 33, 48), 16) or 0
          redis.call('SET', KEYS[3], string.sub(current, 1, 32) .. string.format('%016x', count + 1) .. ARGV[3] .. string.sub(current, 49, 174))
        end
        """ + "\n" + RemoveBody;

    public async ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tag);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = tag == InertiaCacheTags.Ssr ? "ssr" : "prop";
        if (!_options.IndexKindTags && tag is (InertiaCacheTags.Props or InertiaCacheTags.Ssr))
        {
            // Every entry of the kind, then (below) the entries of the other kind that carry the tag explicitly.
            await Database.KeyDeleteAsync(kind == "ssr" ? _ssrFence : _propFence);
            await ClearKindAsync(tag == InertiaCacheTags.Ssr ? "inertia:ssr:" : "inertia:prop:", cancellationToken);
        }

        RedisKey set = ((RedisKey)tag).Prepend(_tagKey);
        // In batches, so a tag on every entry (InertiaCacheTags.Props) does not block the server in one long script. Each batch also
        // resets the fence, so a claim made during a multi-batch clear cannot republish a value read before its batch.
        while ((int)await Database.ScriptEvaluateAsync(RemoveTagged.ExecutableScript, [set, _propFence, _ssrFence], [Prefix, RemoveBatch, tag, IndexesSsr, kind]) == RemoveBatch)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    // A rare admin operation, so a SCAN of every primary replaces a set that every write would have to maintain.
    private async Task ClearKindAsync(string kind, CancellationToken cancellationToken)
    {
        var database = Database.Database;
        var pattern = Glob(Prefix + kind) + "*";
        var batch = new List<RedisKey>(RemoveBatch);
        foreach (var server in _connection.GetServers().Where(static s => !s.IsReplica))
        {
            await foreach (var key in server.KeysAsync(database, pattern, ScanPage).WithCancellation(cancellationToken))
            {
                batch.Add(key);
                if (batch.Count == RemoveBatch) await RemoveBatchAsync(batch);
            }

            if (batch.Count > 0) await RemoveBatchAsync(batch);
        }
    }

    private async Task RemoveBatchAsync(List<RedisKey> keys)
    {
        await Database.ScriptEvaluateAsync(RemoveMany.ExecutableScript, [.. keys], [Prefix, IndexesSsr]);
        keys.Clear();
    }

    private static string Glob(string literal)
    {
        var builder = new System.Text.StringBuilder(literal.Length + 4);
        foreach (var c in literal)
        {
            if (c is '*' or '?' or '[' or ']' or '\\') builder.Append('\\');
            builder.Append(c);
        }

        return builder.ToString();
    }
}
