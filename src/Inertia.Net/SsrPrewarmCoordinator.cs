namespace Inertia.Net;

// Optional shared-store coordination. The coordinator owns namespace and revision.
internal interface ISsrPrewarmCoordinator
{
    ValueTask<ISsrPrewarmLease?> AcquireAsync(string mount, Uri origin, string path, CancellationToken token);
}

internal interface ISsrPrewarmLease : IAsyncDisposable
{
    // Read under the lease. A future deadline means another host already warmed the target.
    DateTimeOffset? NextAttempt { get; }
    long FreshUntil => 0;
    InertiaCacheKey? Key { set { } }

    // Atomically check lease and generation before replacing the render.
    ValueTask<bool> PublishAsync(InertiaCacheKey key, byte[] entry, TimeSpan expiration, CancellationToken token);

    ValueTask CompleteAsync(DateTimeOffset nextAttempt, CancellationToken token);
}
