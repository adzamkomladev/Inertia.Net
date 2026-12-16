using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Channels;
using Inertia.Net.Live.SignalR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.IntegrationTests;

/// <summary><c>Inertia.Net.Live.SignalR</c> end to end: a real hub connection subscribes, and <see cref="IInertiaLive"/> publishes.</summary>
public sealed class LiveSignalRTests
{
    private static readonly LiveEvent StatsChanged = new("StatsChanged", LiveChannel.Public("stats"));
    private static readonly LiveEvent OrderUpdated = new("OrderUpdated", LiveChannel.Private("orders.1"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_sixty_fifth_subscription_is_refused_and_unsubscribe_frees_a_slot()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();
        for (var index = 0; index < 64; index++)
        {
            Assert.True(await client.SubscribeAsync(LiveChannel.Public($"channel-{index}")));
        }

        Assert.True(await client.SubscribeAsync(LiveChannel.Public("channel-0"))); // an existing group consumes no extra slot
        Assert.False(await client.SubscribeAsync(LiveChannel.Public("one-too-many")));
        await client.Connection.InvokeAsync("Unsubscribe", "public", "channel-0", Ct);
        Assert.True(await client.SubscribeAsync(LiveChannel.Public("replacement")));
        Assert.False(await client.SubscribeAsync(LiveChannel.Public("one-too-many")));
        await using var other = await app.ConnectAsync();
        Assert.True(await other.SubscribeAsync(LiveChannel.Public("one-too-many"))); // each connection has its own cap
    }

    [Fact]
    public async Task Channel_names_are_limited_to_two_hundred_characters()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();
        Assert.True(await client.SubscribeAsync(LiveChannel.Public(new string('a', 200))));
        Assert.False(await client.SubscribeAsync(LiveChannel.Public(new string('a', 201))));
    }

    [Fact]
    public async Task Configured_limits_apply_and_unsubscribing_an_unknown_channel_does_not_free_capacity()
    {
        await using var app = await LiveApp.StartAsync(options =>
        {
            options.MaxSubscriptionsPerConnection = 2;
            options.MaxChannelNameLength = 8;
        });
        await using var client = await app.ConnectAsync();
        Assert.False(await client.SubscribeAsync(LiveChannel.Public("too-long!")));
        Assert.True(await client.SubscribeAsync(LiveChannel.Public("channel1")));
        Assert.True(await client.SubscribeAsync(LiveChannel.Public("channel2")));
        Assert.True(await client.SubscribeAsync(LiveChannel.Public("channel1")));
        await client.Connection.InvokeAsync("Unsubscribe", "public", "unknown", Ct);
        Assert.False(await client.SubscribeAsync(LiveChannel.Public("channel3")));
        await client.Connection.InvokeAsync("Unsubscribe", "public", "channel1", Ct);
        await client.Connection.InvokeAsync("Unsubscribe", "public", "channel1", Ct);
        Assert.True(await client.SubscribeAsync(LiveChannel.Public("channel3")));
        Assert.False(await client.SubscribeAsync(LiveChannel.Public("channel4")));
    }

    [Theory]
    [InlineData(0, 200, "MaxSubscriptionsPerConnection")]
    [InlineData(-1, 200, "MaxSubscriptionsPerConnection")]
    [InlineData(64, 0, "MaxChannelNameLength")]
    [InlineData(64, -1, "MaxChannelNameLength")]
    public async Task Nonpositive_limits_are_rejected_at_startup(int subscriptions, int nameLength, string option)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => LiveApp.StartAsync(options =>
        {
            options.MaxSubscriptionsPerConnection = subscriptions;
            options.MaxChannelNameLength = nameLength;
        }));
        Assert.Contains(option, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public async Task A_nonpositive_connection_lifetime_is_rejected_at_startup(int milliseconds)
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() =>
            LiveApp.StartAsync(options => options.MaxConnectionLifetime = TimeSpan.FromMilliseconds(milliseconds)));
        Assert.Contains("MaxConnectionLifetime", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_connection_is_aborted_after_its_lifetime_and_stays_open_without_one()
    {
        await using (var unlimited = await LiveApp.StartAsync())
        {
            await using var open = await unlimited.ConnectAsync();
            await Task.Delay(700, Ct);
            Assert.Equal(HubConnectionState.Connected, open.Connection.State);
        }

        var allowed = true;
        await using var app = await LiveApp.StartAsync(options =>
        {
            options.MaxConnectionLifetime = TimeSpan.FromMilliseconds(500);
            options.Authorize((_, channel, _) => ValueTask.FromResult(allowed && channel == OrderUpdated.Channel));
        });
        await using var client = await app.ConnectAsync();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Connection.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        Assert.True(await client.SubscribeAsync(OrderUpdated.Channel));
        allowed = false;
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(HubConnectionState.Disconnected, client.Connection.State);

        // The client reconnects and subscribes again, which authorizes its channels again.
        await using var again = await app.ConnectAsync();
        Assert.False(await again.SubscribeAsync(OrderUpdated.Channel));
        Assert.True(await again.SubscribeAsync(StatsChanged.Channel));
    }

    [Fact]
    public async Task Refused_subscriptions_do_not_consume_a_slot()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();
        for (var index = 0; index < 65; index++)
        {
            Assert.False(await client.SubscribeAsync(LiveChannel.Private($"orders.{index}")));
        }

        Assert.True(await client.SubscribeAsync(StatsChanged.Channel));
    }

    [Fact]
    public async Task Https_origin_on_http_with_the_same_host_warns_once_and_stays_forbidden()
    {
        using var logs = new LiveLogs();
        await using var app = await LiveApp.StartAsync(logs: logs);
        using var client = app.Server.CreateClient();
        for (var index = 0; index < 2; index++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/inertia-live/negotiate?negotiateVersion=1");
            request.Headers.Add("Origin", "https://localhost");
            using var response = await client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        var warning = Assert.Single(logs.Warnings);
        Assert.Contains("UseForwardedHeaders()", warning, StringComparison.Ordinal);
        Assert.Contains("AllowedOrigins", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_explicitly_allowed_https_origin_on_http_does_not_warn()
    {
        using var logs = new LiveLogs();
        await using var app = await LiveApp.StartAsync(options => options.AllowedOrigins.Add("https://localhost"), logs);
        using var client = app.Server.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/inertia-live/negotiate?negotiateVersion=1");
        request.Headers.Add("Origin", "https://localhost");
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(logs.Warnings);
    }

    [Fact]
    public async Task A_public_subscriber_receives_published_events_with_values()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();

        Assert.True(await client.SubscribeAsync(StatsChanged.Channel));
        await app.Live.PublishAsync(StatsChanged, new Dictionary<string, int> { ["stats.count"] = 3 }, cancellationToken: Ct);

        var (key, payload) = await client.NextAsync();
        Assert.Equal("public:stats", key);
        Assert.Equal("""{"__inertia":{"event":"StatsChanged","props":{"stats.count":3}}}""", payload.GetRawText());
    }

    [Fact]
    public async Task A_denied_repeat_subscription_stops_delivery_and_releases_the_slot()
    {
        var allowed = true;
        await using var app = await LiveApp.StartAsync(options =>
        {
            options.MaxSubscriptionsPerConnection = 1;
            options.Authorize((_, _, _) => ValueTask.FromResult(Volatile.Read(ref allowed)));
        });
        await using var client = await app.ConnectAsync();
        Assert.True(await client.SubscribeAsync(OrderUpdated.Channel));
        Volatile.Write(ref allowed, false);
        Assert.False(await client.SubscribeAsync(OrderUpdated.Channel));
        await app.Live.PublishAsync(OrderUpdated, cancellationToken: Ct);

        Assert.True(await client.SubscribeAsync(StatsChanged.Channel));
        await app.Live.PublishAsync(StatsChanged, cancellationToken: Ct);
        Assert.Equal("public:stats", (await client.NextAsync()).Key);
    }

    [Fact]
    public async Task Private_channels_are_denied_by_default()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();

        Assert.False(await client.SubscribeAsync(OrderUpdated.Channel));
        await app.Live.PublishAsync(OrderUpdated, cancellationToken: Ct);

        // The next message is the later public one: the refused channel delivered nothing.
        Assert.True(await client.SubscribeAsync(StatsChanged.Channel));
        await app.Live.PublishAsync(StatsChanged, cancellationToken: Ct);
        Assert.Equal("public:stats", (await client.NextAsync()).Key);
    }

    [Fact]
    public void A_typed_authorizer_is_created_per_scope_with_constructor_injection()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ScopedDependency>();
        services.AddInertiaLive().AddSignalR(o => o.Authorize<InjectedAuthorizer>());
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var a = Assert.IsType<InjectedAuthorizer>(first.ServiceProvider.GetRequiredService<ILiveChannelAuthorizer>());
        var b = Assert.IsType<InjectedAuthorizer>(second.ServiceProvider.GetRequiredService<ILiveChannelAuthorizer>());
        Assert.NotSame(a, b);
        Assert.Same(first.ServiceProvider.GetRequiredService<ScopedDependency>(), a.Dependency);
        Assert.Same(second.ServiceProvider.GetRequiredService<ScopedDependency>(), b.Dependency);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_hubs_explicit_policy_precedes_a_shared_authorizer(bool sharedFirst)
    {
        await using var app = await LiveApp.StartAsync(o => o.Authorize((_, _, _) => ValueTask.FromResult(false)),
            sharedFirst: sharedFirst);
        await using var client = await app.ConnectAsync();
        Assert.False(await client.SubscribeAsync(OrderUpdated.Channel));
    }

    private sealed class ScopedDependency;

    private sealed class InjectedAuthorizer(ScopedDependency dependency) : ILiveChannelAuthorizer
    {
        public ScopedDependency Dependency { get; } = dependency;

        public ValueTask<bool> AuthorizeAsync(HubCallerContext context, LiveChannel channel, CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    [Fact]
    public async Task A_custom_authorizer_allows_private_channels_and_can_cover_public_ones()
    {
        await using var app = await LiveApp.StartAsync(o =>
        {
            o.AuthorizePublicChannels = true;
            o.Authorize<OrdersOnly>();
        });
        await using var client = await app.ConnectAsync();

        Assert.True(await client.SubscribeAsync(OrderUpdated.Channel));
        Assert.False(await client.SubscribeAsync(LiveChannel.Private("orders.2")));
        Assert.False(await client.SubscribeAsync(StatsChanged.Channel));

        await app.Live.PublishAsync(OrderUpdated, cancellationToken: Ct);
        var (key, payload) = await client.NextAsync();
        Assert.Equal("private:orders.1", key);
        Assert.Equal("OrderUpdated", payload.GetProperty("__inertia").GetProperty("event").GetString());
    }

    [Fact]
    public async Task A_delegate_authorizer_sees_the_caller()
    {
        await using var app = await LiveApp.StartAsync(o => o.Authorize((context, channel, _) =>
            ValueTask.FromResult(channel.Name == $"users.{context.GetHttpContext()!.Request.Query["user"]}")));
        await using var client = await app.ConnectAsync("?user=7");

        Assert.True(await client.SubscribeAsync(LiveChannel.Private("users.7")));
        Assert.False(await client.SubscribeAsync(LiveChannel.Private("users.8")));
    }

    [Fact]
    public async Task Publishing_with_an_except_socket_id_skips_that_connection()
    {
        await using var app = await LiveApp.StartAsync();
        await using var publisher = await app.ConnectAsync();
        await using var other = await app.ConnectAsync();
        Assert.True(await publisher.SubscribeAsync(StatsChanged.Channel));
        Assert.True(await other.SubscribeAsync(StatsChanged.Channel));

        await app.Live.PublishAsync(StatsChanged, exceptSocketId: publisher.Connection.ConnectionId, cancellationToken: Ct);
        await app.Live.PublishAsync(new LiveEvent("Second", StatsChanged.Channel), cancellationToken: Ct);

        Assert.Equal("StatsChanged", Event((await other.NextAsync()).Payload));
        Assert.Equal("Second", Event((await other.NextAsync()).Payload));
        Assert.Equal("Second", Event((await publisher.NextAsync()).Payload)); // the first one never reached the publisher
    }

    [Fact]
    public async Task Unsubscribing_stops_delivery_and_unknown_types_are_refused()
    {
        await using var app = await LiveApp.StartAsync();
        await using var client = await app.ConnectAsync();

        Assert.False(await client.Connection.InvokeAsync<bool>("Subscribe", "secret", "stats", Ct));
        Assert.False(await client.Connection.InvokeAsync<bool>("Subscribe", "public", "", Ct));
        Assert.True(await client.SubscribeAsync(StatsChanged.Channel));
        await client.Connection.InvokeAsync("Unsubscribe", "public", "stats", Ct);
        await app.Live.PublishAsync(StatsChanged, cancellationToken: Ct);

        Assert.True(await client.SubscribeAsync(LiveChannel.Public("other")));
        await app.Live.PublishAsync(new LiveEvent("Other", LiveChannel.Public("other")), cancellationToken: Ct);
        Assert.Equal("public:other", (await client.NextAsync()).Key);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.OK)]
    [InlineData("http://localhost", HttpStatusCode.OK)]
    [InlineData("ws://localhost", HttpStatusCode.OK)]
    [InlineData("https://trusted.example", HttpStatusCode.OK)]
    [InlineData("https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost:8080", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    public async Task Negotiate_rejects_other_origins_and_needs_no_antiforgery_token(string? origin, HttpStatusCode expected)
    {
        await using var app = await LiveApp.StartAsync(o => o.AllowedOrigins.Add("https://trusted.example"));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/inertia-live/negotiate?negotiateVersion=1");
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        using var response = await app.Server.CreateClient().SendAsync(request, Ct);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Allowed_origins_changed_after_the_first_check_are_honored()
    {
        await using var app = await LiveApp.StartAsync(o => o.AllowedOrigins.Add("https://trusted.example"));
        var allowed = app.Server.Services.GetRequiredService<IOptions<InertiaLiveSignalROptions>>().Value.AllowedOrigins;
        async Task<HttpStatusCode> NegotiateAsync(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/inertia-live/negotiate?negotiateVersion=1");
            request.Headers.TryAddWithoutValidation("Origin", origin);
            using var response = await app.Server.CreateClient().SendAsync(request, Ct);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync("https://trusted.example"));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync("https://later.example"));
        allowed.Add("https://later.example");
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync("https://later.example"));
        allowed[0] = "https://other.example";
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync("https://trusted.example"));
    }

    [Fact]
    public async Task The_apps_own_hubs_still_serialize_their_types()
    {
        await using var app = await LiveApp.StartAsync();
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(app.Server.BaseAddress, "/echo"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
            })
            .Build();
        await connection.StartAsync(Ct);
        var echoed = await connection.InvokeAsync<EchoMessage>(nameof(EchoHub.Echo), new EchoMessage("hi", 2), Ct);
        Assert.Equal(new EchoMessage("hi", 2), echoed);
    }

    public sealed record EchoMessage(string Text, int Count);

    private sealed class EchoHub : Hub
    {
        public EchoMessage Echo(EchoMessage message) => message;
    }

    private static string? Event(JsonElement payload) => payload.GetProperty("__inertia").GetProperty("event").GetString();

    private sealed class OrdersOnly : ILiveChannelAuthorizer
    {
        public ValueTask<bool> AuthorizeAsync(HubCallerContext context, LiveChannel channel, CancellationToken cancellationToken) =>
            ValueTask.FromResult(channel == LiveChannel.Private("orders.1"));
    }

    private sealed class LiveApp(WebApplication app) : IAsyncDisposable
    {
        public TestServer Server { get; } = app.GetTestServer();

        public IInertiaLive Live { get; } = app.Services.GetRequiredService<IInertiaLive>();

        public static async Task<LiveApp> StartAsync(Action<InertiaLiveSignalROptions>? configure = null, LiveLogs? logs = null, bool? sharedFirst = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.WebHost.UseTestServer();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            if (logs is not null) builder.Logging.AddProvider(logs);
            builder.Services.AddInertia();
            builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
            if (sharedFirst is true) builder.Services.AddScoped<ILiveChannelAuthorizer, OrdersOnly>();
            builder.Services.AddInertiaLive().AddSignalR(configure);
            if (sharedFirst is false) builder.Services.AddScoped<ILiveChannelAuthorizer, OrdersOnly>();
            var app = builder.Build();
            app.UseInertia();
            app.UseInertiaAntiforgery(); // the hub is exempt: its origin check stands in for the token
            app.MapInertiaLiveHub();
            app.MapHub<EchoHub>("/echo").DisableAntiforgery();
            try
            {
                await app.StartAsync(Ct);
                return new LiveApp(app);
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }
        }

        public async Task<LiveClient> ConnectAsync(string query = "")
        {
            var connection = new HubConnectionBuilder()
                .WithUrl(new Uri(Server.BaseAddress, "/inertia-live" + query), o =>
                {
                    o.Transports = HttpTransportType.LongPolling;
                    o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                })
                .Build();
            var client = new LiveClient(connection);
            await connection.StartAsync(Ct);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class LiveClient : IAsyncDisposable
    {
        private readonly Channel<(string Key, JsonElement Payload)> _received = Channel.CreateUnbounded<(string, JsonElement)>();

        public LiveClient(HubConnection connection)
        {
            Connection = connection;
            connection.On<string, JsonElement>(InertiaLiveHub.ClientMethod, (key, payload) => _received.Writer.TryWrite((key, payload)));
        }

        public HubConnection Connection { get; }

        public Task<bool> SubscribeAsync(LiveChannel channel) => Connection.InvokeAsync<bool>("Subscribe", channel.TypeName, channel.Name, Ct);

        public async Task<(string Key, JsonElement Payload)> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await _received.Reader.ReadAsync(timeout.Token);
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }

    private sealed class LiveLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Warnings { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose() { }

        private sealed class Logger(LiveLogs owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning && category.StartsWith("Inertia.Net.Live.SignalR", StringComparison.Ordinal))
                {
                    owner.Warnings.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}

/// <summary>A backplane resync aborts the SignalR connections over a spread, not all at once.</summary>
public sealed class LiveSignalRResyncTests
{
    [Fact]
    public async Task A_resync_aborts_every_connection_spread_over_ten_seconds()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var services = new ServiceCollection().AddSingleton<TimeProvider>(clock).BuildServiceProvider();
        var connections = new SignalRLiveConnections();
        var contexts = Enumerable.Range(0, 50).Select(i => new FakeCaller($"c{i}")).ToArray();
        foreach (var context in contexts) connections.Add(context);
        var transport = new SignalRLiveTransport(null!, connections, services, Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);

        await transport.ResyncAsync(TestContext.Current.CancellationToken);
        Assert.True(contexts.Count(c => c.Aborted) < contexts.Length / 2);

        clock.Advance(SignalRLiveTransport.ResyncSpread);
        for (var i = 0; i < 100 && contexts.Any(c => !c.Aborted); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.All(contexts, c => Assert.True(c.Aborted));
    }

    // A group send that never completes (a client that stopped reading) must not hold the relay's next delivery.
    [Fact]
    public async Task A_delivery_does_not_wait_for_a_stalled_group_send()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var stalled = new TaskCompletionSource();
        var hub = new StalledHub(stalled.Task);
        var transport = new SignalRLiveTransport(hub, new SignalRLiveConnections(), services, Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);
        var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("stall")), JsonDocument.Parse("{}").RootElement);

        Assert.True(transport.DeliverAsync(message, TestContext.Current.CancellationToken).IsCompleted);
        Assert.Equal(1, hub.Sends);
        stalled.SetException(new IOException("gone")); // a later failure is observed, not thrown
    }

    private sealed class StalledHub(Task send) : IHubContext<InertiaLiveHub>
    {
        private readonly StalledClients _clients = new(send);
        public int Sends => _clients.Sends;
        public IHubClients Clients => _clients;
        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class StalledClients(Task send) : IHubClients, IClientProxy
    {
        public int Sends;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) { Sends++; return send; }
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Client(string connectionId) => this;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => this;
        public IClientProxy Group(string groupName) => this;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => this;
        public IClientProxy User(string userId) => this;
        public IClientProxy Users(IReadOnlyList<string> userIds) => this;
    }

    private sealed class FakeCaller(string id) : Microsoft.AspNetCore.SignalR.HubCallerContext
    {
        private readonly CancellationTokenSource _aborted = new();
        public bool Aborted => _aborted.IsCancellationRequested;
        public override string ConnectionId => id;
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => null;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override Microsoft.AspNetCore.Http.Features.IFeatureCollection Features { get; } = new Microsoft.AspNetCore.Http.Features.FeatureCollection();
        public override CancellationToken ConnectionAborted => _aborted.Token;
        public override void Abort() => _aborted.Cancel();
    }
}
