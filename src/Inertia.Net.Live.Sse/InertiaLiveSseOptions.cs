using System.Diagnostics.CodeAnalysis;
using Inertia.Net.Live.SignalR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Live.Sse;

/// <summary>Options for the Server-Sent Events live-props transport, set in <c>AddInertiaLive().AddSse(o =&gt; ...)</c>.</summary>
public sealed class InertiaLiveSseOptions
{
    /// <summary>Asks the <see cref="ILiveChannelAuthorizer"/> about public channels too. Off by default: anyone may join a public channel.</summary>
    public bool AuthorizePublicChannels { get; set; }

    /// <summary>The maximum number of channels one connection may ask for. Defaults to 64; must be positive.</summary>
    public int MaxSubscriptionsPerConnection { get; set; } = 64;

    /// <summary>The maximum channel name length in characters, excluding the channel type prefix. Defaults to 200; must be positive.</summary>
    public int MaxChannelNameLength { get; set; } = 200;

    /// <summary>
    /// How many events wait for a slow connection before it is closed (the client reconnects and resumes, or reloads its live props). Defaults to
    /// 256; must be positive.
    /// </summary>
    public int MaxQueuedEvents { get; set; } = 256;

    /// <summary>
    /// Maximum encoded bytes waiting in one stream's live queue, independent of <see cref="ReplayBufferBytes"/>.
    /// Exceeding either queue limit closes the stream, even for one oversized frame. Defaults to 4 MiB; must be positive.
    /// </summary>
    public long MaxQueuedBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// How many bytes of the latest events this instance keeps, so a stream that reconnects (<c>Last-Event-ID</c>) to the same
    /// instance gets the events it missed instead of reloading its live props. A reconnect past the buffer, to another instance, or
    /// after a backplane gap reloads as before. Defaults to 4 MiB (approximate: a kept event counts its payload or encoded frame and
    /// 400 bytes); 0 turns event ids and replay off. Read once at startup.
    /// </summary>
    public long ReplayBufferBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// How often an idle connection gets a <c>ping</c> event, so proxies keep it open.
    /// Defaults to 15 seconds; must be positive. Intervals below one millisecond are rounded up.
    /// </summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The longest one stream stays open. Channels are authorized when a stream opens, so a user who signs out or loses access keeps
    /// receiving private events until the stream ends: set this (or close the user's streams on sign-out) to bound that. A stream past
    /// it ends with a spread-out <c>retry:</c> delay, and the client reconnects with <c>Last-Event-ID</c>, resumes, and has its channels
    /// authorized again. Null (the default) for no limit beyond the sign-in's own expiry; must be positive when set.
    /// </summary>
    public TimeSpan? MaxStreamLifetime { get; set; }

    /// <summary>
    /// Origins (<c>https://app.example.com</c>) allowed to connect besides the app's own. A request with an <c>Origin</c> header that is
    /// neither is refused with 403.
    /// </summary>
    public IList<string> AllowedOrigins { get; } = [];

    internal Func<IServiceProvider, ILiveChannelAuthorizer>? AuthorizerFactory { get; private set; }

    /// <summary>
    /// Uses <typeparamref name="TAuthorizer"/>, created per connection with constructor injection, to authorize channels. Its
    /// <see cref="HubCallerContext"/> wraps the stream request: <c>User</c>, <c>UserIdentifier</c> (the name identifier claim),
    /// <c>ConnectionId</c> (the socket id) and <c>ConnectionAborted</c>. The same authorizer can serve the SignalR transport.
    /// </summary>
    public InertiaLiveSseOptions Authorize<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TAuthorizer>()
        where TAuthorizer : class, ILiveChannelAuthorizer
    {
        var create = ActivatorUtilities.CreateFactory<TAuthorizer>([]);
        AuthorizerFactory = sp => create(sp, null);
        return this;
    }

    /// <summary>Authorizes channels with <paramref name="authorize"/>.</summary>
    /// <example><code>o.Authorize((ctx, channel, ct) =&gt; ValueTask.FromResult(channel.Name == $"users.{ctx.UserIdentifier}"))</code></example>
    public InertiaLiveSseOptions Authorize(Func<HubCallerContext, LiveChannel, CancellationToken, ValueTask<bool>> authorize)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        var authorizer = new DelegateLiveChannelAuthorizer(authorize);
        AuthorizerFactory = _ => authorizer;
        return this;
    }
}
