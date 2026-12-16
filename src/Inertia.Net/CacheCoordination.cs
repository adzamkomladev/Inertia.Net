using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Inertia.Net;

/// <summary>Optional shared-store guarantees. A successful publication acknowledges admission at the point of the write.</summary>
public interface IInertiaCoordinatedCacheStore : IInertiaCacheStore
{
    /// <summary>Observes the current version and invalidation fence, including for a missing key.</summary>
    ValueTask<InertiaCacheObservation> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken);

    /// <summary>Tries to claim a render target for a finite time. Returns null when another host owns it.</summary>
    ValueTask<InertiaCacheLease?> TryAcquireAsync(string target, TimeSpan lifetime, CancellationToken cancellationToken);

    /// <summary>Releases only the supplied owner's claim.</summary>
    ValueTask ReleaseAsync(InertiaCacheLease lease, CancellationToken cancellationToken);

    /// <summary>Publishes the next attempt only for a live owner and a matching, admitted render.</summary>
    ValueTask<bool> CompleteAsync(InertiaCacheLease lease, InertiaCacheKey key, DateTimeOffset nextAttempt, CancellationToken cancellationToken);

    /// <summary>Publishes only if the supplied observation and/or render lease still match, including their clear generations.</summary>
    ValueTask<bool> TryPublishAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options,
        InertiaCacheObservation? observed, InertiaCacheLease? lease, CancellationToken cancellationToken);

    /// <summary>Reads or advances a configured dependency group's output generation. Names must come from bounded configuration.</summary>
    ValueTask<string> GenerationAsync(string group, bool advance, CancellationToken cancellationToken);
}

/// <summary>A backing-store observation used for compare-and-replace.</summary>
public sealed class InertiaCacheObservation(InertiaCacheKey key, string generation, string? version, long freshUntil)
{
    /// <summary>The observed key.</summary>
    public InertiaCacheKey Key { get; } = key;
    /// <summary>The invalidation fence.</summary>
    public string Generation { get; } = generation;
    /// <summary>Opaque content version, null for a miss.</summary>
    public string? Version { get; } = version;
    /// <summary>Freshness deadline in Unix milliseconds; zero if unknown.</summary>
    public long FreshUntil { get; } = freshUntil;

    internal static long Deadline(byte[]? value) => value is { Length: >= 18 } ? BinaryPrimitives.ReadInt64LittleEndian(value.AsSpan(2)) : 0;

    internal static bool CanPublish(InertiaCacheKey key, InertiaCacheEntryOptions options, InertiaCacheObservation? observed, InertiaCacheLease? lease)
    {
        if (options.Expiration <= TimeSpan.Zero || (observed is null && lease is null)) return false;
        if (observed is not null && (observed.Key != key || observed.Version is "" or "*")) return false;
        return lease is null || (key.Kind == InertiaCacheEntryKind.Ssr && !string.IsNullOrEmpty(lease.Token)
            && (observed is null || lease.Generation == observed.Generation));
    }
}

/// <summary>A time-limited render claim. Only the granting store can validate it.</summary>
public sealed class InertiaCacheLease(string target, string token, string generation, long freshUntil, DateTimeOffset? nextAttempt = null)
{
    /// <summary>The deployment-specific target identifier.</summary>
    public string Target { get; } = target;
    /// <summary>Unique owner token.</summary>
    public string Token { get; } = token;
    /// <summary>The render invalidation fence at acquisition.</summary>
    public string Generation { get; } = generation;
    /// <summary>Confirmed freshness deadline in Unix milliseconds; zero if unknown.</summary>
    public long FreshUntil { get; } = freshUntil;
    /// <summary>The owner's confirmed schedule, or null if no matching entry remains.</summary>
    public DateTimeOffset? NextAttempt { get; } = nextAttempt;
}

internal sealed partial class InertiaCaching
{
    private static readonly InertiaCacheObservation FailedObservation = new(default, "", null, 0);

    private IInertiaCoordinatedCacheStore Coordinated => Store as IInertiaCoordinatedCacheStore
        ?? throw new InvalidOperationException("Distributed cache coordination requires an IInertiaCoordinatedCacheStore.");

    internal async ValueTask<InertiaCacheObservation?> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        if (Store is not IInertiaCoordinatedCacheStore store) return null;
        try
        {
            if (store is ICacheCoordinationValidator { SupportsCoordination: false }) return null;
            return await store.ObserveAsync(key, cancellationToken);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "observe", key);
            return FailedObservation;
        }
    }

    internal static string Identity(params ReadOnlySpan<string?> parts)
    {
        var hash = t_sha ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var part in parts) AppendIdentity(hash, part);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        hash.GetHashAndReset(digest);
        return Convert.ToHexString(digest);
    }

    // Length-prefix UTF-8 bytes (-1 for null), preserving the legacy mount encoding exactly.
    private static void AppendIdentity(IncrementalHash hash, string? part)
    {
        Span<byte> length = stackalloc byte[sizeof(int)];
        var count = part is null ? -1 : Encoding.UTF8.GetByteCount(part);
        BinaryPrimitives.WriteInt32LittleEndian(length, count);
        hash.AppendData(length);
        if (part is null) return;
        Span<byte> bytes = count <= 256 ? stackalloc byte[count] : new byte[count];
        Encoding.UTF8.GetBytes(part, bytes);
        hash.AppendData(bytes);
    }
}
