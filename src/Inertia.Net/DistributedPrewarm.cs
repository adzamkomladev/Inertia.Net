using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>Distributed scheduling for configured SSR prewarm targets.</summary>
public static class InertiaDistributedPrewarmExtensions
{
    /// <summary>Requires a coordinated shared store and fences each scheduled visit with a finite lease (default 30 seconds).</summary>
    public static IServiceCollection AddInertiaDistributedPrewarm(this IServiceCollection services, TimeSpan? leaseDuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var lifetime = leaseDuration ?? InertiaRefreshQueue.RefreshTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        services.TryAddSingleton<ISsrPrewarmCoordinator>(sp =>
        {
            if (sp.GetRequiredService<IInertiaCacheStore>() is not IInertiaCoordinatedCacheStore store)
                throw new InvalidOperationException("AddInertiaDistributedPrewarm requires an IInertiaCoordinatedCacheStore such as Redis or PostgreSQL.");
            if (store is ICacheCoordinationValidator validator) validator.ValidateCoordination();
            return new DistributedPrewarm(store, sp.GetRequiredService<IOptionsMonitor<InertiaOptions>>(), lifetime);
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ValidateDistributedPrewarm>());
        return services;
    }

    private sealed class ValidateDistributedPrewarm : IHostedService
    {
        public ValidateDistributedPrewarm(ISsrPrewarmCoordinator coordinator) => ArgumentNullException.ThrowIfNull(coordinator);
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

internal interface ICacheCoordinationValidator
{
    bool SupportsCoordination { get; }
    void ValidateCoordination();
}

internal sealed class DistributedPrewarm(IInertiaCoordinatedCacheStore store, IOptionsMonitor<InertiaOptions> options, TimeSpan lifetime)
    : ISsrPrewarmCoordinator
{
    public async ValueTask<ISsrPrewarmLease?> AcquireAsync(string mount, Uri origin, string path, CancellationToken token)
    {
        var target = InertiaCaching.Identity(mount, options.Get(mount).Ssr.Cache.RenderRevision, origin.OriginalString, path);
        return await store.TryAcquireAsync(target, lifetime, token) is { } lease ? new Owner(store, lease) : null;
    }

    private sealed class Owner(IInertiaCoordinatedCacheStore store, InertiaCacheLease lease) : ISsrPrewarmLease
    {
        public DateTimeOffset? NextAttempt => lease.NextAttempt;
        public long FreshUntil => lease.FreshUntil;
        public InertiaCacheKey? Key { private get; set; }

        public ValueTask<bool> PublishAsync(InertiaCacheKey key, byte[] entry, TimeSpan expiration, CancellationToken token)
        {
            Key = key;
            return store.TryPublishAsync(key, entry, new(expiration, InertiaCaching.SsrTags), null, lease, token);
        }

        public async ValueTask CompleteAsync(DateTimeOffset nextAttempt, CancellationToken token)
        {
            if (Key is { } key && !await store.CompleteAsync(lease, key, nextAttempt, token))
                throw new InvalidOperationException("The prewarm claim or its stored render expired before scheduling.");
        }

        public ValueTask DisposeAsync() => store.ReleaseAsync(lease, CancellationToken.None);
    }
}
