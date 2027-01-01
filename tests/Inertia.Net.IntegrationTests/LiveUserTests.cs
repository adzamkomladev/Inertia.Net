using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Inertia.Net.Live.SignalR;
using Inertia.Net.Live.Sse;
using Inertia.Net.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.IntegrationTests;

/// <summary>Live connections of signed-in users: ending them, who is present, and a refreshed sign-in.</summary>
public sealed class LiveUserTests
{
    private static readonly LiveChannel Orders = LiveChannel.Private("orders");
    private static readonly LiveChannel Room = LiveChannel.Presence("room");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The bearer token is "user" or "user.channel.channel": the private channels the user may join.
    private sealed class TokenHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        private static readonly DateTimeOffset Expires = DateTimeOffset.UtcNow.AddHours(1);

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header) || header.Parameter is not { } token) return Task.FromResult(AuthenticateResult.NoResult());
            var parts = token.Split('.');
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, parts[0]), .. parts.Skip(1).Select(c => new Claim("channel", c))], Scheme.Name);
            // Expiry belongs to the token. A delayed poll carrying the original token must be older than
            // the refreshed sign-in, even if the poll reaches authentication after the refresh request.
            var expires = token == "alice.orders.room" ? Expires.AddMinutes(-5) : Expires;
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), new() { ExpiresUtc = expires }, Scheme.Name)));
        }
    }

    private static async Task<SignalRTestHost> HostAsync(FakeBackplane backplane, Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddAuthentication("token").AddScheme<AuthenticationSchemeOptions, TokenHandler>("token", null);
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddPresence()
            .AddSse(o => o.Authorize((caller, channel, _) => ValueTask.FromResult(caller.User!.HasClaim("channel", channel.Name))))
            .AddSignalR(o =>
            {
                o.Authorize((caller, channel, _) => ValueTask.FromResult(caller.User!.HasClaim("channel", channel.Name)));
#if NET11_0_OR_GREATER
                o.ConfigureConnections = static c => c.EnableAuthenticationRefresh = true;
#endif
            });
        builder.Services.AddSingleton<IInertiaLiveBackplane>(backplane);
        configure?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseAuthentication();
        app.MapInertiaLiveSse("/sse");
        app.MapInertiaLiveHub("/hub");
        await app.StartAsync(Ct);
        return new SignalRTestHost(app);
    }

    // Completes when the server ends the stream; an abort surfaces as an exception.
    private static async Task<(HttpResponseMessage Response, Task Ended)> OpenStreamAsync(SignalRTestHost app, string token, LiveChannel channel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/sse?channel=" + channel.Key) { Headers = { Authorization = new("Bearer", token) } };
        var response = await app.Server.CreateClient().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        response.EnsureSuccessStatusCode();
        var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        while (await reader.ReadLineAsync(Ct) is { } line && !line.StartsWith("data: ", StringComparison.Ordinal)) { }
        return (response, Drain());

        async Task Drain()
        {
            try
            {
                while (await reader.ReadLineAsync(Ct) is not null) { }
            }
            catch (Exception error) when (error is IOException or OperationCanceledException && !Ct.IsCancellationRequested) { }
        }
    }

    private static async Task<(HubConnection Hub, Task Closed)> ConnectHubAsync(SignalRTestHost app, Func<string> token)
    {
        var server = app.Server;
        var hub = new HubConnectionBuilder().WithUrl(new Uri(server.BaseAddress, "/hub"), o =>
        {
            o.Transports = HttpTransportType.LongPolling;
            o.HttpMessageHandlerFactory = _ => server.CreateHandler();
            o.AccessTokenProvider = () => Task.FromResult<string?>(token());
        }).Build();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await hub.StartAsync(Ct);
        return (hub, closed.Task);
    }

    private static Task<bool> SubscribeAsync(HubConnection hub, LiveChannel channel) => hub.InvokeAsync<bool>("Subscribe", channel.TypeName, channel.Name, Ct);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the backplane is down: this instance's own connections still end
    public async Task Disconnecting_a_user_ends_their_streams_and_hub_connections_on_every_instance_and_nobody_elses(bool backplaneDown)
    {
        var backplane = new FakeBackplane();
        await using var a = await HostAsync(backplane);
        await using var b = await HostAsync(backplane);
        var (_, streamA) = await OpenStreamAsync(a, "alice.orders", Orders);
        var (_, otherTab) = await OpenStreamAsync(a, "alice.orders", Orders);
        var (_, streamB) = await OpenStreamAsync(b, "alice.orders", Orders);
        var (_, bob) = await OpenStreamAsync(a, "bob.orders", Orders);
        var (hubA, closedA) = await ConnectHubAsync(a, () => "alice");
        var (hubTab, closedTab) = await ConnectHubAsync(a, () => "alice");
        await using var tab = hubTab;
        var (hubB, closedB) = await ConnectHubAsync(b, () => "alice");
        var (hubBob, _) = await ConnectHubAsync(b, () => "bob");
        await using var _1 = hubA;
        await using var _2 = hubB;
        await using var _3 = hubBob;
        // StartAsync can finish before the server registers the hub. A disconnect during
        // registration deliberately closes any pending sign-in, even for the other user.
        foreach (var connection in new[] { hubA, hubTab, hubB, hubBob })
            Assert.True(await SubscribeAsync(connection, LiveChannel.Public("ready")));

        if (backplaneDown) backplane.PublishFailure = new IOException("down");
        var live = a.Services.GetRequiredService<IInertiaLive>();
        if (backplaneDown) await Assert.ThrowsAsync<IOException>(() => live.DisconnectAsync("alice", Ct).AsTask());
        else await live.DisconnectAsync("alice", Ct);

        Task[] ended = backplaneDown ? [streamA, closedA, otherTab, closedTab] : [streamA, closedA, otherTab, closedTab, streamB, closedB];
        await Task.WhenAll(ended).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        if (backplaneDown)
        {
            Assert.False(streamB.IsCompleted);
            Assert.Equal(HubConnectionState.Connected, hubB.State);
        }

        Assert.False(bob.IsCompleted);
        Assert.True(await hubBob.InvokeAsync<bool>("Subscribe", "public", "stats", Ct));
    }

    [Fact]
    public async Task A_stream_authorized_before_its_user_was_disconnected_does_not_stay_open()
    {
        var authorizing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await HostAsync(new FakeBackplane(), s => s.Configure<InertiaLiveSseOptions>(o => o.Authorize(async (_, _, _) =>
        {
            authorizing.TrySetResult();
            await release.Task;
            return true;
        })));
        var opening = OpenStreamAsync(app, "alice", Orders);
        await authorizing.Task.WaitAsync(Ct);
        await app.Services.GetRequiredService<IInertiaLive>().DisconnectAsync("alice", Ct);
        release.SetResult();
        var (_, ended) = await opening;
        await ended.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task Presence_lists_the_users_of_both_transports_on_every_instance()
    {
        var backplane = new FakeBackplane();
        await using var a = await HostAsync(backplane);
        await using var b = await HostAsync(backplane);
        using var stream = (await OpenStreamAsync(a, "alice.room", Room)).Response;
        var (hub, _) = await ConnectHubAsync(b, () => "bob.room");
        await using var _1 = hub;
        var told = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<string, System.Text.Json.JsonElement>(InertiaLiveHub.ClientMethod, (_, payload) => told.TrySetResult(payload.GetProperty("__inertia").GetProperty("event").GetString()!));
        Assert.True(await SubscribeAsync(hub, Room));

        foreach (var app in new[] { a, b })
        {
            var presence = app.Services.GetRequiredService<IInertiaLivePresence>();
            while (!presence.Members("room").SequenceEqual(["alice", "bob"])) await Task.Delay(50, Ct);
        }

        Assert.Equal(LiveEvent.PresenceChanged("room").Name, await told.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

#if NET11_0_OR_GREATER
    [Fact]
    public async Task A_refreshed_sign_in_leaves_the_channels_it_may_no_longer_receive()
    {
        await using var app = await HostAsync(new FakeBackplane());
        var token = "alice.orders.room";
        var (hub, _) = await ConnectHubAsync(app, () => token);
        await using var _1 = hub;
        Assert.True(await SubscribeAsync(hub, Orders));
        Assert.True(await SubscribeAsync(hub, Room));

        token = "alice.room";
        await hub.RefreshAuthenticationAsync(Ct);

        var connections = app.Services.GetRequiredService<SignalRLiveConnections>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (connections.Members(Orders.Key).Length > 0 && DateTime.UtcNow < deadline) await Task.Delay(20, Ct);
        Assert.Empty(connections.Members(Orders.Key));
        Assert.Single(connections.Members(Room.Key));
        Assert.False(await SubscribeAsync(hub, Orders));
        Assert.Equal(HubConnectionState.Connected, hub.State);
    }
#endif
}
