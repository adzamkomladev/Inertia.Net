using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>Rejects invalid <see cref="InertiaOptions"/> at startup (<c>ValidateOnStart</c>), naming every invalid setting.</summary>
internal sealed class InertiaOptionsValidator : IValidateOptions<InertiaOptions>
{
    public ValidateOptionsResult Validate(string? name, InertiaOptions options)
    {
        List<string>? failures = null;
        Check(options.Pagination.DefaultPerPage >= 1 && options.Pagination.DefaultPerPage <= options.Pagination.MaxPerPage, "Pagination requires 1 <= DefaultPerPage <= MaxPerPage.");
        Check(options.Pagination.MaxPerPage < int.MaxValue, "Pagination.MaxPerPage must be less than Int32.MaxValue to allow over-fetching.");
        Check(options.Pagination.MaxPage is null or > 0, "Pagination.MaxPage must be positive.");
        Check(options.PageSizeBudgetBytes is null or > 0, "PageSizeBudgetBytes must be positive.");
        Check(options.Props.MaxConcurrency > 0, "Props.MaxConcurrency must be positive.");
        Check(options.Props.ChangedRowsMaxBytes > 0, "Props.ChangedRowsMaxBytes must be positive.");
        Check(options.Props.CacheMaxBytes is null or > 0, "Props.CacheMaxBytes must be positive.");
        Check(options.Props.CacheMaxEntries is null or > 0, "Props.CacheMaxEntries must be positive.");
        Check(options.Props.CacheMaxBytes.HasValue || (options.Props.CacheMaxEntries is null && !options.Props.CacheAccountForOverhead),
            "Private prop cache sizing requires Props.CacheMaxBytes.");
        Check(options.Ssr.Cache.MaxEntries is null or > 0, "Ssr.Cache.MaxEntries must be positive.");
        Check(!string.IsNullOrEmpty(options.Head.PropName), "Head.PropName must not be empty.");
        Check(options.Head.TitleTemplate is null || options.Head.TitleTemplate.Contains("{0}", StringComparison.Ordinal), "Head.TitleTemplate must contain {0}.");
        Check(options.Vite.PrefetchConcurrency > 0, "Vite.PrefetchConcurrency must be positive.");
        Check(options.Vite.PrefetchMaxFiles >= 0, "Vite.PrefetchMaxFiles must be non-negative.");
        Check(options.Pages.Extensions.All(e => e is ['.', _, ..]), "Pages.Extensions entries must start with '.', e.g. \".tsx\".");
        Check(!string.IsNullOrWhiteSpace(options.State.PreviousUrlCookieName), "State.PreviousUrlCookieName must not be empty.");
        Check(!string.Equals(options.State.PreviousUrlCookieName, options.State.CookieName, StringComparison.Ordinal),
            "State.PreviousUrlCookieName must differ from State.CookieName.");
        // Guarded: GroupBy over the (string, Type) tuples is compiled at startup even for an empty list.
        if (options.TypeScript.Pages.Count > 1)
        {
            foreach (var duplicate in options.TypeScript.Pages.GroupBy(p => p.Component, StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                Check(false, $"TypeScript page '{duplicate.Key}' is registered with more than one type: {string.Join(", ", duplicate.Select(p => p.Props.FullName))}.");
            }
        }

        var ssr = options.Ssr;
        Check(IsDeadline(ssr.Timeout, allowZero: false), "Ssr.Timeout must be positive and supported by CancellationTokenSource, or Timeout.InfiniteTimeSpan.");
        Check(ssr.ConnectTimeout == Timeout.InfiniteTimeSpan || (ssr.ConnectTimeout > TimeSpan.Zero && ssr.ConnectTimeout.TotalMilliseconds <= int.MaxValue),
            "Ssr.ConnectTimeout must be positive and supported by SocketsHttpHandler, or Timeout.InfiniteTimeSpan.");
        Check(ssr.MaxResponseBytes > 0, "Ssr.MaxResponseBytes must be positive.");
        Check(ssr.MaxPageBytes > 0, "Ssr.MaxPageBytes must be positive.");
        Check(ssr.Cache.Duration >= TimeSpan.Zero, "Ssr.Cache.Duration must not be negative.");
        Check(ssr.Cache.StaleFor >= TimeSpan.Zero, "Ssr.Cache.StaleFor must not be negative.");
        Check(ssr.Cache.MaxBytes > 0, "Ssr.Cache.MaxBytes must be positive.");
        Check(ssr.Cache.RefreshAhead >= TimeSpan.Zero, "Ssr.Cache.RefreshAhead must not be negative.");
        Check(ssr.Cache.RefreshJitter >= TimeSpan.Zero, "Ssr.Cache.RefreshJitter must not be negative.");
        Check(ssr.Cache.PrewarmConcurrency > 0, "Ssr.Cache.PrewarmConcurrency must be positive.");
        Check(ssr.Cache.PrewarmOrigin is null or { IsAbsoluteUri: true, Scheme: "http" or "https", UserInfo: "", PathAndQuery: "/", Fragment: "" },
            "Ssr.Cache.PrewarmOrigin must be an HTTP or HTTPS origin without credentials, path, query or fragment.");
        Check(ssr.Cache.RefreshMaxPendingBytes is null or > 0, "Ssr.Cache.RefreshMaxPendingBytes must be positive or null.");
        foreach (var path in ssr.Cache.PrewarmPaths)
        {
            Check(SsrPrewarmer.IsPath(path), "Ssr.Cache.PrewarmPaths entries must be app-relative paths with an optional query and no fragment.");
        }
        Check(SsrHttp.IsSupported || ssr.Mode == SsrMode.Disabled || ssr.EngineFactory is not null,
            "SSR over HTTP is turned off (<InertiaSsrHttp>false</InertiaSsrHttp>): render with an embedded engine (UseQuickJs, UseV8) or turn SSR off.");
        foreach (var url in ssr.Urls)
        {
            Check(Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
                "Ssr.Urls entries must be absolute http or https URLs.");
            if (ssr.StrictConfiguration && uri is not null)
                Check((uri.IsLoopback || uri.Scheme == Uri.UriSchemeHttps) && uri.UserInfo.Length == 0
                    && uri.Query.Length == 0 && uri.Fragment.Length == 0,
                    "Ssr.Urls requires HTTPS outside loopback and no credentials, query or fragment in strict mode.");
        }

        foreach (var path in ssr.ExcludePaths)
        {
            Check(path is ['/', ..], "Ssr.ExcludePaths entries must start with '/'.");
        }

        Check(ssr.WorkerWarmupPath is null || SsrPrewarmer.IsPath(ssr.WorkerWarmupPath), "Ssr.WorkerWarmupPath must be an app-relative path with an optional query and no fragment.");
        Check(ssr.WorkerWarmupTimeout > TimeSpan.Zero && IsDeadline(ssr.WorkerWarmupTimeout, allowZero: false), "Ssr.WorkerWarmupTimeout must be a positive finite deadline.");
        if (ssr.ExperimentalAdaptivePool is { } pool)
        {
            Check(ssr.EngineFactory is not null, "Ssr.ExperimentalAdaptivePool requires an embedded engine.");
            Check(pool.MinWorkers >= 1 && pool.MinWorkers <= pool.MaxWorkers && pool.MaxWorkers <= 64,
                "Ssr.ExperimentalAdaptivePool requires 1 <= MinWorkers <= MaxWorkers <= 64.");
            Check(ssr.Concurrency.MaxActive == 0 || pool.MinWorkers <= ssr.Concurrency.MaxActive,
                "Ssr.ExperimentalAdaptivePool.MinWorkers must not exceed MaxActive.");
            Check(pool.IdleTimeout > TimeSpan.Zero && pool.Cooldown > TimeSpan.Zero,
                "Ssr.ExperimentalAdaptivePool.IdleTimeout and Cooldown must be positive.");
        }
        Check(ssr.Concurrency.MaxActive >= 0, "Ssr.Concurrency.MaxActive must be 0 (unlimited) or positive.");
        Check(ssr.Concurrency.MaxQueued >= 0, "Ssr.Concurrency.MaxQueued must not be negative.");
        Check(IsDeadline(ssr.Concurrency.QueueTimeout, allowZero: true),
            "Ssr.Concurrency.QueueTimeout must be nonnegative and supported by CancellationTokenSource, or Timeout.InfiniteTimeSpan.");
        Check(ssr.CircuitBreaker.FailureThreshold >= 1, "Ssr.CircuitBreaker.FailureThreshold must be at least 1.");
        Check(ssr.CircuitBreaker.BreakDuration > TimeSpan.Zero, "Ssr.CircuitBreaker.BreakDuration must be positive.");
        if (ssr.EngineMethod is { } engine)
        {
            Check(ssr.NodeProcess is null, $"Ssr.{engine}() renders in the app's process: remove Ssr.UseNodeProcess().");
            Check(ssr.Urls.Count == 0, $"Ssr.Urls is not used with Ssr.{engine}(): it renders in the app's process.");
        }

        if (ssr.NodeProcess is { } node)
        {
            if (ssr.StrictConfiguration)
            {
                Check(Path.IsPathFullyQualified(node.Executable ?? ""), "Ssr.NodeProcess.Executable must be absolute in strict mode.");
                Check(!node.InheritEnvironment, "Ssr.NodeProcess.InheritEnvironment must be false in strict mode.");
                Check(!node.AllowNetworkExposure, "Ssr.NodeProcess.AllowNetworkExposure must be false in strict mode.");
                Check(node.ReadyOutput is not null, "Ssr.NodeProcess.ReadyOutput is required in strict mode.");
            }
            Check(ssr.Urls.Count == 0, "Ssr.Urls is not used with Ssr.UseNodeProcess(): the managed instances listen on NodeProcess.BasePort and up.");
            Check(!string.IsNullOrWhiteSpace(node.Executable), "Ssr.NodeProcess.Executable must be set.");
            Check(node.Instances is >= 1 and <= 64, "Ssr.NodeProcess.Instances must be between 1 and 64.");
            Check(node.BasePort >= 1 && node.BasePort + Math.Max(node.Instances, 1) - 1 <= 65535,
                "Ssr.NodeProcess.BasePort must be a port such that every instance's port (BasePort + i) is at most 65535.");
            Check(IsDeadline(node.StartupTimeout, allowZero: false), "Ssr.NodeProcess.StartupTimeout must be positive and supported by CancellationTokenSource.");
            Check(node.LivenessInterval > TimeSpan.Zero && node.LivenessInterval.TotalMilliseconds <= uint.MaxValue - 1, "Ssr.NodeProcess.LivenessInterval must be positive.");
            Check(node.LivenessFailureThreshold >= 1, "Ssr.NodeProcess.LivenessFailureThreshold must be at least 1.");
            Check(node.ReadyOutput is null || (!string.IsNullOrWhiteSpace(node.ReadyOutput) && node.ReadyOutput.AsSpan().IndexOfAny('\r', '\n') < 0),
                "Ssr.NodeProcess.ReadyOutput must be the single line the SSR server prints once it listens, or null to trust any answer on /health.");
        }

        return failures is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);

        void Check(bool valid, string failure)
        {
            if (!valid)
            {
                (failures ??= []).Add(failure);
            }
        }
    }

    private static bool IsDeadline(TimeSpan value, bool allowZero) => value == Timeout.InfiniteTimeSpan
        || ((allowZero ? value >= TimeSpan.Zero : value > TimeSpan.Zero) && value.TotalMilliseconds <= uint.MaxValue - 1);
}
