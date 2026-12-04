using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Buffers;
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
            .Validate(o => o.HeartbeatInterval > TimeSpan.Zero, "InertiaLiveSseOptions.HeartbeatInterval must be positive.")
            .ValidateOnStart();
        // Only an app-registered policy may serve as the shared fallback.
        services.Remove(InertiaLiveSignalRExtensions.DefaultAuthorizer);
        services.TryAddScoped<ILiveChannelAuthorizer>(static _ => DenyingLiveChannelAuthorizer.Instance);
        services.TryAddSingleton<SseLiveConnections>();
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
        return endpoints.MapGet(pattern, http => ConnectAsync(http, options.CurrentValue, origin, connections, clock, stopping));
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

        var connection = new SseConnection(id, channels, options.MaxQueuedEvents, clock) { Abort = http.Abort };
        // Set by UseAuthentication(); without it (or without a sign-in) the stream has no expiry.
        var expires = http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Properties?.ExpiresUtc;
        using var aborted = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, stopping);
        var expiry = expires is { } deadline ? AbortAtExpiryAsync(http, deadline, clock, aborted.Token) : Task.CompletedTask;
        connections.Add(connection);
        try
        {
            // The headers TypedResults.ServerSentEvents sets; its string items would re-encode every event per subscriber.
            var response = http.Response;
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache,no-store";
            response.Headers.Pragma = "no-cache";
            response.Headers.ContentEncoding = "identity";
            http.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();
            await SseFormatter.WriteAsync(StreamAsync(connection, Connected(id, refused), options.HeartbeatInterval, expires, clock, aborted.Token),
                response.Body, static (item, writer) => writer.Write(item.Data.Span), aborted.Token);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // The client went away, or the app is stopping.
        }
        finally
        {
            await aborted.CancelAsync();
            await expiry;
            connections.Remove(connection);
            connection.Ended();
        }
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

    internal static async IAsyncEnumerable<SseItem<ReadOnlyMemory<byte>>> StreamAsync(SseConnection connection, byte[] connected, TimeSpan heartbeat,
        DateTimeOffset? expires, TimeProvider clock, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new(connected, "connected");
        var reader = connection.Queue.Reader;
        var minimumPeriod = TimeSpan.FromMilliseconds(1);
        if (heartbeat < minimumPeriod) heartbeat = minimumPeriod;
        using var timer = new PeriodicTimer(heartbeat, clock);
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<bool>? read = null, tick = null;
        var lastActivity = clock.GetTimestamp();
        try
        {
            while (expires is null || expires > clock.GetUtcNow())
            {
                // Keep the channel read pending across idle pings; a timeout is a normal timer signal.
                read ??= reader.WaitToReadAsync(pending.Token).AsTask();
                if (!read.IsCompleted)
                {
                    tick ??= timer.WaitForNextTickAsync(pending.Token).AsTask();
                    await Task.WhenAny(read, tick);
                }

                if (expires <= clock.GetUtcNow()) yield break;
                if (tick?.IsCompleted == true)
                {
                    if (!await tick) yield break;
                    tick = null;
                    // The queue may already contain data while the pending read's completion is being scheduled.
                    if (!read.IsCompleted && !reader.Completion.IsCompleted && !reader.TryPeek(out _))
                    {
                        var remaining = heartbeat - clock.GetElapsedTime(lastActivity);
                        if (remaining > TimeSpan.Zero)
                        {
                            timer.Period = remaining < minimumPeriod ? minimumPeriod : remaining;
                            continue;
                        }

                        lastActivity = clock.GetTimestamp();
                        // Rearm from the actual ping; variations in continuation scheduling must not skip the next tick.
                        timer.Period = heartbeat;
                        yield return new(ReadOnlyMemory<byte>.Empty, "ping");
                    }
                }

                if (!read.IsCompleted) continue;
                if (!await read)
                {
                    if (connection.RetryAfter is { } retry) yield return new(ReadOnlyMemory<byte>.Empty, "ping") { ReconnectionInterval = retry };
                    yield break;
                }
                read = null;

                while (reader.TryRead(out var data))
                {
                    if (expires <= clock.GetUtcNow()) yield break;
                    yield return new(data, "inertia");
                }
                lastActivity = clock.GetTimestamp();
                timer.Period = heartbeat;
            }
        }
        finally
        {
            await pending.CancelAsync();
        }
    }

    private static byte[] Connected(string id, List<string> refused)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("socketId", id);
            writer.WriteStartArray("refused");
            foreach (var key in refused) writer.WriteStringValue(key);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}
