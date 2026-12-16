using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Inertia.Net;

/// <summary>Host-wide diagnostics for configured anonymous SSR visits. Paths can contain private query strings.</summary>
public interface IInertiaSsrPrewarmDiagnostics
{
    /// <summary>A point-in-time snapshot. Manual visits are never tracked.</summary>
    IReadOnlyList<SsrPrewarmStatus> GetStatus();
}

/// <summary>One configured SSR URL.</summary>
public sealed class SsrPrewarmStatus
{
    internal SsrPrewarmStatus(string mount, Uri origin, string path, string result, DateTimeOffset? next, bool confirmed)
    {
        Mount = mount;
        Origin = origin;
        Path = path;
        LastResult = result;
        NextAttempt = next;
        Confirmed = confirmed;
    }

    /// <summary>Mount name, empty for the default mount.</summary>
    public string Mount { get; }

    /// <summary>Effective origin.</summary>
    public Uri Origin { get; }

    /// <summary>Exact configured URL including query.</summary>
    public string Path { get; }

    /// <summary>Most recent outcome, or pending before the initial attempt finishes.</summary>
    public string LastResult { get; }

    /// <summary>Next scheduled attempt, null while running or unscheduled.</summary>
    public DateTimeOffset? NextAttempt { get; }

    /// <summary>Whether this target has warmed successfully since startup or the last clear.</summary>
    public bool Confirmed { get; }
}

/// <summary>Optional readiness check for configured URLs. Register with AddCheck&lt;InertiaSsrPrewarmHealthCheck&gt;.</summary>
public sealed class InertiaSsrPrewarmHealthCheck(IInertiaSsrPrewarmDiagnostics diagnostics) : IHealthCheck
{
    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var targets = diagnostics.GetStatus();
        return Task.FromResult(targets.Any(t => !t.Confirmed)
            ? new HealthCheckResult(context.Registration.FailureStatus, "SSR warmup is incomplete.")
            : targets.Any(t => t.LastResult is not ("stored" or "fresh"))
                ? HealthCheckResult.Degraded("An SSR renewal did not complete.")
                : HealthCheckResult.Healthy());
    }
}
