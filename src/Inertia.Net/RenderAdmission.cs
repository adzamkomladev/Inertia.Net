using System.Runtime.CompilerServices;

namespace Inertia.Net;

internal sealed partial class SsrGateway
{
    private readonly RenderAdmission? _admission;

    private bool BeginRenderFill(InertiaCacheKey key, out TaskCompletionSource<byte[]?> fill) =>
        _admission is null ? _caching.TryBeginFill(key, InertiaCaching.SsrTags, out fill) : _admission.Begin(_caching, key, out fill);
}

// Fingerprints are admission hints only. A collision may cause an extra copy or eviction, never a cache hit.
internal sealed class RenderAdmission(long budget, TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly ConditionalWeakTable<TaskCompletionSource<byte[]?>, object> _joined = new();
    private readonly long[] _slots = new long[Bytes(budget) / sizeof(long)];
    private const int LifetimeSeconds = 300;
    internal long Observations, Copies, SecondVisits, ThirdVisits, Evictions;
    internal int FilterBytes => _slots.Length * sizeof(long);

    internal static int Bytes(long budget) => (int)Math.Min(8192, budget / 1024) * sizeof(long);

    internal bool Begin(InertiaCaching caching, InertiaCacheKey key, out TaskCompletionSource<byte[]?> fill)
    {
        lock (_gate)
        {
            if (caching.TryBeginFill(key, InertiaCaching.SsrTags, out fill)) return true;
            _joined.GetOrCreateValue(fill);
            return false;
        }
    }

    internal bool Admit(InertiaCaching caching, InertiaCacheKey key, TaskCompletionSource<byte[]?> fill)
    {
        lock (_gate)
        {
            Observations++;
            if (_slots.Length == 0 || _joined.TryGetValue(fill, out _) || Touch(key, hit: false))
            {
                Copies++;
                return true;
            }
            // No waiter can attach between the joined check and removing this exact claim.
            caching.EndFill(key, fill);
            return false;
        }
    }

    internal void Hit(InertiaCacheKey key)
    {
        if (_slots.Length == 0) return;
        // Most hits are not the first hit after a second miss: test the slot before taking the lock that misses contend on.
        var hash = Hash(key);
        if (!IsRepeat(Volatile.Read(ref _slots[hash % _slots.Length]), hash, Now())) return;
        lock (_gate)
        {
            if (Touch(key, hit: true)) ThirdVisits++;
        }
    }

    private static uint Hash(InertiaCacheKey key) => (uint)StringComparer.Ordinal.GetHashCode(key.Value);

    private uint Now() => (uint)time.GetUtcNow().ToUnixTimeSeconds();

    private static bool IsRepeat(long slot, uint hash, uint now) =>
        slot != 0 && unchecked(now - (uint)slot) < LifetimeSeconds && (uint)(slot >> 32) == hash;

    private bool Touch(InertiaCacheKey key, bool hit)
    {
        var hash = Hash(key);
        ref var slot = ref _slots[hash % _slots.Length];
        var now = Now();
        var repeat = IsRepeat(slot, hash, now);
        if (hit)
        {
            if (repeat) Volatile.Write(ref slot, 0);
            return repeat;
        }
        if (repeat) SecondVisits++;
        else if (slot != 0) Evictions++;
        Volatile.Write(ref slot, ((long)hash << 32) | now);
        return repeat;
    }
}
