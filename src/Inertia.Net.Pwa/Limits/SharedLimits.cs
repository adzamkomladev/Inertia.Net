using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Pwa;

// One store operation reads a consistent snapshot, runs the decision and commits all changes
// before returning. A store can replay the decision on contention. Never do I/O inside it.
internal sealed class LimitBatch(long milliseconds, string?[] values)
{
    internal DateTimeOffset Now { get; } = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
    internal string?[] Values => values;
    internal int DailyLimit { get; set; }
    internal Dictionary<int, (string Data, long Expires)> Changes { get; } = [];

    internal void Set(int index, string data, DateTimeOffset expires) =>
        Changes[index] = (data, expires.ToUnixTimeMilliseconds());
}

internal sealed record WriteWindow(int Used, DateTimeOffset Reset);

/// <summary>Checks store visibility between trusted workers without spending a write or delivery permit.</summary>
public interface IPwaLimitStoreProbe
{
    /// <summary>Replace this scope's single probe marker. Share the returned ID with other workers within ten minutes.</summary>
    ValueTask<Guid> MarkAsync(CancellationToken cancellationToken = default);

    /// <summary>Check the current, unexpired marker. A store failure propagates to the caller.</summary>
    ValueTask<bool> MatchesAsync(Guid marker, CancellationToken cancellationToken = default);
}

internal abstract class SharedLimits(string scope, string provider) : IPushDailyBudget, IPwaLimitStoreProbe
{
    // One Redis Cluster slot per application. Keep raw partitions out of keys and payloads.
    private readonly string _prefix = "inertia:pwa:{" + Hash(scope) + "}:v1:";
    internal string Identity { get; } = provider + "|" + Hash(scope);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static IServiceCollection Register(IServiceCollection services, string scope, Func<IServiceProvider, SharedLimits> create)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        if (services.Any(s => s.ServiceType == typeof(IPushDailyBudget) && !s.IsKeyedService))
            throw new InvalidOperationException("Configure only one shared PWA limit store or IPushDailyBudget.");
        services.AddSingleton(create);
        services.AddSingleton<IPwaLimitStoreProbe>(sp => sp.GetRequiredService<SharedLimits>());
        return services.AddSingleton<IPushDailyBudget>(sp => sp.GetRequiredService<SharedLimits>());
    }

    protected abstract ValueTask<T> UpdateAsync<T>(string[] keys, Func<LimitBatch, T> decide, CancellationToken token);

    public ValueTask<Guid> MarkAsync(CancellationToken cancellationToken = default) =>
        MarkAsync(_prefix + "probe", Guid.NewGuid(), cancellationToken);

    protected virtual ValueTask<Guid> MarkAsync(string key, Guid marker, CancellationToken cancellationToken) =>
        UpdateAsync([key], batch =>
        {
            batch.Set(0, marker.ToString("N"), batch.Now.AddMinutes(10));
            return marker;
        }, cancellationToken);

    public ValueTask<bool> MatchesAsync(Guid marker, CancellationToken cancellationToken = default) =>
        UpdateAsync([_prefix + "probe"], batch => batch.Values[0] == marker.ToString("N"), cancellationToken);

    internal ValueTask<PushBudgetSnapshot> SnapshotAsync(int limit, CancellationToken token) =>
        UpdateAsync<PushBudgetSnapshot>([_prefix + "day"], batch => new(
            batch.Values[0] is { } data ? int.Parse(data, NumberStyles.None, CultureInfo.InvariantCulture) : 0,
            limit, batch.Now), token);

    public ValueTask<bool> TryReserveAsync(DateOnly utcDay, int maxAttempts, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        return UpdateAsync([_prefix + "day"], batch => ReserveDay(batch, utcDay, maxAttempts, out _), cancellationToken);
    }

    internal async ValueTask<TimeSpan> ReserveWriteAsync(string partition, WriteKind kind, int limit, TimeSpan window,
        CancellationToken token)
    {
        var measurement = new LimitMetrics.Measurement(provider, kind.ToString());
        try
        {
            var delay = await WriteAsync(_prefix + "write:" + kind + ":" + Hash(partition), limit, window, token).ConfigureAwait(false);
            measurement.Outcome = delay > TimeSpan.Zero ? "denied" : "allowed";
            return delay;
        }
        catch (OperationCanceledException) { measurement.Outcome = "cancelled"; throw; }
        finally { measurement.Dispose(); }
    }

    protected virtual ValueTask<TimeSpan> WriteAsync(string key, int limit, TimeSpan window, CancellationToken token) =>
        UpdateAsync([key], batch =>
        {
            var json = PwaJson.Default.WriteWindow;
            var counter = batch.Values[0] is { } data ? JsonSerializer.Deserialize(data, json)! : new WriteWindow(0, batch.Now + window);
            if (counter.Used >= limit) return counter.Reset - batch.Now;
            batch.Set(0, JsonSerializer.Serialize(counter with { Used = counter.Used + 1 }, json), counter.Reset);
            return TimeSpan.Zero;
        }, token);

    internal readonly record struct Reservation(PushResult? Refusal, DateTimeOffset Expires, bool Exhausted = false);

    internal async ValueTask<Reservation> ReserveDeliveryAsync(PushOptions options, PushBinding binding, Guid eventId,
        DateTimeOffset expires, DateOnly day, CancellationToken token)
    {
        var measurement = new LimitMetrics.Measurement(provider, "delivery");
        try
        {
            var result = await ReserveAsync(options, binding, eventId, expires, day, token).ConfigureAwait(false);
            measurement.Outcome = result.Refusal == null ? "allowed" : "denied";
            return result;
        }
        catch (OperationCanceledException) { measurement.Outcome = "cancelled"; throw; }
        finally { measurement.Dispose(); }
    }

    private ValueTask<Reservation> ReserveAsync(PushOptions options, PushBinding binding, Guid eventId,
        DateTimeOffset expires, DateOnly day, CancellationToken token)
    {
        var owner = Hash(binding.Partition);
        return UpdateAsync<Reservation>([_prefix + "day", _prefix + "event:" + eventId.ToString("N"), _prefix + "rate:" + owner], batch =>
        {
            var json = PwaJson.Default;
            var delivery = batch.Values[1] is { } data ? JsonSerializer.Deserialize(data, json.DeliveryEvent)! : new DeliveryEvent();
            var recent = batch.Values[2] is { } rate ? JsonSerializer.Deserialize(rate, json.RecentEvents)! : new Queue<DateTimeOffset>();
            var newEvent = !delivery.Attempts.ContainsKey(owner);
            var deadline = expires;
            if (delivery.Reserve(options, owner, binding.Installation, recent, batch.Now, ref deadline) is { } refusal)
                return new(refusal, deadline);
            if (!ReserveDay(batch, day, options.MaxAttemptsPerDay, out var exhausted))
            {
                var retry = exhausted ? batch.Now.UtcDateTime.Date.AddDays(1) - batch.Now.UtcDateTime : TimeSpan.FromSeconds(1);
                return new(new PushResult(429, retry) { Limit = PushLimit.DailyAttempts }, deadline, exhausted);
            }

            batch.Set(1, JsonSerializer.Serialize(delivery, json.DeliveryEvent), delivery.Started.UtcDateTime.Date.AddDays(2));
            if (newEvent) batch.Set(2, JsonSerializer.Serialize(recent, json.RecentEvents), batch.Now.AddMinutes(1));
            return new(null, deadline, exhausted);
        }, token);
    }

    private static bool ReserveDay(LimitBatch batch, DateOnly day, int maxAttempts, out bool exhausted)
    {
        exhausted = false;
        if (day != DateOnly.FromDateTime(batch.Now.UtcDateTime)) return false;
        var count = batch.Values[0] is { } data ? int.Parse(data, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
        exhausted = count >= maxAttempts - 1;
        if (count >= maxAttempts) return false;
        batch.DailyLimit = maxAttempts;
        batch.Set(0, (count + 1).ToString(CultureInfo.InvariantCulture), batch.Now.UtcDateTime.Date.AddDays(1));
        return true;
    }
}
