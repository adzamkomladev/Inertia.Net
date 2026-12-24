using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Buffers;
using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Threading.Channels;
using Inertia.Net.Live.Sse;
using Inertia.Net.Live.SignalR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>Registers and maps the Server-Sent Events live-props transport.</summary>
public static class InertiaLiveSseExtensions
{
    /// <summary>
    /// Delivers live props over Server-Sent Events: registers the open-stream registry as this instance's local transport, and the
    /// channel authorizer. Map the endpoint with <see cref="MapInertiaLiveSse"/>. Events reach the clients connected to this app
    /// instance; with several instances or a separate worker, add a backplane (<c>.AddRedisBackplane()</c>,
    /// <c>.AddPostgresBackplane()</c>) and every instance delivers every event. No sticky sessions are needed.
    /// </summary>
    public static IInertiaLiveBuilder AddSse(this IInertiaLiveBuilder builder, Action<InertiaLiveSseOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        var options = services.AddOptions<InertiaLiveSseOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options.Validate(o => o.MaxSubscriptionsPerConnection > 0, "InertiaLiveSseOptions.MaxSubscriptionsPerConnection must be positive.")
            .Validate(o => o.MaxChannelNameLength > 0, "InertiaLiveSseOptions.MaxChannelNameLength must be positive.")
            .Validate(o => o.MaxQueuedEvents > 0, "InertiaLiveSseOptions.MaxQueuedEvents must be positive.")
            .Validate(o => o.MaxQueuedBytes > 0, "InertiaLiveSseOptions.MaxQueuedBytes must be positive.")
            .Validate(o => o.HeartbeatInterval > TimeSpan.Zero, "InertiaLiveSseOptions.HeartbeatInterval must be positive.")
            .Validate(o => o.MaxStreamLifetime is null || o.MaxStreamLifetime > TimeSpan.Zero, "InertiaLiveSseOptions.MaxStreamLifetime must be positive.")
            .Validate(o => o.ReplayBufferBytes >= 0, "InertiaLiveSseOptions.ReplayBufferBytes must not be negative.")
            .ValidateOnStart();
        // Only an app-registered policy may serve as the shared fallback.
        services.Remove(InertiaLiveSignalRExtensions.DefaultAuthorizer);
        services.TryAddScoped<ILiveChannelAuthorizer>(static _ => DenyingLiveChannelAuthorizer.Instance);
        services.TryAddSingleton(static sp => new SseLiveConnections(sp.GetRequiredService<IOptions<InertiaLiveSseOptions>>().Value.ReplayBufferBytes, sp.GetService<IMeterFactory>(), sp.GetService<LivePresence>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IInertiaLiveLocalTransport, SseLiveConnections>(static sp => sp.GetRequiredService<SseLiveConnections>()));
        services.TryAddSingleton<LiveOrigin>();
        return builder;
    }

    /// <summary>
    /// Maps the event stream at <paramref name="pattern"/>: <c>GET {pattern}?channel=public:posts&amp;channel=private:users.1</c> opens a
    /// <c>text/event-stream</c> for the channels the <see cref="ILiveChannelAuthorizer"/> allows. Its first event, <c>connected</c>,
    /// carries <c>{ "socketId", "refused": [channel keys] }</c>; every live event follows as <c>inertia</c> with
    /// <c>{ "channel", "payload" }</c>, and an idle stream gets <c>ping</c>. A request whose <c>Origin</c> is neither the app's own nor in
    /// <see cref="InertiaLiveSseOptions.AllowedOrigins"/> gets 403. The stream ends when the sign-in's cookie expires, so the client
    /// reconnects and is authorized again. Chain <c>RequireAuthorization()</c> to require a signed-in user.
    /// For anonymous access, apply a partitioned concurrency limiter with <c>RequireRateLimiting</c> to bound open streams per
    /// client, and limit reconnect attempts at the proxy: each attempt can ask the authorizer about up to
    /// <see cref="InertiaLiveSseOptions.MaxSubscriptionsPerConnection"/> channels. The queue limits bound each stream, not the number
    /// of streams.
    /// </summary>
    public static IEndpointConventionBuilder MapInertiaLiveSse(this IEndpointRouteBuilder endpoints, string pattern = "/inertia-live")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        var services = endpoints.ServiceProvider;
        // Read per connection: a configuration reload applies to new streams; open ones keep the settings they started with.
        var options = services.GetRequiredService<IOptionsMonitor<InertiaLiveSseOptions>>();
        var origin = services.GetRequiredService<LiveOrigin>();
        var connections = services.GetRequiredService<SseLiveConnections>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var stopping = services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        // On shutdown (a deploy), every stream ends with a spread-out retry: delay instead of all clients reconnecting at once.
        stopping.Register(static state => ((SseLiveConnections)state!).CloseAll("shutdown"), connections);
        return endpoints.MapGet(pattern, http => ConnectAsync(http, options.CurrentValue, origin, connections, clock, stopping))
            .WithMetadata(new InertiaLiveEndpointMetadata());
    }

    private static async Task ConnectAsync(HttpContext http, InertiaLiveSseOptions options, LiveOrigin origin, SseLiveConnections connections, TimeProvider clock, CancellationToken stopping)
    {
        if (!origin.IsAllowed(http.Request, options.AllowedOrigins))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var requested = http.Request.Query["channel"];
        if (requested.Count > options.MaxSubscriptionsPerConnection)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var disconnects = connections.Disconnects;
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var caller = new SseCallerContext(http, id);
        // SSE's own Authorize(...) first, so a SignalR policy registered alongside never decides for SSE; then an app-registered
        // ILiveChannelAuthorizer (shared by both transports); otherwise only public channels.
        var authorizer = options.AuthorizerFactory?.Invoke(http.RequestServices)
            ?? http.RequestServices.GetRequiredService<ILiveChannelAuthorizer>();
        var channels = new HashSet<string>(StringComparer.Ordinal);
        var refused = new List<string>();
        foreach (var key in requested.OfType<string>())
        {
            var separator = key.IndexOf(':', StringComparison.Ordinal);
            var name = separator < 0 ? "" : key[(separator + 1)..];
            if (name.Length == 0 || name.Length > options.MaxChannelNameLength || !LiveChannel.TryParseType(key[..separator], out var type))
            {
                refused.Add(key);
                continue;
            }

            var channel = new LiveChannel(name, type);
            if ((type != LiveChannelType.Public || options.AuthorizePublicChannels)
                && !await authorizer.AuthorizeAsync(caller, channel, http.RequestAborted))
            {
                refused.Add(key);
                continue;
            }

            channels.Add(channel.Key);
        }

        var connection = new SseConnection(id, channels, options.MaxQueuedEvents, clock) { UserId = caller.UserIdentifier, Abort = http.Abort, MaxQueuedBytes = options.MaxQueuedBytes };
        // Set by UseAuthentication(); without it (or without a sign-in) the stream has no expiry.
        var expires = http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc;
        // Not the app's stopping token: a stopping app closes the stream (CloseAll), so it can still send its retry: delay.
        using var aborted = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        var expiry = expires is { } deadline ? AbortAtExpiryAsync(http, deadline, clock, aborted.Token) : Task.CompletedTask;
        // EventSource sends the last id it saw when it reconnects by itself; a stream the client reopens (a tab shown again) puts it
        // in the URL.
        var lastEventId = http.Request.Headers["Last-Event-ID"] is { Count: > 0 } header ? header.ToString() : http.Request.Query["lastEventId"].ToString();
        var resumed = connections.Add(connection, lastEventId);
        if (stopping.IsCancellationRequested || (connection.UserId is not null && disconnects != connections.Disconnects)) SseLiveConnections.CloseWithRetry(connection); // added after CloseAll ran
        // Past its lifetime the stream ends as on shutdown, so the reconnect authorizes its channels again.
        using var lifetime = options.MaxStreamLifetime is { } maxLifetime
            ? clock.CreateTimer(static state => SseLiveConnections.CloseWithRetry((SseConnection)state!), connection, maxLifetime, Timeout.InfiniteTimeSpan)
            : null;
        try
        {
            // The headers TypedResults.ServerSentEvents sets; its string items would re-encode every event per subscriber.
            var response = http.Response;
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache,no-store";
            response.Headers.Pragma = "no-cache";
            response.Headers.ContentEncoding = "identity";
            http.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();
            await WriteStreamAsync(response.BodyWriter, connection,
                StreamAsync(connection, Connected(id, refused, resumed), options.HeartbeatInterval, expires, clock, aborted.Token), aborted.Token);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // The client went away.
        }
        finally
        {
            await aborted.CancelAsync();
            await expiry;
            connections.Remove(connection);
            connection.Ended();
        }
    }

    /// <summary>The most bytes written to a stream before it is flushed, even while more events are queued.</summary>
    internal const int FlushThreshold = 64 * 1024;

    // Written straight to the response pipe: one copy per subscriber, and one flush per run of queued events, or per FlushThreshold
    // bytes: a reader that stops reading cannot make the loop buffer its whole queue and replay before the first flush waits on it.
    internal static async Task WriteStreamAsync(System.IO.Pipelines.PipeWriter body, SseConnection connection,
        IAsyncEnumerable<SseItem<ReadOnlyMemory<byte>>> items, CancellationToken cancellationToken)
    {
        var unflushed = 0L;
        var replay = connection.Replay.Length;
        await foreach (var item in items)
        {
            WriteEvent(body, item);
            // With replay, a frame stops inside its id, shared by every stream: this stream's token completes it.
            if (item.EventType == "inertia" && connection.IdSuffix.Length > 0) body.Write(connection.IdSuffix);
            // A replay is a separate run before the live queue. Flush control events (including the handshake) immediately.
            if (item.EventType == "inertia")
            {
                unflushed += item.Data.Length;
                var more = replay > 0 ? --replay > 0 : connection.Queue.Reader.TryPeek(out var next) && !ReferenceEquals(next, Ping);
                if (more && unflushed < FlushThreshold) continue;
            }

            var result = await body.FlushAsync(cancellationToken);
            if (result.IsCanceled || result.IsCompleted) return;
            unflushed = 0;
        }

        if (unflushed > 0) await body.FlushAsync(cancellationToken);
    }

    // A blocked response write cannot reach the iterator's deadline checks. Abort it independently.
    internal static async Task AbortAtExpiryAsync(HttpContext http, DateTimeOffset expires, TimeProvider clock, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var remaining = expires - clock.GetUtcNow();
                if (remaining <= TimeSpan.Zero) break;
                // Timers have a maximum duration; persistent authentication tickets can last longer.
                await Task.Delay(remaining < TimeSpan.FromDays(30) ? remaining : TimeSpan.FromDays(30), clock, cancellationToken);
            }

            if (!cancellationToken.IsCancellationRequested) http.Abort();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The stream ended before its ticket expired.
        }
    }

    // The idle ping travels through the queue, so the loop waits on the queue alone: no Task.WhenAny, AsTask or per-wait
    // cancellation registration per delivered event.
    private static readonly byte[] Ping = [];

    internal static async IAsyncEnumerable<SseItem<ReadOnlyMemory<byte>>> StreamAsync(SseConnection connection, byte[] connected, TimeSpan heartbeat,
        DateTimeOffset? expires, TimeProvider clock, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Arm before the handshake: the client can start measuring idle time as soon as it sees connected.
        var minimumPeriod = TimeSpan.FromMilliseconds(1);
        if (heartbeat < minimumPeriod) heartbeat = minimumPeriod;
        var idle = new IdlePing(connection, heartbeat, minimumPeriod, clock);
        using var timer = clock.CreateTimer(static state => ((IdlePing)state!).Tick(), idle, heartbeat, Timeout.InfiniteTimeSpan);
        idle.Timer = timer;
        yield return new(connected, "connected") { EventId = connection.Position };
        foreach (var frame in connection.Replay)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (expires <= clock.GetUtcNow()) yield break;
            yield return new(frame, "inertia");
        }
        connection.Replay = [];
        var reader = connection.Queue.Reader;
        // Ending the queue wakes the wait; the cancellation is rethrown below.
        using var cancelled = cancellationToken.UnsafeRegister(static state => ((ChannelWriter<byte[]>)state!).TryComplete(), connection.Queue.Writer);
        while (expires is null || expires > clock.GetUtcNow())
        {
            if (!await reader.WaitToReadAsync(CancellationToken.None))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (connection.RetryAfter is { } retry) yield return new(ReadOnlyMemory<byte>.Empty, "ping") { ReconnectionInterval = retry };
                yield break;
            }

            while (reader.TryRead(out var data))
            {
                if (expires <= clock.GetUtcNow()) yield break;
                if (ReferenceEquals(data, Ping))
                {
                    // An event already queued behind the ping keeps the stream active by itself.
                    var send = idle.PingDue() && !reader.TryPeek(out _);
                    if (send) idle.Touch();
                    // The timer is one-shot: rearm it whether or not this ping is sent, from here so that variations in continuation
                    // scheduling cannot skip the next tick (Tick waits out the rest of the period after newer activity).
                    timer.Change(heartbeat, Timeout.InfiniteTimeSpan);
                    if (send) yield return new(ReadOnlyMemory<byte>.Empty, "ping");
                    continue;
                }

                connection.Dequeued(data.Length);
                yield return new(data, "inertia");
            }

            idle.Touch();
        }
    }

    private sealed class IdlePing(SseConnection connection, TimeSpan heartbeat, TimeSpan minimumPeriod, TimeProvider clock)
    {
        private long _lastActivity = clock.GetTimestamp();

        public ITimer? Timer { get; set; }

        public void Touch() => Volatile.Write(ref _lastActivity, clock.GetTimestamp());

        // The ping was queued for an idle stream; an event that arrived since then makes it unnecessary.
        public bool PingDue()
        {
            Volatile.Write(ref connection.PingQueued, 0);
            return clock.GetElapsedTime(Volatile.Read(ref _lastActivity)) >= heartbeat;
        }

        public void Tick()
        {
            var remaining = heartbeat - clock.GetElapsedTime(Volatile.Read(ref _lastActivity));
            if (remaining > TimeSpan.Zero)
            {
                Timer?.Change(remaining < minimumPeriod ? minimumPeriod : remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            // At most one ping in the queue, in the slot kept for it. If events took that slot in a race, try again a heartbeat later.
            if (Interlocked.Exchange(ref connection.PingQueued, 1) == 0 && !connection.Queue.Writer.TryWrite(Ping))
            {
                Volatile.Write(ref connection.PingQueued, 0);
                if (!connection.Queue.Reader.Completion.IsCompleted) Timer?.Change(heartbeat, Timeout.InfiniteTimeSpan);
            }
        }
    }

    // The bytes SseFormatter writes for an item: "event: X\ndata: <data>\n[retry: N\n]\n". The data is one line of JSON. An inertia
    // item is already a whole frame (SseLiveConnections.Event).
    internal static void WriteEvent(System.IO.Pipelines.PipeWriter writer, SseItem<ReadOnlyMemory<byte>> item)
    {
        if (item.EventType == "inertia")
        {
            writer.Write(item.Data.Span);
            return;
        }

        writer.Write(item.EventType == "ping" ? "event: ping\ndata: "u8 : "event: connected\ndata: "u8);
        writer.Write(item.Data.Span);
        writer.Write("\n"u8);
        if (item.EventId is { } id)
        {
            writer.Write("id: "u8);
            writer.Write(System.Text.Encoding.ASCII.GetBytes(id));
            writer.Write("\n"u8);
        }

        if (item.ReconnectionInterval is { } retry)
        {
            writer.Write("retry: "u8);
            writer.Write(System.Text.Encoding.ASCII.GetBytes(((long)retry.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            writer.Write("\n"u8);
        }

        writer.Write("\n"u8);
    }

    private static byte[] Connected(string id, List<string> refused, bool resumed)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("socketId", id);
            writer.WriteStartArray("refused");
            foreach (var key in refused) writer.WriteStringValue(key);
            writer.WriteEndArray();
            // The events missed since Last-Event-ID follow, so the client need not reload its live props.
            if (resumed) writer.WriteBoolean("resumed", true);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}
