# Inertia.Net.Live.SignalR

The SignalR transport for [Inertia.Net](https://inertia-dotnet.temtem.dev/) live props: a hub the browser subscribes to,
channel authorization, and the `IInertiaLiveBroadcaster` that `IInertiaLive` publishes through. Nothing else to host: the hub runs in
your app. Native AOT compatible.

[Live props](https://inertia-dotnet.temtem.dev/docs/live-props) need the Inertia client 3.11.0 or later.

```sh
dotnet add package Inertia.Net.Live.SignalR --version 1.15.7
```

## Connection and queue budgets

Set `o.MaxConnections` and `o.MaxConnectionsPerClient` in `AddSignalR` to positive counts. Both are unlimited by default in the library. New SignalR starters set 512 per instance and 16 per user or anonymous address. Use stable tenant-qualified SignalR IDs and trusted proxy forwarding. Missing remote addresses share one bucket. Size for multiple tabs and shared networks.

The hub counts each logical connection once across polls. An excess connection is aborted after the handshake. Limit handshake and reconnect rates at the proxy too. A changed identity after authentication refresh needs fresh admission. Keep authorization checks on subscriptions.

Watch `inertia.live.signalr.connections`, `inertia.live.signalr.refused` (reason `instance` or `client`), `inertia.live.signalr.queued_bytes` and `inertia.live.signalr.overflow`. The byte gauge counts outstanding payloads across recipients using built-in delivery. External lifetime managers own their queues. Choose a byte limit large enough for your largest event and check the product of that limit and the connection ceiling against your process budget.

## Server

If you already have plain values, publish them with `IInertiaLive.PublishAsync`. To reuse prop definitions, resolve
`await BroadcastPropsAsync(http, props)` first and publish the returned JSON object. This resolves optional,
deferred and once values without visit filters, keeps dotted keys flat, and omits rescued values. It needs `AddInertia()`.
Always check that every channel subscriber may see the published values.

```csharp
builder.Services.AddInertia();
builder.Services.AddInertiaLive().AddSignalR(o =>
    // Private, presence and encrypted-private channels are refused unless the authorizer allows them.
    o.Authorize((context, channel, ct) => ValueTask.FromResult(channel.Name == $"users.{context.UserIdentifier}")));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseInertia();
app.MapInertiaLiveHub();   // /inertia-live; chain .RequireAuthorization() to require a signed-in user
```

Publish with `IInertiaLive` as usual; every subscriber of the channel gets the event:

```csharp
await live.PublishAsync(OrderEvents.Updated(id), exceptSocketId: context.InertiaRequest().SocketId);
```

A process that only publishes (a worker, a queue consumer) needs `AddInertiaLive().AddSignalR()` and no `AddInertia()`. The app's
own hubs keep working: the hub's JSON metadata is added in front of SignalR's resolver chain, and the reflection fallback stays
when the app set none.

## Client

Add `@microsoft/signalr` with your package manager: `npm install @microsoft/signalr`, `bun add @microsoft/signalr`, `pnpm add @microsoft/signalr` or `yarn add @microsoft/signalr`.

New apps from `dotnet new inertia` ship the transport as `ClientApp/lib/inertia-signalr.ts`; otherwise copy
[the file](https://github.com/adzamkomladev/Inertia.Net/blob/main/src/Inertia.Net.Templates/content/common/ClientApp/lib/inertia-signalr.ts)
into your app. Then enable it:

```ts
import { createInertiaApp } from '@inertiajs/react'   // or @inertiajs/vue3, @inertiajs/svelte
import { signalr } from './lib/inertia-signalr'

createInertiaApp({ live: signalr() })
```

`@microsoft/signalr` loads on the first subscription, so pages without live props and server-side rendering never load it.

| Option | Default | Effect |
|---|---|---|
| `url` | `'/inertia-live'` | The path given to `MapInertiaLiveHub`. |
| `throttle` | `1000` | Inertia's shortest time between two reloads of a prop, in milliseconds (a prop's `.Throttle(...)` wins). |
| `pauseWhenHidden` | Inertia's default | Holds reloads while the tab is hidden. |
| `idleTimeout` | unset | Stops the connection this many milliseconds after the last channel is left. Unset keeps it open. |
| `configure` | none | `(builder) => builder`, to set SignalR transports, logging or an access token factory. |
| `onConnection` | none | Called with the `HubConnection` once it is created. |

The transport reconnects on its own. After a reconnect it joins every channel again before it reports the connection, and Inertia
then reloads every live prop once, so events missed while offline are caught up.

## Channel authorization

| Channel | Who may join |
|---|---|
| `Public` | Anyone who can reach the hub. Set `o.AuthorizePublicChannels = true` to ask the authorizer about these too. |
| `Private`, `Presence`, `EncryptedPrivate` | Only connections the authorizer allows. Without an authorizer, nobody. |

A delegate (`o.Authorize((context, channel, ct) => ...)`) suits a one-line rule. For services, implement `ILiveChannelAuthorizer`
and register it with `o.Authorize<OrderChannelAuthorizer>()`; it is created per subscription with constructor injection.
A rule configured on the hub takes precedence over an application-registered `ILiveChannelAuthorizer`. To use a shared rule for the
hub, omit its `o.Authorize(...)` call. When upgrading an app that registered both, check that the hub's rule includes every
restriction previously supplied by the shared service.

For example:

```csharp
public sealed class OrderChannelAuthorizer(AppDb db) : ILiveChannelAuthorizer
{
    public async ValueTask<bool> AuthorizeAsync(HubCallerContext context, LiveChannel channel, CancellationToken cancellationToken) =>
        channel.Name.StartsWith("orders.", StringComparison.Ordinal)
        && int.TryParse(channel.Name.AsSpan("orders.".Length), out var id)
        && await db.Orders.AnyAsync(o => o.Id == id && o.OwnerId == context.UserIdentifier, cancellationToken);
}
```

`HubCallerContext` carries `User`, `UserIdentifier` and `GetHttpContext()`. A refused or unknown channel returns `false` to the client,
which logs a warning; the server logs it at Debug level.

`Presence` and `EncryptedPrivate` channels are authorized like private ones and carry the same payloads; there is no end-to-end
encryption. `AddInertiaLive().AddSignalR().AddPresence()` adds member lists: see
[Who is here](https://inertia-dotnet.temtem.dev/docs/live-props#who-is-here).

## How it maps

- One hub for every channel. A channel is a SignalR group named `"{type}:{name}"` (`private:orders.1`).
- The client calls `Subscribe(type, name)` (returns `bool`) and `Unsubscribe(type, name)`; events arrive on the client method
  `inertia(channelKey, payload)`, where the payload is the [broadcast envelope](https://github.com/adzamkomladev/Inertia.Net/blob/main/docs/protocol.md#broadcast-payload).
- The client's `X-Socket-Id` is its SignalR connection id. `exceptSocketId` sends to the group except that connection.
- `AddSignalR()` here is additive: your own hubs and `services.AddSignalR()` settings keep working.

## Scale-out

Groups are per server. Behind more than one instance, or to publish from a worker, add an Inertia backplane on the Redis or
PostgreSQL you already run:

```csharp
builder.Services.AddInertiaLive().AddSignalR().AddRedisBackplane(o => o.Configuration = "localhost:6379");   // Inertia.Net.Redis
// or .AddPostgresBackplane(o => o.ConnectionString = connectionString);                                   // Inertia.Net.Postgres
```

When the backplane loses messages, the hub closes every connection; the clients reconnect and reload their live props.
Behind a load balancer SignalR still needs sticky sessions (its negotiate request and connection must reach one instance), unless
clients use WebSockets only with `skipNegotiation: true`.

Do not also register SignalR's own backplane (`AddStackExchangeRedis`) or Azure SignalR for this hub: every event would arrive twice,
so the transport refuses to start. If you need a custom `HubLifetimeManager` that delivers locally only, set
`AllowExternalHubLifetimeManager = true`. Without an Inertia backplane, SignalR's own scale-out still works as before.
See [Live props at scale](https://inertia-dotnet.temtem.dev/docs/live-props-at-scale).

## Security

By default a connection may subscribe to 64 channels (`MaxSubscriptionsPerConnection`), and channel names may be 200 characters (`MaxChannelNameLength`). Configure trusted forwarded headers behind a proxy so origin checks see the external scheme and host. The hub checks access on each subscription and on reconnect. If a repeat subscription is denied, the hub removes the connection from that channel. Permission changes alone do not trigger a check: call `await live.DisconnectAsync(userId)` (`IInertiaLive`) after a sign-out or a change of access. It ends the user's connections on every instance that shares the backplane, and a client that reconnects is authorized again. The user id is `HubCallerContext.UserIdentifier`. Set `o.MaxConnectionLifetime` too (for example one hour), in case a message is lost: a connection past it is aborted, and the client reconnects and subscribes again.

On .NET 11 a client can renew its sign-in without reconnecting. Turn it on with
`o.ConfigureConnections = c => c.EnableAuthenticationRefresh = true`: after each renewal the hub authorizes the connection's channels
again and leaves the ones now refused. `ConfigureConnections` also sets the hub's transports.

- **Origin check.** Browsers do not apply CORS to WebSockets, and the hub authenticates with the app's cookie. A request whose `Origin`
  is neither the app's own nor in `o.AllowedOrigins` gets 403. That check stands in for CSRF protection, so `UseInertiaAntiforgery()`
  does not validate the hub's requests.
- **Clients that stop reading.** Events are not awaited per client, so one slow client never delays the others. A connection
  whose client has not read `o.MaxQueuedEvents` events (256) or `o.MaxQueuedBytes` payload bytes (4 MiB) is aborted: the client
  reconnects, subscribes again and reloads its live props, and the events held for it are released. This applies with SignalR's
  own lifetime manager; with SignalR's scale-out (Redis, Azure SignalR) that manager writes the events and these limits do not apply.
- **Authentication expiry.** Connections close when their authentication expires (`CloseOnAuthenticationExpiration`); the client
  reconnects, and each channel is authorized again.
- **Same values for everyone.** Every subscriber of a channel receives the same published values. When a value depends on the user,
  publish without values and let each client reload its own.
- **`X-Socket-Id` is client-supplied.** It is only ever used to leave a connection out, never to identify a user.

## Native AOT

The package is annotated `IsAotCompatible` and covered by the repository's AOT smoke test. The hub is untyped and its JSON metadata is
source-generated (inserted into the SignalR JSON protocol options). If your app adds hubs of its own, keep them untyped too: SignalR
does not support strongly typed hubs (`Hub<T>`) under Native AOT.

## Other transports

The page metadata and the payload do not depend on SignalR. For an app that runs as one instance,
[Inertia.Net.Live.Sse](https://www.nuget.org/packages/Inertia.Net.Live.Sse) delivers them over Server-Sent Events with no client
library, and takes the same `ILiveChannelAuthorizer`. For a Pusher-protocol server (Reverb, Soketi, Ably, Pusher), use the
client's built-in `pusher()` or `echo()` transport and implement `IInertiaLiveBroadcaster` with your server's publish API instead of
this package.

Documentation: <https://github.com/adzamkomladev/Inertia.Net#live-props>

## Scroll and merge props

A `Scroll(...)` or `Merge(...)` prop cannot be live. `ClientApp/lib/inertia-live-reload.ts` (in `dotnet new inertia` apps, or copy
[the file](https://github.com/adzamkomladev/Inertia.Net/blob/main/src/Inertia.Net.Templates/content/common/ClientApp/lib/inertia-live-reload.ts))
reloads it when an event arrives: `liveReload(live, liveEvents.PostCreated, { only: ['posts'], reset: ['posts'] })`, with `live`
the value given to `createInertiaApp({ live })`. See [Reloading scroll and merge props](https://github.com/adzamkomladev/Inertia.Net#reloading-scroll-and-merge-props).
