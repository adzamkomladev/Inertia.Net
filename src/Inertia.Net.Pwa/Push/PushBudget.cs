using System.Threading.RateLimiting;

namespace Inertia.Net.Pwa;

// One budget per app, shared by every scoped sender. Never hold the gate during I/O.
internal sealed class PushBudget(PushOptions options, TimeProvider? clock = null) : IDisposable
{
    internal ConcurrencyLimiter Sends { get; } = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = options.MaxConcurrentSends,
        QueueLimit = options.MaxQueuedSends,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
    });

    public void Dispose() => Sends.Dispose();

    internal TimeProvider Clock { get; } = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, DeliveryEvent> _events = [];
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);
    private DateTimeOffset _reset;
    private int _used;

    // Avoid a store lookup on every job after exhaustion. Reserve rechecks under the same lock.
    internal PushResult? CheckDailyLimit()
    {
        lock (_gate)
        {
            return _used < options.MaxAttemptsPerDay ? null : DailyLimit(Clock.GetUtcNow());
        }
    }

    internal PushBudgetSnapshot Snapshot()
    {
        lock (_gate)
        {
            var now = Clock.GetUtcNow();
            return new(now >= _reset ? 0 : _used, options.MaxAttemptsPerDay, now);
        }
    }

    internal void MarkExhausted(DateTimeOffset now)
    {
        lock (_gate)
        {
            var reset = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1));
            if (reset < _reset) return;
            _reset = reset;
            _used = options.MaxAttemptsPerDay;
        }
    }

    private PushResult? DailyLimit(DateTimeOffset now) =>
        _used >= options.MaxAttemptsPerDay && now < _reset ? new(429, _reset - now) { Limit = PushLimit.DailyAttempts } : null;

    internal PushResult? Reserve(PushBinding binding, Guid eventId, ref DateTimeOffset expires, out DateTimeOffset now)
    {
        lock (_gate)
        {
            now = Clock.GetUtcNow();
            if (now >= _reset) StartDay(now);
            if (DailyLimit(now) is { } refusal) return refusal;
            var delivery = _events.GetValueOrDefault(eventId) ?? new DeliveryEvent();
            var recent = _recent.GetValueOrDefault(binding.Partition) ?? new Queue<DateTimeOffset>();
            if (delivery.Reserve(options, binding.Partition, binding.Installation, recent, now, ref expires) is { } blocked)
                return blocked;
            _events[eventId] = delivery;
            _recent[binding.Partition] = recent;
            _used++;
            return null;
        }
    }

    private void StartDay(DateTimeOffset now)
    {
        _reset = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1));
        _used = 0;
        // Keep at most two days of admitted events, including retries spanning midnight.
        foreach (var (id, delivery) in _events)
            if (delivery.Started <= now.AddDays(-1)) _events.Remove(id);
        foreach (var (partition, recent) in _recent)
        {
            DeliveryEvent.Trim(recent, now);
            if (recent.Count == 0) _recent.Remove(partition);
        }
    }
}

// The same decision runs under the local lock or in a shared store transaction.
// Retain the deadline after expiry so retrying with a later expiry cannot revive an event.
internal sealed class DeliveryEvent
{
    public DateTimeOffset Started { get; set; }
    public DateTimeOffset Deadline { get; set; }
    public Dictionary<string, Dictionary<Guid, int>> Attempts { get; init; } = new(StringComparer.Ordinal);

    internal PushResult? Reserve(PushOptions options, string partition, Guid installation, Queue<DateTimeOffset> recent,
        DateTimeOffset now, ref DateTimeOffset expires)
    {
        if (Attempts.Count == 0)
        {
            Started = now;
            Deadline = now + options.MaxDeliveryLifetime;
            if (expires < Deadline) Deadline = expires;
        }
        if (Deadline < expires) expires = Deadline;
        if (expires - now < TimeSpan.FromSeconds(1)) return new(408) { Limit = PushLimit.Expired };

        Attempts.TryGetValue(partition, out var devices);
        var attempts = devices?.GetValueOrDefault(installation) ?? 0;
        if (attempts >= options.MaxAttemptsPerDelivery) return new(429) { Limit = PushLimit.DeliveryAttempts };
        if (attempts == 0 && Attempts.Values.Sum(static group => group.Count) >= options.MaxDevicesPerEvent)
            return new(429) { Limit = PushLimit.DevicesPerEvent };

        if (devices == null)
        {
            Trim(recent, now);
            if (recent.Count >= options.MaxEventsPerPartitionPerMinute)
                return new(429, recent.Peek().AddMinutes(1) - now) { Limit = PushLimit.EventRate };
            recent.Enqueue(now);
            Attempts[partition] = devices = [];
        }
        devices[installation] = attempts + 1;
        return null;
    }

    internal static void Trim(Queue<DateTimeOffset> recent, DateTimeOffset now)
    {
        while (recent.TryPeek(out var oldest) && oldest <= now.AddMinutes(-1)) recent.Dequeue();
    }
}
