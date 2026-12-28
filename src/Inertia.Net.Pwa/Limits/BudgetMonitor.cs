using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Inertia.Net.Pwa;

/// <summary>A point-in-time observation. Only a successful reservation authorizes a send.</summary>
public sealed class PushBudgetSnapshot
{
    internal PushBudgetSnapshot(int used, int limit, DateTimeOffset now)
    {
        Used = used;
        Limit = limit;
        ObservedAt = now;
        ResetsAt = new DateTimeOffset(now.UtcDateTime.Date.AddDays(1));
    }

    /// <summary>Attempts reserved today, including failed provider calls.</summary>
    public int Used { get; }
    /// <summary>The daily cap configured on this worker.</summary>
    public int Limit { get; }
    /// <summary>UTC time at the store when the snapshot was read.</summary>
    public DateTimeOffset ObservedAt { get; }
    /// <summary>The next UTC midnight.</summary>
    public DateTimeOffset ResetsAt { get; }
}

/// <summary>Read-only budget diagnostics for trusted application code. No HTTP endpoint is registered.</summary>
public interface IPwaBudgetMonitor
{
    /// <summary>Deployment fingerprint of the shared limits, provider and scope. Excludes local queue and concurrency settings.</summary>
    string PolicyId { get; }

    /// <summary>Read the daily counter without reserving. Returns null for a custom hook or disabled push. Store errors propagate.</summary>
    ValueTask<PushBudgetSnapshot?> ReadAsync(CancellationToken cancellationToken = default);
}

internal sealed class BudgetMonitor(InertiaPwaOptions options, IServiceProviderIsService registrations,
    SharedLimits? limits = null, PushBudget? local = null) : IPwaBudgetMonitor
{
    private readonly bool _custom = limits == null && registrations.IsService(typeof(IPushDailyBudget));
    public string PolicyId { get; } = Fingerprint(options, limits?.Identity ??
        (registrations.IsService(typeof(IPushDailyBudget)) ? "custom" : "local"));

    private static string Fingerprint(InertiaPwaOptions options, string identity)
    {
        var p = options.Push;
        var policy = string.Create(CultureInfo.InvariantCulture,
            $"v1|{identity}|{options.MaxSyncWritesPerPartitionPerMinute}|{p?.MaxAttemptsPerDay}|{p?.MaxAttemptsPerDelivery}|{p?.MaxDevicesPerEvent}|{p?.MaxEventsPerPartitionPerMinute}|{p?.MaxDeliveryLifetime.Ticks}|{p?.MaxEnrollmentWritesPerPartitionPerMinute}|{p?.MaxNewInstallationsPerPartitionPerDay}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(policy)));
    }

    public async ValueTask<PushBudgetSnapshot?> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (options.Push == null || _custom) return null;
        return limits == null ? local!.Snapshot() :
            await limits.SnapshotAsync(options.Push.MaxAttemptsPerDay, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class ValidateLimitPolicy(InertiaPwaOptions options, IPwaBudgetMonitor monitor) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(options.ExpectedLimitPolicy, monitor.PolicyId, StringComparison.Ordinal))
            throw new InvalidOperationException("The configured PWA limits do not match the deployment's expected limit policy.");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal static class LimitMetrics
{
    internal static readonly Meter Meter = new("Inertia.Net.Pwa");
    private static readonly Counter<long> Decisions = Meter.CreateCounter<long>("inertia.pwa.limits.decisions");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("inertia.pwa.limits.duration", "s");
    internal static readonly Counter<long> Retries = Meter.CreateCounter<long>("inertia.pwa.limits.retries");

    internal struct Measurement(string provider, string operation) : IDisposable
    {
        private readonly long _start = Duration.Enabled || Decisions.Enabled ? Stopwatch.GetTimestamp() : 0;
        internal string Outcome = "error";

        public readonly void Dispose()
        {
            if (_start == 0) return;
            var tags = new TagList { { "provider", provider }, { "operation", operation }, { "outcome", Outcome } };
            Decisions.Add(1, tags);
            Duration.Record(Stopwatch.GetElapsedTime(_start).TotalSeconds, tags);
        }
    }
}
