using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Live.SignalR;

/// <summary>Options for the SignalR live-props transport, set in <c>AddInertiaLive().AddSignalR(o =&gt; ...)</c>.</summary>
public sealed class InertiaLiveSignalROptions
{
    /// <summary>Asks the <see cref="ILiveChannelAuthorizer"/> about public channels too. Off by default: anyone may join a public channel.</summary>
    public bool AuthorizePublicChannels { get; set; }

    /// <summary>Maximum open logical hub connections per application instance. Null (the default) leaves admission to the host.</summary>
    public int? MaxConnections { get; set; }

    /// <summary>
    /// Maximum logical connections per SignalR user ID or anonymous remote address on this instance. Null by default.
    /// Configure trusted proxy forwarding before relying on client addresses. Missing addresses share one bucket.
    /// </summary>
    public int? MaxConnectionsPerClient { get; set; }

    /// <summary>The maximum number of distinct channels a connection may subscribe to. Defaults to 64; must be positive.</summary>
    public int MaxSubscriptionsPerConnection { get; set; } = 64;

    /// <summary>The maximum channel name length in characters, excluding the channel type prefix. Defaults to 200; must be positive.</summary>
    public int MaxChannelNameLength { get; set; } = 200;

    /// <summary>
    /// Origins (<c>https://app.example.com</c>) allowed to connect besides the app's own. A request with an <c>Origin</c> header that is
    /// neither is refused with 403: cookie-authenticated WebSockets are not protected by CORS.
    /// </summary>
    public IList<string> AllowedOrigins { get; } = [];

    /// <summary>
    /// Lets <c>InertiaLiveHub</c> use a non-default <c>HubLifetimeManager</c> (SignalR's Redis backplane, Azure SignalR) beside an Inertia
    /// backplane, logging a warning instead of failing at startup. Events then arrive twice; leave it off unless that is intended.
    /// </summary>
    public bool AllowExternalHubLifetimeManager { get; set; }

    /// <summary>
    /// The longest one hub connection stays open. Channels are authorized when they are subscribed, so a user who signs out or loses
    /// access keeps receiving private events while the connection lasts: set this (or abort the user's connections on sign-out) to
    /// bound that. A connection past it is aborted; the client reconnects and subscribes again, which authorizes its channels again.
    /// Null (the default) for no limit; must be positive when set.
    /// </summary>
    public TimeSpan? MaxConnectionLifetime { get; set; }

    /// <summary>
    /// The most events written to one connection that its client has not read yet. A connection past it (or past
    /// <see cref="MaxQueuedBytes"/>) is aborted: its client reconnects, subscribes again and reloads its live props, and the events
    /// held for it are released. Defaults to 256; must be positive. Applies with SignalR's own lifetime manager; with SignalR's
    /// scale-out (Redis, Azure SignalR) that manager delivers the events.
    /// </summary>
    public int MaxQueuedEvents { get; set; } = 256;

    /// <summary>
    /// The most payload bytes written to one connection that its client has not read yet; see <see cref="MaxQueuedEvents"/>.
    /// Defaults to 4 MiB; must be positive. One event larger than this aborts every connection that receives it.
    /// </summary>
    public long MaxQueuedBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// Configures the hub's HTTP connections, for example the transports. On .NET 11, <c>EnableAuthenticationRefresh = true</c> lets a
    /// client renew its sign-in without reconnecting: its channels are then authorized again, and it leaves the ones now refused. Read
    /// when the hub is mapped.
    /// </summary>
    public Action<HttpConnectionDispatcherOptions>? ConfigureConnections { get; set; }

    internal Func<IServiceProvider, ILiveChannelAuthorizer>? AuthorizerFactory { get; private set; }

    /// <summary>Uses <typeparamref name="TAuthorizer"/>, created per hub invocation with constructor injection, to authorize channels.</summary>
    public InertiaLiveSignalROptions Authorize<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TAuthorizer>()
        where TAuthorizer : class, ILiveChannelAuthorizer
    {
        var create = ActivatorUtilities.CreateFactory<TAuthorizer>([]); // the constructor is found once, not per invocation
        AuthorizerFactory = sp => create(sp, null);
        return this;
    }

    /// <summary>Authorizes channels with <paramref name="authorize"/>.</summary>
    /// <example><code>o.Authorize((ctx, channel, ct) =&gt; ValueTask.FromResult(channel.Name == $"users.{ctx.UserIdentifier}"))</code></example>
    public InertiaLiveSignalROptions Authorize(Func<HubCallerContext, LiveChannel, CancellationToken, ValueTask<bool>> authorize)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        var authorizer = new DelegateLiveChannelAuthorizer(authorize);
        AuthorizerFactory = _ => authorizer;
        return this;
    }
}
