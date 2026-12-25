using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

internal sealed class PropRefreshSettings
{
    public TimeSpan BeforeExpiry { get; set; }
    public RevisionCheck? Validation { get; set; }

    // Validate the resolved recipe before lookup, including on a cold miss. Never retain it on the policy.
    public static void Validate(PropCaching caching, TimeSpan beforeExpiry, string[]? invalidateTags)
    {
        if (caching is PropCaching.Factory) return;
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(beforeExpiry, caching.Duration);
        if (invalidateTags is not null && invalidateTags.Any(tag => caching.Tags.Contains(tag, StringComparer.Ordinal)))
            throw new ArgumentException("A dependent tag cannot remove the refreshed prop.", nameof(invalidateTags));
    }

    public bool Due(PropCaching caching, long deadline, TimeProvider time)
    {
        if (BeforeExpiry == TimeSpan.Zero || deadline == long.MaxValue) return false;
        var window = (long)BeforeExpiry.TotalMilliseconds;
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        if (now < deadline - window) return false; // jitter only moves the start later
        // Stable for every hit on this generation. No sleeping worker, timer, or registry of idle keys.
        var jitter = (uint)HashCode.Combine(caching.Key, deadline) % (1 + window / 5);
        return now >= deadline - window + jitter;
    }
}

internal sealed record RevisionCheck(string Property, Func<IServiceProvider, CancellationToken, ValueTask<string?>> Read, string[] Tags)
{
    public string? FromJson(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty(Property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }
}

internal sealed class PropRefresh(InertiaProp prop, string path, CachedProp hit, int identity)
{
    private readonly PropCaching _settings = prop.Caching!;
    private readonly long _stamp = hit.Stamp;
    private readonly long _deadline = hit.FreshUntil;
    // Hashed once this response wins the claim (see Claimed), then the bytes are dropped: never retained past the response.
    private ReadOnlyMemory<byte> _json = prop.Refresh is null ? default : hit.Json;
    private byte[]? _digest;
    private int _started;

    // Only a claimed refresh needs the digest of the value it saw.
    public void Claimed()
    {
        if (prop.Refresh is not null) _digest = SHA256.HashData(_json.Span);
        _json = default;
    }

    public InertiaCacheKey Key => _settings.StoreKey;
    public string[] Tags => _settings.Tags;
    public string Path => path;
    public long Claim { get; set; }

    // A loader ignoring cancellation still occupies one reservation after its worker times out.
    public void ReleaseIfPending(InertiaRefreshQueue queue)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) queue.ReleaseProp();
    }

    public async Task RunAsync(InertiaPageWriter owner, IServiceScopeFactory scopes, CancellationToken token)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        var cache = owner.Caching;
        var policy = prop.Refresh;
        using var onTimeout = policy is null ? default : token.Register(() => owner.Refreshes.BackOff(identity));
        try
        {
            // Bypass the local copy: another host may already have renewed or removed this generation.
            var observed = await cache.ObserveAsync(Key, token);
            if (observed is { Version: null } || (observed is { FreshUntil: not 0 } && observed.FreshUntil != _deadline) ||
                cache.InvalidationStamp(Key, _settings.Tags) != _stamp ||
                await cache.Store.GetAsync(Key, token) is not { } original ||
                !CacheEntry.TryReadProp(original, Now(), out var current) || current.FreshUntil != _deadline ||
                (policy is not null && !CacheEntry.MatchesTags(Key.Kind, original, _settings.Tags)) ||
                (_digest is not null && !_digest.AsSpan().SequenceEqual(SHA256.HashData(current.Json.Span))) ||
                (!current.IsStale && (policy is null || !policy.Due(_settings, _deadline, owner.TimeProvider)))) return;

            token.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            var validation = policy?.Validation;
            string? revision = null;
            var unchanged = false;
            if (validation is not null)
            {
                var previous = validation.FromJson(current.Json);
                if (string.IsNullOrWhiteSpace(previous)) return;
                using var timeout = prop.TimeoutTicks > 0 ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
                timeout?.CancelAfter(TimeSpan.FromTicks(prop.TimeoutTicks));
                var validationToken = timeout?.Token ?? token;
                revision = await validation.Read(scope.ServiceProvider, validationToken);
                validationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(revision)) return;
                unchanged = revision == previous;
            }

            byte[] entry;
            if (unchanged)
            {
                using var buffer = new PooledBufferWriter(original.Length);
                var scrollLength = CacheEntry.BeginProp(buffer, current.Scroll);
                current.Json.Span.CopyTo(buffer.GetSpan(current.Json.Length));
                buffer.Advance(current.Json.Length);
                var (fresh, expires) = cache.Times(_settings.Duration, _settings.Expiration);
                entry = CacheEntry.EndProp(buffer, current.Scroll, scrollLength, fresh, expires, _settings.Tags, out _);
            }
            else
            {
                var value = await prop.ResolveAsync(scope.ServiceProvider, token);
                token.ThrowIfCancellationRequested();
                entry = owner.CreateCacheEntry(prop.ValueType, value, PropsWriter.ScrollOf(prop, value), _settings, path, out var replacement);
                if (validation is not null && validation.FromJson(replacement.Json) != revision) return;
            }

            if (prop.Tables?.Covers(_settings) == false) return; // it read a table a write could have changed meanwhile
            if (!_settings.Accepts(entry.Length) || !CacheEntry.TryReadProp(original, Now(), out _)) return;
            if (policy is not null && observed is null)
            {
                var latest = await cache.Store.GetAsync(Key, token);
                if (!original.AsSpan().SequenceEqual(latest) || !CacheEntry.TryReadProp(original, Now(), out _)) return;
            }
            token.ThrowIfCancellationRequested();
            if (!await cache.SetAsync(Key, entry, _settings.Expiration, _settings.Tags, token, _stamp, observed: observed)) return;
            if (!unchanged && validation is { Tags.Length: > 0 })
            {
                // Plain SetAsync does not acknowledge admission; a rejected store must not trigger a rewarm.
                if (observed is null)
                {
                    var stored = await cache.Store.GetAsync(Key, token);
                    if (!entry.AsSpan().SequenceEqual(stored)) return;
                }
                var services = scope.ServiceProvider;
                var groups = services.GetServices<CacheDependency>().ToArray();
                foreach (var tag in validation.Tags)
                {
                    if (groups.Any(group => group.Tag == tag))
                    {
                        var failures = await services.GetRequiredService<IInertiaCacheDependencies>().InvalidateAsync(tag, token);
                        foreach (var failure in failures.Values) cache.LogRefreshFailure(failure, $"dependencies of '{path}'");
                    }
                    else await services.GetRequiredService<IInertiaCache>().RemoveByTagAsync(tag, token);
                }
            }
        }
        finally
        {
            owner.Refreshes.ReleaseProp();
            if (policy is not null) owner.Refreshes.BackOff(identity);
        }

        long Now() => owner.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
    }
}
