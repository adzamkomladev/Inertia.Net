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

internal sealed class RedisLimits(string scope, IDatabase database) : SharedLimits(scope)
{
    private const string Read = """
        local t = redis.call('TIME')
        local result = {t[1] * 1000 + math.floor(t[2] / 1000)}
        for i,k in ipairs(KEYS) do result[i+1] = redis.call('GET', k) end
        return result
        """;

    // Compare every key before writing any. The three arguments per key are the observed
    // value, replacement and absolute expiry. Empty strings represent absent values.
    private const string Commit = """
        local t = redis.call('TIME')
        local now = t[1] * 1000 + math.floor(t[2] / 1000)
        for i,k in ipairs(KEYS) do
            local j = i * 3
            if (redis.call('GET', k) or '') ~= ARGV[j-2] then return 0 end
            if ARGV[j-1] ~= '' and tonumber(ARGV[j]) <= now then return 0 end
        end
        for i,k in ipairs(KEYS) do
            local j = i * 3
            if ARGV[j-1] ~= '' then redis.call('SET', k, ARGV[j-1], 'PXAT', ARGV[j]) end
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

            var args = new RedisValue[keys.Length * 3];
            for (var i = 0; i < keys.Length; i++)
            {
                batch.Changes.TryGetValue(i, out var change);
                args[i * 3] = values[i] ?? "";
                args[i * 3 + 1] = change.Data ?? "";
                args[i * 3 + 2] = change.Expires;
            }
            token.ThrowIfCancellationRequested();
            if ((long)await database.ScriptEvaluateAsync(Commit, redisKeys, args).WaitAsync(token).ConfigureAwait(false) == 1)
                return result;
            if (attempt >= 2) await Task.Delay(Random.Shared.Next(1, 16), token).ConfigureAwait(false);
        }
        throw new TimeoutException("PWA limit reservation could not commit due to concurrent updates.");
    }
}
