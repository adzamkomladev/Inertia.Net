using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Live.SignalR;

/// <summary>
/// This instance's SignalR transport: delivers live messages to the connections subscribed to the channel (<c>"{type}:{name}"</c>), and
/// after a backplane gap aborts every connection, spread over <see cref="ResyncSpread"/>, so each client reconnects, rejoins its
/// channels and reloads its live props without all of them arriving at once.
/// </summary>
internal sealed partial class SignalRLiveTransport : IInertiaLiveLocalTransport
{
    private readonly IHubContext<InertiaLiveHub> _hub;
    private readonly SignalRLiveConnections _connections;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    // With SignalR's own lifetime manager, each subscriber gets its own send, so the transport sees which connection stopped reading.
    // Another manager (SignalR's Redis scale-out, Azure SignalR) delivers to its groups across servers, so it gets the group send.
    private readonly bool _perConnection;
    private readonly int _maxQueuedEvents;
    private readonly long _maxQueuedBytes;

    public SignalRLiveTransport(IHubContext<InertiaLiveHub> hub, SignalRLiveConnections connections, IServiceProvider services,
        IOptions<InertiaLiveSignalROptions> options, ILogger<SignalRLiveTransport> logger)
    {
        _hub = hub;
        _connections = connections;
        _clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        _logger = logger;
        _maxQueuedEvents = options.Value.MaxQueuedEvents;
        _maxQueuedBytes = options.Value.MaxQueuedBytes;
        _perConnection = services.GetService<HubLifetimeManager<InertiaLiveHub>>() is not { } lifetime
            || lifetime.GetType() == typeof(DefaultHubLifetimeManager<InertiaLiveHub>);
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
        if (!_perConnection)
        {
            var clients = message.ExceptSocketId is { } except ? _hub.Clients.GroupExcept(key, [except]) : _hub.Clients.Group(key);
            var send = clients.SendAsync(InertiaLiveHub.ClientMethod, key, message.Payload, CancellationToken.None);
            if (send.IsCompleted) return new ValueTask(send);
            _ = send.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return default;
        }

        var members = _connections.Members(key);
        if (members.Length == 0) return default;
        var bytes = System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(message.Payload).Length;
        if (members.Length > 1 && TrySendShared(key, message, members, bytes)) return default;
        foreach (var member in members)
        {
            if (member.Context.ConnectionId == message.ExceptSocketId) continue;
            // Not awaited: one connection that stopped reading would hold every later event, for every client on this instance.
            // Each connection still gets its events in order (its writes queue behind each other), but only up to its limits: a
            // connection past them is aborted, so its client reconnects and reloads, and its queued events are released.
            if (!member.TryReserve(bytes, _maxQueuedEvents, _maxQueuedBytes))
            {
                if (member.Overflow())
                {
                    _connections.Overflow();
                    LogOverflow(_logger, member.Context.ConnectionId);
                    member.Context.Abort();
                }

                continue;
            }

            Task send;
            try
            {
                send = _hub.Clients.Client(member.Context.ConnectionId).SendAsync(InertiaLiveHub.ClientMethod, key, message.Payload, CancellationToken.None);
            }
            catch
            {
                member.Release(bytes);
                throw;
            }

            if (send.IsCompleted)
            {
                member.Release(bytes);
                _ = send.Exception;
            }
            else
            {
                _ = send.ContinueWith(static (t, state) =>
                {
                    _ = t.Exception;
                    ((SignalRLiveConnections.PendingSend)state!).Complete();
                }, new SignalRLiveConnections.PendingSend(member, bytes), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }

        return default;
    }

    // Every subscriber has read all its events: one group send, so SignalR serializes the event once for all of them. When some
    // subscriber is still behind, each gets its own send, so its limits apply to it alone.
    private bool TrySendShared(string key, LiveMessage message, SignalRLiveConnections.Connection[] members, int bytes)
    {
        if (_maxQueuedEvents < 2 || bytes > _maxQueuedBytes / 2) return false; // the shared reservation must leave room for the next event
        var excluded = message.ExceptSocketId;
        // Reserve atomically so concurrent publishers cannot both observe an idle subscriber.
        for (var i = 0; i < members.Length; i++)
        {
            var member = members[i];
            if (member.Context.ConnectionId == excluded || member.TryReserveIdle(bytes)) continue;
            ReleaseShared(members.AsSpan(0, i), excluded, bytes);
            return false;
        }

        Task send;
        try
        {
            var clients = excluded is null ? _hub.Clients.Group(key) : _hub.Clients.GroupExcept(key, [excluded]);
            send = clients.SendAsync(InertiaLiveHub.ClientMethod, key, message.Payload, CancellationToken.None);
        }
        catch
        {
            ReleaseShared(members, excluded, bytes);
            throw;
        }

        if (send.IsCompleted)
        {
            _ = send.Exception;
            ReleaseShared(members, excluded, bytes);
        }
        else ReleaseWhenComplete(send, members, excluded, bytes);

        return true;
    }

    private static void ReleaseShared(ReadOnlySpan<SignalRLiveConnections.Connection> members, string? excluded, int bytes)
    {
        foreach (var member in members)
            if (member.Context.ConnectionId != excluded) member.Release(bytes);
    }

    private static void ReleaseWhenComplete(Task send, SignalRLiveConnections.Connection[] members, string? excluded, int bytes)
    {
        _ = send.ContinueWith(t =>
        {
            _ = t.Exception;
            ReleaseShared(members, excluded, bytes);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public ValueTask ResyncAsync(CancellationToken cancellationToken = default)
    {
        // The client reconnects at once and then reloads its live props: abort over a spread, like the SSE transport's retry delays,
        // so the reloads after a backplane failover do not arrive together.
        foreach (var connection in _connections.All) _ = AbortLaterAsync(connection, TimeSpan.FromMilliseconds(Random.Shared.Next(0, (int)ResyncSpread.TotalMilliseconds)));
        return default;
    }

    public ValueTask DisconnectAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (_connections.Disconnecting(userId) is { } matches)
            foreach (var connection in matches) connection.Abort();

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

    [LoggerMessage(2, LogLevel.Debug, "Live hub connection {ConnectionId} fell behind its MaxQueuedEvents or MaxQueuedBytes and was aborted.")]
    private static partial void LogOverflow(ILogger logger, string connectionId);
}

/// <summary>The hub connections open on this instance, indexed by channel, so a publish reaches its subscribers and a gap aborts them all.</summary>
internal sealed class SignalRLiveConnections
{
    private readonly LivePresence? _presence;
    private readonly Counter<long>? _refused;
    private readonly Counter<long>? _overflow;
    private readonly Dictionary<string, int> _clients = new(StringComparer.Ordinal);
    private int _disconnects;

    public SignalRLiveConnections(LivePresence? presence = null, IMeterFactory? meters = null)
    {
        _presence = presence;
        if (meters?.Create(InertiaDiagnostics.MeterName) is not { } meter) return;
        meter.CreateObservableUpDownCounter("inertia.live.signalr.connections", () => { lock (_gate) return _connections.Count; }, "{connection}");
        meter.CreateObservableUpDownCounter("inertia.live.signalr.queued_bytes", () =>
        {
            long bytes = 0;
            lock (_gate)
            {
                foreach (var connection in _connections.Values) bytes += connection.QueuedBytes;
            }
            return bytes;
        }, "By");
        _refused = meter.CreateCounter<long>("inertia.live.signalr.refused", "{connection}");
        _overflow = meter.CreateCounter<long>("inertia.live.signalr.overflow", "{connection}");
    }

    public void Overflow() => _overflow?.Add(1);

    /// <summary>
    /// How many times a user was disconnected: read when a connection's request arrives and compared once the connection is registered,
    /// since a disconnect in between could not see it.
    /// </summary>
    public int Disconnects => Volatile.Read(ref _disconnects);

    // Read the current user, including after authentication refresh. Abort outside the registry lock.
    public List<HubCallerContext>? Disconnecting(string userId)
    {
        Interlocked.Increment(ref _disconnects);
        List<HubCallerContext>? matches = null;
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
                if (connection.Context.UserIdentifier == userId) (matches ??= []).Add(connection.Context);
        }

        return matches;
    }

    private readonly Dictionary<string, Connection> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Channel> _channels = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public IEnumerable<HubCallerContext> All
    {
        get
        {
            lock (_gate) return _connections.Values.Select(static c => c.Context).ToArray();
        }
    }

    private static string Client(HubCallerContext context) => context.UserIdentifier is { Length: > 0 } user
        ? "user:" + user : "address:" + context.GetHttpContext()?.Connection.RemoteIpAddress;

    // Count once per logical connection. A long-polling client may have many HTTP requests.
    public bool Add(HubCallerContext context, InertiaLiveSignalROptions? limits = null)
    {
        var client = limits?.MaxConnectionsPerClient is null ? null : Client(context);
        string reason;
        lock (_gate)
        {
            if (limits?.MaxConnections is { } total && _connections.Count >= total) reason = "instance";
            else if (client is not null && _clients.GetValueOrDefault(client) >= limits!.MaxConnectionsPerClient) reason = "client";
            else
            {
                _connections.Add(context.ConnectionId, new Connection(context, client));
                if (client is not null) _clients[client] = _clients.GetValueOrDefault(client) + 1;
                return true;
            }
        }

        _refused?.Add(1, new KeyValuePair<string, object?>("reason", reason));
        return false;
    }

#if NET11_0_OR_GREATER
    public bool SameClient(HubCallerContext context)
    {
        var client = Client(context);
        lock (_gate) return _connections.TryGetValue(context.ConnectionId, out var connection) && connection.Client == client;
    }
#endif

    public void Remove(HubCallerContext context)
    {
        lock (_gate)
        {
            if (!_connections.Remove(context.ConnectionId, out var connection)) return;
            if (connection.Client is { } client && --_clients[client] == 0) _clients.Remove(client);
            if (connection.Channels is { } channels)
                foreach (var key in channels) Leave(connection, key);
        }
    }

    /// <summary>Adds a subscription of a connection still open.</summary>
    public void Join(HubCallerContext context, string key)
    {
        lock (_gate)
        {
            // A connection already gone (its subscribe raced the disconnect) is not indexed again.
            if (!_connections.TryGetValue(context.ConnectionId, out var connection) || !(connection.Channels ??= new(StringComparer.Ordinal)).Add(key)) return;
            if (!_channels.TryGetValue(key, out var channel)) _channels.Add(key, channel = new());
            channel.Members.Add(connection);
            _presence?.Join(key, context.UserIdentifier);
            channel.Snapshot = null;
        }
    }

    public void Leave(HubCallerContext context, string key)
    {
        lock (_gate)
        {
            if (_connections.TryGetValue(context.ConnectionId, out var connection) && connection.Channels?.Remove(key) == true) Leave(connection, key);
        }
    }

    // Under _gate.
    private void Leave(Connection connection, string key)
    {
        _presence?.Leave(key, connection.Context.UserIdentifier);
        if (!_channels.TryGetValue(key, out var channel)) return;
        channel.Members.Remove(connection);
        channel.Snapshot = null;
        if (channel.Members.Count == 0) _channels.Remove(key);
    }

    /// <summary>The channel's subscribers; the array is shared until they change.</summary>
    public Connection[] Members(string key)
    {
        lock (_gate)
        {
            if (!_channels.TryGetValue(key, out var channel)) return [];
            return channel.Snapshot ??= [.. channel.Members];
        }
    }

    private sealed class Channel
    {
        public HashSet<Connection> Members { get; } = [];
        public Connection[]? Snapshot { get; set; }
    }

    /// <summary>A connection and the sends it has not finished: the events and bytes written to it that its client has not read.</summary>
    internal sealed class Connection(HubCallerContext context, string? client)
    {
        private int _events;
        private long _bytes;
        private int _overflowed;

        public HubCallerContext Context { get; } = context;

        // Under the connections' lock.
        public HashSet<string>? Channels { get; set; }
        public string? Client { get; } = client;
        public long QueuedBytes => Volatile.Read(ref _bytes);

        public bool TryReserve(int bytes, int maxEvents, long maxBytes)
        {
            if (Volatile.Read(ref _overflowed) != 0) return false;
            var count = Interlocked.Increment(ref _events);
            var total = Interlocked.Add(ref _bytes, bytes);
            if (count <= maxEvents && total <= maxBytes) return true;
            Release(bytes);
            return false;
        }

        public bool TryReserveIdle(int bytes)
        {
            if (Volatile.Read(ref _overflowed) != 0 || Interlocked.CompareExchange(ref _events, 1, 0) != 0) return false;
            Interlocked.Add(ref _bytes, bytes);
            return true;
        }

        public void Release(int bytes)
        {
            Interlocked.Add(ref _bytes, -bytes);
            Interlocked.Decrement(ref _events);
        }

        /// <summary>True for the first overflow only, so the connection is aborted once.</summary>
        public bool Overflow() => Interlocked.Exchange(ref _overflowed, 1) == 0;
    }

    internal sealed class PendingSend(Connection connection, int bytes)
    {
        public void Complete() => connection.Release(bytes);
    }
}
