using System.Threading.RateLimiting;

namespace Inertia.Net.Pwa;

// One budget per app, shared by every scoped sender. Never hold the gate during I/O.
internal sealed class PushBudget(PushOptions options, TimeProvider? clock = null) : IDisposable
{
    private sealed class DeliveryEvent(DateTimeOffset started, DateTimeOffset deadline)
    {
        internal DateTimeOffset Started { get; } = started;
        internal DateTimeOffset Deadline { get; } = deadline;
        internal Dictionary<(string Partition, Guid Installation), int> Attempts { get; } = [];
    }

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

    private PushResult? DailyLimit(DateTimeOffset now) =>
        _used >= options.MaxAttemptsPerDay && now < _reset ? new(429, _reset - now) { Limit = PushLimit.DailyAttempts } : null;

    internal PushResult? Reserve(PushBinding binding, Guid eventId, ref DateTimeOffset expires, out DateTimeOffset now)
    {
        lock (_gate)
        {
            now = Clock.GetUtcNow();
            if (now >= _reset) StartDay(now);
            _events.TryGetValue(eventId, out var delivery);
            var deadline = delivery?.Deadline ?? now + options.MaxDeliveryLifetime;
            if (deadline < expires) expires = deadline;
            if (expires - now < TimeSpan.FromSeconds(1)) return new(408) { Limit = PushLimit.Expired };

            var device = (binding.Partition, binding.Installation);
            var attempts = delivery?.Attempts.GetValueOrDefault(device) ?? 0;
            if (attempts >= options.MaxAttemptsPerDelivery) return new(429) { Limit = PushLimit.DeliveryAttempts };
            if (attempts == 0 && delivery?.Attempts.Count >= options.MaxDevicesPerEvent)
                return new(429) { Limit = PushLimit.DevicesPerEvent };
            if (DailyLimit(now) is { } refusal) return refusal;

            // Adding a device or retrying the same event costs an attempt, but no new event.
            if (delivery == null || attempts == 0 && !delivery.Attempts.Keys.Any(d => d.Partition == binding.Partition))
            {
                if (!_recent.TryGetValue(binding.Partition, out var recent)) _recent[binding.Partition] = recent = new();
                Trim(recent, now);
                if (recent.Count >= options.MaxEventsPerPartitionPerMinute)
                    return new(429, recent.Peek().AddMinutes(1) - now) { Limit = PushLimit.EventRate };
                recent.Enqueue(now);
            }
            if (delivery == null) _events[eventId] = delivery = new(now, expires);
            delivery.Attempts[device] = attempts + 1;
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
            Trim(recent, now);
            if (recent.Count == 0) _recent.Remove(partition);
        }
    }

    private static void Trim(Queue<DateTimeOffset> recent, DateTimeOffset now)
    {
        while (recent.TryPeek(out var oldest) && oldest <= now.AddMinutes(-1)) recent.Dequeue();
    }
}
