using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Live.SignalR;

/// <summary>
/// The hub the client transport connects to. A client joins a channel with <c>Subscribe(type, name)</c> and receives every event on it
/// as <c>inertia(channelKey, payload)</c>. Map it with <c>app.MapInertiaLiveHub()</c>.
/// </summary>
public sealed partial class InertiaLiveHub([FromKeyedServices(InertiaLiveSignalRExtensions.HubPolicy)] ILiveChannelAuthorizer authorizer, IOptions<InertiaLiveSignalROptions> options, ILogger<InertiaLiveHub> logger) : Hub
{
    private static readonly object SubscriptionsKey = new();
    internal static readonly object DisconnectsKey = new();

    /// <inheritdoc />
    public override Task OnConnectedAsync()
    {
        // Tracked so a backplane gap can abort this instance's connections (the hub's constructor is public API, so not injected there).
        // Disconnect can run after the last poll's request scope has been disposed. Keep only the singleton.
        var http = Context.GetHttpContext();
        var connections = http?.RequestServices.GetService<SignalRLiveConnections>();
        var limits = options.Value;
        if (connections is null ? limits.MaxConnections.HasValue || limits.MaxConnectionsPerClient.HasValue : !connections.Add(Context, limits))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        var subscriptions = GetSubscriptions();
        subscriptions.Connections = connections;
        try
        {
            if (Context.UserIdentifier is not null && http?.Items[DisconnectsKey] is int disconnects && disconnects != connections?.Disconnects)
            {
                connections?.Remove(Context);
                Context.Abort();
                return Task.CompletedTask;
            }

            // Past its lifetime the connection is aborted, so the client's reconnect authorizes its channels again.
            if (limits.MaxConnectionLifetime is { } lifetime)
            {
                var clock = http?.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
                subscriptions.Lifetime = clock.CreateTimer(static state => ((HubCallerContext)state!).Abort(), Context, lifetime, Timeout.InfiniteTimeSpan);
            }

            return Task.CompletedTask;
        }
        catch
        {
            connections?.Remove(Context);
            throw;
        }
    }

    /// <inheritdoc />
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        var subscriptions = GetSubscriptions();
        subscriptions.Lifetime?.Dispose();
        subscriptions.Connections?.Remove(Context);
        return Task.CompletedTask;
    }

    /// <summary>The client method every event is sent to, with the channel key and the payload.</summary>
    public const string ClientMethod = "inertia";

    /// <summary>Joins the channel when the connection may receive it.</summary>
    /// <param name="type">The channel type: <c>public</c>, <c>private</c>, <c>presence</c> or <c>encrypted-private</c>.</param>
    /// <param name="name">The channel name.</param>
    /// <returns>False when the channel is unknown, refused or exceeds the configured channel name or subscription limit; the client logs a warning.</returns>
    public async Task<bool> Subscribe(string type, string name)
    {
        var limits = options.Value;
        if (name?.Length > limits.MaxChannelNameLength)
        {
            LogNameLimit(logger, limits.MaxChannelNameLength, Context.ConnectionId);
            return false;
        }

        if (!TryGetChannel(type, name, out var channel))
        {
            LogInvalid(logger, type, name, Context.ConnectionId);
            return false;
        }

        var key = channel.Key;
        var subscriptions = GetSubscriptions();
        await subscriptions.Gate.WaitAsync(Context.ConnectionAborted);
        try
        {
            var subscribed = subscriptions.Channels.Contains(key);
            if (!subscribed && subscriptions.Channels.Count >= limits.MaxSubscriptionsPerConnection)
            {
                LogSubscriptionLimit(logger, limits.MaxSubscriptionsPerConnection, Context.ConnectionId);
                return false;
            }

            if (channel.Type != LiveChannelType.Public || limits.AuthorizePublicChannels)
            {
                if (!await authorizer.AuthorizeAsync(Context, channel, Context.ConnectionAborted))
                {
                    if (subscribed) await RevokeAsync(subscriptions, key);
                    LogRefused(logger, key, Context.ConnectionId);
                    return false;
                }
            }

            if (subscribed) return true;
            await Groups.AddToGroupAsync(Context.ConnectionId, key, Context.ConnectionAborted);
            subscriptions.Channels.Add(key);
            subscriptions.Connections?.Join(Context, key);
            return true;
        }
        finally
        {
            subscriptions.Gate.Release();
        }
    }

    private async Task RevokeAsync(Subscriptions subscriptions, string key)
    {
        try
        {
            subscriptions.Connections?.Leave(Context, key);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, key, Context.ConnectionAborted);
            subscriptions.Channels.Remove(key);
        }
        catch
        {
            // A failed removal must not leave the connection receiving private events.
            Context.Abort();
            throw;
        }
    }

#if NET11_0_OR_GREATER
    /// <summary>Asks again for every channel after the connection's sign-in was refreshed, and leaves the ones now refused.</summary>
    public override async Task OnAuthenticationRefreshedAsync()
    {
        var subscriptions = GetSubscriptions();
        await subscriptions.Gate.WaitAsync(Context.ConnectionAborted);
        try
        {
            // A changed identity needs a fresh admission decision.
            if (options.Value.MaxConnectionsPerClient.HasValue && subscriptions.Connections?.SameClient(Context) != true)
            {
                Context.Abort();
                return;
            }
            foreach (var key in subscriptions.Channels.ToArray())
            {
                var separator = key.IndexOf(':', StringComparison.Ordinal);
                if (!TryGetChannel(key[..separator], key[(separator + 1)..], out var channel)
                    || (channel.Type == LiveChannelType.Public && !options.Value.AuthorizePublicChannels)
                    || await authorizer.AuthorizeAsync(Context, channel, Context.ConnectionAborted)) continue;
                await RevokeAsync(subscriptions, key);
                LogRefused(logger, key, Context.ConnectionId);
            }
        }
        catch
        {
            Context.Abort(); // not known to be allowed: reconnect and be asked again
            throw;
        }
        finally
        {
            subscriptions.Gate.Release();
        }
    }
#endif

    /// <summary>Leaves the channel.</summary>
    public async Task Unsubscribe(string type, string name)
    {
        if (!TryGetChannel(type, name, out var channel)) return;
        var key = channel.Key;
        var subscriptions = GetSubscriptions();
        await subscriptions.Gate.WaitAsync(Context.ConnectionAborted);
        try
        {
            if (!subscriptions.Channels.Contains(key)) return;
            subscriptions.Connections?.Leave(Context, key);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, key, Context.ConnectionAborted);
            subscriptions.Channels.Remove(key);
        }
        finally
        {
            subscriptions.Gate.Release();
        }
    }

    private Subscriptions GetSubscriptions()
    {
        lock (Context.Items)
        {
            if (Context.Items.TryGetValue(SubscriptionsKey, out var value)) return (Subscriptions)value!;
            var subscriptions = new Subscriptions();
            Context.Items[SubscriptionsKey] = subscriptions;
            return subscriptions;
        }
    }

    private sealed class Subscriptions
    {
        public SignalRLiveConnections? Connections { get; set; }
        public ITimer? Lifetime { get; set; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public HashSet<string> Channels { get; } = new(StringComparer.Ordinal);
    }

    private static bool TryGetChannel(string? type, string? name, out LiveChannel channel)
    {
        if (string.IsNullOrEmpty(name) || !LiveChannel.TryParseType(type, out var parsed))
        {
            channel = default;
            return false;
        }

        channel = new LiveChannel(name, parsed);
        return true;
    }

    [LoggerMessage(LogLevel.Debug, "Live channel subscription refused: '{Channel}' for connection {ConnectionId}.")]
    private static partial void LogRefused(ILogger logger, string channel, string connectionId);

    [LoggerMessage(LogLevel.Debug, "Invalid live channel '{Type}:{Name}' requested by connection {ConnectionId}.")]
    private static partial void LogInvalid(ILogger logger, string? type, string? name, string connectionId);

    [LoggerMessage(LogLevel.Debug, "Live channel name exceeds the limit of {Limit} characters for connection {ConnectionId}.")]
    private static partial void LogNameLimit(ILogger logger, int limit, string connectionId);

    [LoggerMessage(LogLevel.Debug, "Live channel subscription limit of {Limit} reached for connection {ConnectionId}.")]
    private static partial void LogSubscriptionLimit(ILogger logger, int limit, string connectionId);
}
