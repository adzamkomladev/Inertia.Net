using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Inertia.Net;

// Optional read optimizations for the built-in stores. A missing generation uses the store's
// ordinary atomic initializer. Only an authoritative miss or a versioned refresh can carry an observation.
internal interface ICombinedCacheReads
{
    string StoreName { get; }
    ValueTask<string?[]?> GenerationsAsync(string[] tags, CancellationToken token);
    ValueTask<(ReadOnlyMemory<byte>? Entry, InertiaCacheObservation? Observation)> ReadRenderAsync(
        InertiaCacheKey key, bool refresh, CancellationToken token);
}

internal interface ILimitedPropReads
{
    bool Enabled => true;
    ValueTask<FencedPropRead> ReadLimitedAsync(InertiaCacheKey[] keys, int[] limits, CancellationToken token);
}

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

    internal static long Deadline(byte[]? value) => value is null ? 0 : Deadline(value.AsSpan());

    internal static long Deadline(ReadOnlySpan<byte> value) => value.Length >= 18 ? BinaryPrimitives.ReadInt64LittleEndian(value[2..]) : 0;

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

// Optional for built-in coordinated stores: a batch of prop reads that also returns the prop invalidation fence, read in the same
// round trip. A key read as missing then needs no separate observation before its loader starts.
internal interface IInertiaFencedPropStore
{
    // Values as GetManyAsync returns them. Fence is null when it is unknown (not created yet, or the read could not include it).
    ValueTask<FencedPropRead> GetFencedAsync(InertiaCacheKey[] keys, CancellationToken cancellationToken);
}

internal readonly record struct FencedPropRead(ReadOnlyMemory<byte>?[] Values, string? Fence);

// The prop fence also logs the stripes of recent single-key removals, so a removal of another key does not reject a fill.
internal static class CacheFence
{
    public const int Stripes = 256;

    // FNV-1a over UTF-16 code units: identical on every instance and version that knows stripes.
    public static int Stripe(InertiaCacheKey key)
    {
        var hash = 2166136261;
        foreach (var character in key.Value) hash = (hash ^ character) * 16777619;
        return (int)((hash ^ (hash >> 16)) % Stripes);
    }
}

internal sealed partial class InertiaCaching
{
    private static readonly InertiaCacheObservation FailedObservation = new(default, "", null, 0);
    private static readonly TimeSpan StoreBackoff = TimeSpan.FromSeconds(2);

    // Per key slot: the fence read together with a miss, taken by the fill that follows. Another key in the slot falls back to observing.
    private readonly InertiaCacheObservation?[] _misses = new InertiaCacheObservation?[1024];
    private long _backoffUntil; // TimeProvider timestamp; zero while the store is healthy

    private IInertiaCoordinatedCacheStore Coordinated => Store as IInertiaCoordinatedCacheStore
        ?? throw new InvalidOperationException("Distributed cache coordination requires an IInertiaCoordinatedCacheStore.");

    // The fenced read when the store has one and coordination is in use.
    private IInertiaFencedPropStore? Fenced => Store is IInertiaFencedPropStore fenced
        && Store is not ICacheCoordinationValidator { SupportsCoordination: false } ? fenced : null;

    internal async ValueTask<InertiaCacheObservation?> ObserveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        if (Store is not IInertiaCoordinatedCacheStore store) return null;
        if (store is ICacheCoordinationValidator { SupportsCoordination: false }) return null;
        if (BackingOff()) return FailedObservation;
        try
        {
            var observed = await store.ObserveAsync(key, cancellationToken);
            StoreHealthy();
            return observed;
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            LogStoreFailure(ex, "observe", key);
            return FailedObservation;
        }
    }

    /// <summary>
    /// The observation a fill publishes against: the fence read together with this key's miss when there is one (observed before the
    /// loader starts, so a removal since rejects the publication), otherwise a fresh observation.
    /// </summary>
    internal ValueTask<InertiaCacheObservation?> ObserveMissAsync(InertiaCacheKey key, CancellationToken cancellationToken)
    {
        ref var slot = ref _misses[Slot(key)];
        var recorded = Volatile.Read(ref slot);
        if (recorded is not null && recorded.Key == key && Interlocked.CompareExchange(ref slot, null, recorded) == recorded) return new(recorded);
        return ObserveAsync(key, cancellationToken);
    }

    private void RecordMiss(InertiaCacheKey key, string fence) => Volatile.Write(ref _misses[Slot(key)], new InertiaCacheObservation(key, fence, null, 0));

    // After a failure, skip render-path store calls for a short window; then let one call through as a probe.
    private bool BackingOff()
    {
        var until = Volatile.Read(ref _backoffUntil);
        if (until == 0) return false;
        var now = _timeProvider.GetTimestamp();
        if (now < until) return true;
        // The probe moves the window on, so a probe that never reports back (cancelled) cannot keep the store skipped or unprobed.
        return Interlocked.CompareExchange(ref _backoffUntil, now + Backoff, until) != until;
    }

    private long Backoff => (long)(StoreBackoff.TotalSeconds * _timeProvider.TimestampFrequency);

    private void StoreHealthy()
    {
        if (Volatile.Read(ref _backoffUntil) != 0) Volatile.Write(ref _backoffUntil, 0);
    }

    private void StoreFailed() => Volatile.Write(ref _backoffUntil, Math.Max(1, _timeProvider.GetTimestamp() + Backoff));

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
