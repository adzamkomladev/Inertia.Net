using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Live.SignalR;

/// <summary>
/// This instance's SignalR transport: delivers live messages to the members of the channel's group (<c>"{type}:{name}"</c>), and after
/// a backplane gap aborts every connection, spread over <see cref="ResyncSpread"/>, so each client reconnects, rejoins its channels and
/// reloads its live props without all of them arriving at once.
/// </summary>
internal sealed partial class SignalRLiveTransport : IInertiaLiveLocalTransport
{
    private readonly IHubContext<InertiaLiveHub> _hub;
    private readonly SignalRLiveConnections _connections;
    private readonly TimeProvider _clock;

    public SignalRLiveTransport(IHubContext<InertiaLiveHub> hub, SignalRLiveConnections connections, IServiceProvider services,
        IOptions<InertiaLiveSignalROptions> options, ILogger<SignalRLiveTransport> logger)
    {
        _hub = hub;
        _connections = connections;
        _clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        // Groups are local to the instance with the default lifetime manager; SignalR's own backplane (Redis, Azure SignalR) would
        // deliver every backplane message a second time.
        if (services.GetService<IInertiaLiveBackplane>() is not null
            && services.GetService<HubLifetimeManager<InertiaLiveHub>>() is { } manager
            && manager.GetType() != typeof(DefaultHubLifetimeManager<InertiaLiveHub>))
        {
            if (!options.Value.AllowExternalHubLifetimeManager)
            {
                throw new InvalidOperationException(
                    $"Both an Inertia.Net live backplane and SignalR's own scale-out ({manager.GetType().Name}) are registered, so every live event would arrive twice. Remove one: drop AddStackExchangeRedis()/AddAzureSignalR() for InertiaLiveHub, or the Inertia backplane. Set InertiaLiveSignalROptions.AllowExternalHubLifetimeManager to run both deliberately.");
            }

            LogExternalManager(logger, manager.GetType().Name);
        }
    }

    public ValueTask DeliverAsync(LiveMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var key = message.Channel.Key;
        var clients = message.ExceptSocketId is { } except ? _hub.Clients.GroupExcept(key, [except]) : _hub.Clients.Group(key);
        // Not awaited: one connection that stopped reading would hold every later event, for every client on this instance, until
        // SignalR's client timeout aborts it. Each connection still gets its events in order (its writes queue behind each other).
        var send = clients.SendAsync(InertiaLiveHub.ClientMethod, key, message.Payload, CancellationToken.None);
        if (send.IsCompleted) return new ValueTask(send);
        _ = send.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return default;
    }

    public ValueTask ResyncAsync(CancellationToken cancellationToken = default)
    {
        // The client reconnects at once and then reloads its live props: abort over a spread, like the SSE transport's retry delays,
        // so the reloads after a backplane failover do not arrive together.
        foreach (var connection in _connections.All) _ = AbortLaterAsync(connection, TimeSpan.FromMilliseconds(Random.Shared.Next(0, (int)ResyncSpread.TotalMilliseconds)));
        return default;
    }

    internal static readonly TimeSpan ResyncSpread = TimeSpan.FromSeconds(10);

    private async Task AbortLaterAsync(HubCallerContext connection, TimeSpan delay)
    {
        await Task.Delay(delay, _clock, connection.ConnectionAborted).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        connection.Abort();
    }

    [LoggerMessage(1, LogLevel.Warning, "InertiaLiveHub uses {Manager} beside an Inertia.Net live backplane: live events can arrive twice (AllowExternalHubLifetimeManager is set).")]
    private static partial void LogExternalManager(ILogger logger, string manager);
}

/// <summary>The hub connections open on this instance, so a backplane gap can abort them.</summary>
internal sealed class SignalRLiveConnections
{
    private readonly ConcurrentDictionary<string, HubCallerContext> _connections = new(StringComparer.Ordinal);

    public ICollection<HubCallerContext> All => _connections.Values;

    public void Add(HubCallerContext context) => _connections[context.ConnectionId] = context;

    public void Remove(HubCallerContext context) => _connections.TryRemove(context.ConnectionId, out _);
}
