# Inertia.Net.Live.Sse

The Server-Sent Events transport for [Inertia.Net](https://inertia-dotnet.temtem.dev/) live props. The app serves one
`text/event-stream` endpoint, and the browser reads it with its built-in `EventSource`. There is no client library to install and no
hub. Native AOT compatible.

[Live props](https://inertia-dotnet.temtem.dev/docs/live-props) need the Inertia client 3.11.0 or later.

**Several instances.** On its own, a publish reaches the clients connected to the instance that publishes it. Add a backplane and
every instance delivers every event, including events published by a worker, with no sticky sessions:
`AddSse().AddRedisBackplane(...)` ([Inertia.Net.Redis](https://www.nuget.org/packages/Inertia.Net.Redis)) or
`AddSse().AddPostgresBackplane(...)` ([Inertia.Net.Postgres](https://www.nuget.org/packages/Inertia.Net.Postgres)). When the
backplane loses messages, every stream closes and the clients reconnect and reload. See [Live props at scale](https://inertia-dotnet.temtem.dev/docs/live-props-at-scale).

```sh
dotnet add package Inertia.Net.Live.Sse --version 1.14.3
```

## Server

```csharp
builder.Services.AddInertia();
builder.Services.AddInertiaLive().AddSse(o =>
    // Private, presence and encrypted-private channels are refused unless the authorizer allows them.
    o.Authorize((context, channel, ct) => ValueTask.FromResult(channel.Name == $"users.{context.UserIdentifier}")));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseInertia();
app.MapInertiaLiveSse();   // /inertia-live; chain .RequireAuthorization() to require a signed-in user
```

Publish with `IInertiaLive` as usual. Every client connected to the channel gets the event:

```csharp
await live.PublishAsync(OrderEvents.Updated(id), exceptSocketId: context.InertiaRequest().SocketId);
```

## Client

New apps from `dotnet new inertia` include the transport as `ClientApp/lib/inertia-sse.ts`. Otherwise copy
[the file](https://github.com/adzamkomladev/Inertia.Net/blob/main/src/Inertia.Net.Templates/content/common/ClientApp/lib/inertia-sse.ts)
into your app. Then enable it:

```ts
import { createInertiaApp } from '@inertiajs/react'   // or @inertiajs/vue3, @inertiajs/svelte
import { sse } from './lib/inertia-sse'

createInertiaApp({ live: sse() })
```

| Option | Default | Effect |
|---|---|---|
| `url` | `'/inertia-live'` | The path given to `MapInertiaLiveSse`. |
| `throttle` | `1000` | Inertia's shortest time between two reloads of a prop, in milliseconds (a prop's `.Throttle(...)` wins). |
| `pauseWhenHidden` | Inertia's default | Holds reloads while the tab is hidden. |
| `onConnection` | none | Called once the first stream opens, with `{ state, stop() }` for tests and diagnostics. |
| `closeWhenHidden` | `5000` | Milliseconds a hidden tab keeps its stream. It then closes, and reopens from its last event id when the tab is shown, so hidden tabs do not hold the 6 connections per origin a browser allows over HTTP/1.1. `false` keeps it open. |

The stream opens on the first subscription and closes when the page leaves its last channel. The channels are part of the stream URL,
so the stream reopens when a page joins or leaves a channel. Joins and leaves in one visit are batched into one reopen, and retained
channels are refreshed after the new stream connects. When the stream drops, `EventSource` reconnects on its own. A refused stream (403 or 400) is tried
again with a backoff of up to 30 seconds. A reconnect to the same instance with the same channels sends the last event id (`Last-Event-ID`), and the server
replays what the stream missed from its `ReplayBufferBytes` buffer, so nothing reloads. Any other reconnect (another instance, a
restart, a backplane gap, an id older than the buffer, or a different set of authorized channels) makes Inertia reload every live
prop once, so events missed while offline are caught up.

## Channel authorization

The rules match the SignalR transport, and the same `ILiveChannelAuthorizer` serves both:

| Channel | Who may join |
|---|---|
| `Public` | Anyone who can reach the endpoint. Set `o.AuthorizePublicChannels = true` to ask the authorizer about these too. |
| `Private`, `Presence`, `EncryptedPrivate` | Only connections the authorizer allows. Without an authorizer, nobody. |

Use `o.Authorize((context, channel, ct) => ...)` for a one-line rule, or `o.Authorize<OrderChannelAuthorizer>()` for a class with
constructor injection. The `HubCallerContext` the authorizer gets wraps the stream request. It carries `User`, `UserIdentifier` (the
name identifier claim), `ConnectionId` (the socket id), `ConnectionAborted` and `GetHttpContext()`. A refused channel is listed in
the `connected` event, and the client logs a warning for it. The other channels still work.

## Wire format

`GET /inertia-live?channel=private:orders.1&channel=public:feed` opens the stream. Each `channel` value is `"{type}:{name}"`.

| Event | Data |
|---|---|
| `connected` | `{ "socketId": "…", "refused": ["private:orders.2"] }`, sent first. The socket id is the client's `X-Socket-Id`. `"resumed": true` when the missed events since `Last-Event-ID` follow. |
| `inertia` | `{ "channel": "private:orders.1", "payload": … }`, with an opaque `id:` (unless `ReplayBufferBytes` is 0), where the payload is the [broadcast envelope](https://github.com/adzamkomladev/Inertia.Net/blob/main/docs/protocol.md#broadcast-payload). |
| `ping` | Empty. Sent every `HeartbeatInterval` while the stream is idle, so proxies keep it open. |

Event ids are `{sequence}.{token}`, two encrypted blocks in Base64Url. The sequence is the event's position on this instance; the
token belongs to the stream and seals the position its channels were authorized from together with its exact channel set. Clients
treat the id as opaque and only send it back.

## Options

| Option | Default | Effect |
|---|---|---|
| `AuthorizePublicChannels` | `false` | Asks the authorizer about public channels too. |
| `MaxSubscriptionsPerConnection` | `64` | More channels on one stream get 400. |
| `MaxChannelNameLength` | `200` | A longer channel name is refused. |
| `MaxQueuedEvents` | `256` | Events waiting for a slow client. When the queue is full, the stream closes, and the client reconnects and resumes (or reloads its live props past the replay buffer). |
| `MaxQueuedBytes` | 4 MiB | Encoded bytes waiting in one stream's live queue, separate from `ReplayBufferBytes`. Exceeding either queue limit closes the stream, even for one oversized frame. |
| `HeartbeatInterval` | 15 seconds | How often an idle stream gets `ping`. |
| `MaxStreamLifetime` | `null` | The longest one stream stays open. Past it the stream ends with a `retry:` delay, and the client reconnects, resumes and has its channels authorized again. |
| `ReplayBufferBytes` | 4 MiB | The latest events this instance keeps for streams that reconnect with `Last-Event-ID`. 0 turns event ids and replay off. |
| `AllowedOrigins` | empty | Origins allowed to connect besides the app's own. |

## Security

- **Origin check.** A request whose `Origin` is neither the app's own nor in `o.AllowedOrigins` gets 403. Configure trusted forwarded
  headers behind a proxy so the check sees the external scheme and host.
- **Authentication expiry.** A stream ends when its authentication ticket expires. The client reconnects, and each channel is
  authorized again. Authorization runs when the stream opens, so a change in permissions takes effect on the next stream.
- **Revoking access.** A user who signs out or loses access keeps an open stream, and its private events, until the stream ends:
  with the cookie defaults that can be 14 days. Call `await live.DisconnectAsync(userId)` (`IInertiaLive`) after the sign-out or the
  change: it ends the user's streams on every instance, and a client that reconnects is authorized again. The user id is the
  `ClaimTypes.NameIdentifier` claim. Set `o.MaxStreamLifetime` too (one hour is a reasonable bound), in case a message is lost.
- **Same values for everyone.** Every subscriber of a channel receives the same published values. When a value depends on the user,
  publish without values and let each client reload its own.
- **Rate limiting.** For anonymous access, bound open streams per client with a partitioned concurrency limiter
  (`RequireRateLimiting`) and limit reconnect attempts at the proxy. Each attempt runs the authorizer once per requested channel,
  up to `MaxSubscriptionsPerConnection` (64) times, so keep the authorizer cheap or cache its answers, and count attempts, not only
  open streams.
- **Resuming.** An id resumes only on the instance that issued it, before its next restart or backplane gap, and only for a
  stream whose authorized channels are exactly the ones the id was issued for. Events are replayed only from after the point
  those channels were authorized, so a user granted a channel later cannot replay its earlier events with an older id. Any other
  id, including a forged or altered one or an id from 1.14.0 or earlier, reloads the live props. Ids are encrypted, so they reveal
  neither how many events the instance has sent nor how many were published on other channels between two events.
- **`X-Socket-Id` is client-supplied.** It is only ever used to leave a connection out, never to identify a user.

## Native AOT

The package is annotated `IsAotCompatible`, and its JSON is written without reflection.

Documentation: <https://github.com/adzamkomladev/Inertia.Net#server-sent-events>
