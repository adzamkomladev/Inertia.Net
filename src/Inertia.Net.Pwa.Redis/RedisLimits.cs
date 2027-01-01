using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Inertia.Net.Pwa;

/// <summary>Registers a shared Redis limit store for PWA writes and push attempts.</summary>
public static class InertiaPwaRedisLimits
{
    /// <summary>
    /// Share limits through the registered <see cref="IConnectionMultiplexer"/>. Use the same stable scope and limits
    /// on all workers. Use a persistent Redis instance with eviction disabled.
    /// </summary>
    public static IServiceCollection AddInertiaPwaRedisLimits(this IServiceCollection services, string scope = "default") =>
        SharedLimits.Register(services, scope, sp =>
            new RedisLimits(scope, sp.GetRequiredService<IConnectionMultiplexer>().GetDatabase()));
}

internal sealed class RedisLimits(string scope, IDatabase database) : SharedLimits(scope, "redis")
{
    // The reservation script increments a daily counter. The independent probe only replaces its own expiring key.
    protected override async ValueTask<Guid> MarkAsync(string key, Guid marker, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await database.StringSetAsync(key, marker.ToString("N"), TimeSpan.FromMinutes(10))
            .WaitAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("The shared PWA limit probe could not be written.");
        return marker;
    }

    private const string Write = """
        local used = tonumber(redis.call('GET', KEYS[1]) or '0')
        if used == 0 then redis.call('SET', KEYS[1], 1, 'PX', ARGV[2])
        elseif used >= tonumber(ARGV[1]) then return math.max(1, redis.call('PTTL', KEYS[1]))
        else redis.call('INCR', KEYS[1]) end
        return 0
        """;

    protected override async ValueTask<TimeSpan> WriteAsync(string key, int limit, TimeSpan window, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = await database.ScriptEvaluateAsync(Write, [key], [limit, (long)window.TotalMilliseconds])
            .WaitAsync(token).ConfigureAwait(false);
        return TimeSpan.FromMilliseconds((long)result);
    }

    private const string Read = """
        local t = redis.call('TIME')
        local result = {t[1] * 1000 + math.floor(t[2] / 1000)}
        for i,k in ipairs(KEYS) do result[i+1] = redis.call('GET', k) end
        return result
        """;

    // Compare the event and rate rows before writing anything. Other events can advance the day
    // counter without invalidating this decision. Re-evaluate the last permit in .NET so callers
    // still learn exactly when the budget is exhausted. Never advance across a UTC day boundary.
    private const string Commit = """
        local t = redis.call('TIME')
        local now = t[1] * 1000 + math.floor(t[2] / 1000)
        local total = tonumber(redis.call('GET', KEYS[1]) or '0')
        if now >= tonumber(ARGV[3]) or total >= tonumber(ARGV[#ARGV]) then return 0 end
        if total ~= tonumber(ARGV[1]) and total + 1 == tonumber(ARGV[#ARGV]) then return 0 end
        for i=2,#KEYS do
            local j = i * 3
            if (redis.call('GET', KEYS[i]) or '') ~= ARGV[j-2] then return 0 end
            if ARGV[j-1] ~= '' and tonumber(ARGV[j]) <= now then return 0 end
        end
        redis.call('SET', KEYS[1], total + 1, 'PXAT', ARGV[3])
        for i=2,#KEYS do
            local j = i * 3
            if ARGV[j-1] ~= '' then redis.call('SET', KEYS[i], ARGV[j-1], 'PXAT', ARGV[j]) end
        end
        return 1
        """;

    protected override async ValueTask<T> UpdateAsync<T>(string[] keys, Func<LimitBatch, T> decide, CancellationToken token)
    {
        var redisKeys = Array.ConvertAll(keys, static key => (RedisKey)key);
        for (var attempt = 0; attempt < 32; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var snapshot = (RedisResult[])(await database.ScriptEvaluateAsync(Read, redisKeys)
                .WaitAsync(token).ConfigureAwait(false))!;
            var values = new string?[keys.Length];
            for (var i = 0; i < keys.Length; i++) values[i] = (string?)snapshot[i + 1];
            var batch = new LimitBatch((long)snapshot[0], values);
            var result = decide(batch);
            if (batch.Changes.Count == 0) return result;

            var args = new RedisValue[keys.Length * 3 + 1];
            args[^1] = batch.DailyLimit;
            for (var i = 0; i < keys.Length; i++)
            {
                batch.Changes.TryGetValue(i, out var change);
                args[i * 3] = values[i] ?? (i == 0 ? "0" : "");
                args[i * 3 + 1] = change.Data ?? "";
                args[i * 3 + 2] = change.Expires;
            }
            token.ThrowIfCancellationRequested();
            if ((long)await database.ScriptEvaluateAsync(Commit, redisKeys, args).WaitAsync(token).ConfigureAwait(false) == 1)
                return result;
            LimitMetrics.Retries.Add(1, new KeyValuePair<string, object?>("provider", "redis"));
            if (attempt >= 2) await Task.Delay(Random.Shared.Next(1, 16), token).ConfigureAwait(false);
        }
        throw new TimeoutException("PWA limit reservation could not commit due to concurrent updates.");
    }
}
