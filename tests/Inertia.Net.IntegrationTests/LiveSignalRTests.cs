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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Invalid_logical_connection_limits_fail_at_startup(bool perClient)
    {
        await Assert.ThrowsAsync<OptionsValidationException>(() => LiveApp.StartAsync(o =>
        {
            if (perClient) o.MaxConnectionsPerClient = 0;
            else o.MaxConnections = -1;
        }));
    }

    [Fact]
    public async Task Hub_admission_counts_logical_connections_and_refuses_a_second_anonymous_client()
    {
        await using var app = await LiveApp.StartAsync(o => o.MaxConnectionsPerClient = 1);
        var factory = app.Services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        var refusal = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Scope == factory && instrument.Name == "inertia.live.signalr.refused")
                source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => refusal.TrySetResult(tags[0].Value as string));
        listener.Start();
        await using var first = await app.ConnectAsync();
        Assert.True(await first.SubscribeAsync(StatsChanged.Channel));
        await using var other = await app.ConnectAsync();
        Assert.Equal("client", await refusal.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        var registry = app.Services.GetRequiredService<SignalRLiveConnections>();
        Assert.Single(registry.All);
        Assert.True(await first.SubscribeAsync(LiveChannel.Public("second")));
    }

    [Fact]
    public async Task Long_polling_disconnect_cleans_up_after_the_request_scope_ends()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSignalR(o =>
        {
            o.MaxConnectionLifetime = TimeSpan.FromMinutes(5);
            o.MaxConnections = 1;
            o.MaxConnectionsPerClient = 1;
        });
        var probe = new DisconnectProbe();
        builder.Services.AddSignalR().AddHubOptions<InertiaLiveHub>(o => o.AddFilter(probe));
        await using var app = builder.Build();
        app.MapInertiaLiveHub();
        await app.StartAsync(Ct);

        var connections = app.Services.GetRequiredService<SignalRLiveConnections>();
        await using (var client = new HubConnectionBuilder()
            .WithUrl(app.Urls.Single() + "/inertia-live", o => o.Transports = HttpTransportType.LongPolling)
            .Build())
        {
            await client.StartAsync(Ct);
            Assert.True(await client.InvokeAsync<bool>("Subscribe", "public", "stats", Ct));
            Assert.Single(connections.Members("public:stats"));
        }

        await probe.Completed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Empty(connections.All);
        Assert.Empty(connections.Members("public:stats"));
        await app.StopAsync(Ct);
    }

    private sealed class DisconnectProbe : IHubFilter
    {
        public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
        {
            // Model the last poll ending before disconnect dispatch while the host is still running.
            var http = context.Context.GetHttpContext()!;
            var original = http.RequestServices;
            try
            {
                using (var scope = context.ServiceProvider.CreateScope()) http.RequestServices = scope.ServiceProvider;
                await next(context, exception);
                Completed.SetResult();
            }
            catch (Exception error)
            {
                Completed.SetException(error);
                throw;
            }
            finally
            {
                http.RequestServices = original;
            }
        }
    }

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
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        await using (var unlimited = await LiveApp.StartAsync(clock: clock))
        {
            await using var open = await unlimited.ConnectAsync();
            Assert.True(await open.SubscribeAsync(StatsChanged.Channel));
            clock.Advance(TimeSpan.FromMilliseconds(700));
            Assert.Equal(HubConnectionState.Connected, open.Connection.State);
        }

        var allowed = true;
        await using var app = await LiveApp.StartAsync(options =>
        {
            options.MaxConnectionLifetime = TimeSpan.FromMilliseconds(500);
            options.Authorize((_, channel, _) => ValueTask.FromResult(allowed && channel == OrderUpdated.Channel));
        }, clock: clock);
        await using var client = await app.ConnectAsync();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Connection.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        Assert.True(await client.SubscribeAsync(OrderUpdated.Channel));
        allowed = false;
        clock.Advance(TimeSpan.FromMilliseconds(500));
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

    private sealed class LiveApp(WebApplication app) : SignalRTestHost(app)
    {
        public IInertiaLive Live { get; } = app.Services.GetRequiredService<IInertiaLive>();

        public static async Task<LiveApp> StartAsync(Action<InertiaLiveSignalROptions>? configure = null, LiveLogs? logs = null, bool? sharedFirst = null, TimeProvider? clock = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.WebHost.UseTestServer();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            if (logs is not null) builder.Logging.AddProvider(logs);
            if (clock is not null) builder.Services.AddSingleton(clock);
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
    public void Logical_connection_limits_are_per_client_and_per_instance_and_release_once()
    {
        var registry = new SignalRLiveConnections();
        var limits = new InertiaLiveSignalROptions { MaxConnections = 2, MaxConnectionsPerClient = 1 };
        var first = new FakeCaller("a", "user");
        var otherTab = new FakeCaller("b", "user");
        var anonymous = new FakeCaller("c");
        Assert.True(registry.Add(first, limits));
        Assert.False(registry.Add(otherTab, limits));
        Assert.True(registry.Add(anonymous, limits));
        Assert.False(registry.Add(new FakeCaller("d", "other"), limits));
        registry.Remove(first);
        registry.Remove(first);
        Assert.False(registry.Add(new FakeCaller("e"), limits));
        Assert.True(registry.Add(otherTab, limits));
        registry.Remove(otherTab);
        registry.Remove(anonymous);
        Assert.Empty(registry.All);
    }

    [Fact]
    public void Shared_reservations_cannot_overlap()
    {
        var registry = new SignalRLiveConnections();
        var caller = new FakeCaller("a");
        Assert.True(registry.Add(caller));
        registry.Join(caller, "public:test");
        var member = Assert.Single(registry.Members("public:test"));
        Assert.True(member.TryReserveIdle(20));
        Assert.False(member.TryReserveIdle(20));
        Assert.Equal(20, member.QueuedBytes);
        member.Release(20);
        Assert.Equal(0, member.QueuedBytes);
    }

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

    // A send that never completes (a client that stopped reading) must not hold the relay's next delivery.
    [Fact]
    public async Task A_delivery_does_not_wait_for_a_stalled_send()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var stalled = new TaskCompletionSource();
        var hub = new StalledHub(stalled.Task);
        var connections = new SignalRLiveConnections();
        var caller = new FakeCaller("c");
        connections.Add(caller);
        connections.Join(caller, "public:stall");
        var transport = new SignalRLiveTransport(hub, connections, services, Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);
        var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("stall")), JsonDocument.Parse("{}").RootElement);

        Assert.True(transport.DeliverAsync(message, TestContext.Current.CancellationToken).IsCompleted);
        Assert.Equal(1, hub.Sends);
        stalled.SetException(new IOException("gone")); // a later failure is observed, not thrown
    }

    [Fact]
    public async Task A_connection_past_its_queue_limits_is_aborted_and_the_others_keep_receiving()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var stalled = new TaskCompletionSource();
        var hub = new StalledHub(stalled.Task, healthy: "fast");
        var connections = new SignalRLiveConnections();
        var (slow, fast, other) = (new FakeCaller("slow"), new FakeCaller("fast"), new FakeCaller("other"));
        foreach (var caller in new[] { slow, fast, other })
        {
            connections.Add(caller);
            connections.Join(caller, "public:stall");
        }

        var payload = JsonDocument.Parse("""{"v":"0123456789"}""").RootElement; // 18 bytes
        var transport = new SignalRLiveTransport(hub, connections, services,
            Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions { MaxQueuedEvents = 4, MaxQueuedBytes = 1024 }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);
        var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("stall")), payload);
        for (var i = 0; i < 4; i++) await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.False(slow.Aborted);
        await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.True(slow.Aborted);
        Assert.True(other.Aborted);
        Assert.False(fast.Aborted);
        // The first event found every connection idle and went to the group; the stalled ones then put the channel on separate sends.
        Assert.Equal(1, hub.GroupSends);
        Assert.Equal(4, hub.SendsTo("fast"));
        Assert.Equal(3, hub.SendsTo("slow"));
        await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(3, hub.SendsTo("slow")); // nothing more is queued for it while it closes
        Assert.Equal(5, hub.SendsTo("fast"));

        // Completed sends free the budget, so a client that catches up is not aborted.
        var catching = new FakeCaller("catching");
        connections.Add(catching);
        connections.Join(catching, "public:stall");
        stalled.SetResult();
        for (var i = 0; i < 20; i++) await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.False(catching.Aborted);

        // A byte budget smaller than one event aborts on that event.
        var small = new SignalRLiveTransport(hub, connections, services,
            Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions { MaxQueuedBytes = 15 }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);
        await small.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.True(catching.Aborted);
    }

    [Fact]
    public async Task A_group_send_does_not_charge_the_excluded_socket()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var pending = new TaskCompletionSource();
        var connections = new SignalRLiveConnections();
        foreach (var id in new[] { "a", "b", "c" })
        {
            var caller = new FakeCaller(id);
            connections.Add(caller);
            connections.Join(caller, "public:shared");
        }
        var transport = new SignalRLiveTransport(new StalledHub(pending.Task), connections, services,
            Options.Create(new InertiaLiveSignalROptions()), Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);
        var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("shared")), JsonDocument.Parse("{}").RootElement, "b");
        await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        var members = connections.Members("public:shared");
        foreach (var member in members) Assert.Equal(member.Context.ConnectionId == "b" ? 0 : 2, member.QueuedBytes);
        pending.SetResult();
        Assert.All(members, member => Assert.Equal(0, member.QueuedBytes));
    }

    [Fact]
    public async Task Idle_subscribers_share_one_send_and_get_their_budget_back()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var hub = new StalledHub(Task.CompletedTask);
        var connections = new SignalRLiveConnections();
        FakeCaller[] callers = [new("a"), new("b"), new("c")];
        foreach (var caller in callers)
        {
            connections.Add(caller);
            connections.Join(caller, "public:shared");
        }

        var payload = JsonDocument.Parse("""{"v":"0123456789"}""").RootElement;
        var message = new LiveMessage(new LiveEvent("Changed", LiveChannel.Public("shared")), payload);
        SignalRLiveTransport Transport(int events, long bytes) => new(hub, connections, services,
            Microsoft.Extensions.Options.Options.Create(new InertiaLiveSignalROptions { MaxQueuedEvents = events, MaxQueuedBytes = bytes }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SignalRLiveTransport>.Instance);

        var transport = Transport(2, 1024);
        for (var i = 0; i < 10; i++) await transport.DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(10, hub.GroupSends);
        Assert.Equal(10, hub.Sends);
        // A held shared reservation must leave room for the next event, so tight limits keep separate sends.
        await Transport(1, 1024).DeliverAsync(message, TestContext.Current.CancellationToken);
        await Transport(4, 20).DeliverAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(10, hub.GroupSends);
        Assert.Equal(16, hub.Sends);
        Assert.DoesNotContain(callers, c => c.Aborted);
    }

    private sealed class StalledHub(Task send, string? healthy = null) : IHubContext<InertiaLiveHub>
    {
        private readonly StalledClients _clients = new(send, healthy);
        public int Sends => _clients.Sends;
        public int GroupSends => _clients.GroupSends;
        public int SendsTo(string id) => _clients.PerConnection.GetValueOrDefault(id);
        public IHubClients Clients => _clients;
        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class StalledClients(Task send, string? healthy) : IHubClients, IClientProxy
    {
        public int Sends;
        public int GroupSends;
        public Dictionary<string, int> PerConnection { get; } = [];
        private string? _target;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Sends++;
            if (_target is not null) PerConnection[_target] = PerConnection.GetValueOrDefault(_target) + 1;
            else GroupSends++;
            return _target is not null && _target == healthy ? Task.CompletedTask : send;
        }

        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => this;
        public IClientProxy Client(string connectionId)
        {
            _target = connectionId;
            return this;
        }

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => this;
        public IClientProxy Group(string groupName)
        {
            _target = null;
            return this;
        }

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Group(groupName);
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => this;
        public IClientProxy User(string userId) => this;
        public IClientProxy Users(IReadOnlyList<string> userIds) => this;
    }

    private sealed class FakeCaller(string id, string? user = null) : Microsoft.AspNetCore.SignalR.HubCallerContext
    {
        private readonly CancellationTokenSource _aborted = new();
        public bool Aborted => _aborted.IsCancellationRequested;
        public override string ConnectionId => id;
        public override string? UserIdentifier => user;
        public override ClaimsPrincipal? User => null;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override Microsoft.AspNetCore.Http.Features.IFeatureCollection Features { get; } = new Microsoft.AspNetCore.Http.Features.FeatureCollection();
        public override CancellationToken ConnectionAborted => _aborted.Token;
        public override void Abort() => _aborted.Cancel();
    }
}

/// <summary>A hub client that keeps its connection alive but stops reading, over a real WebSocket.</summary>
public sealed class LiveSignalRBackpressureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_client_that_stops_reading_is_aborted_while_a_reading_client_gets_every_event()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSignalR();
        await using var app = builder.Build();
        app.UseWebSockets();
        app.MapInertiaLiveHub();
        await app.StartAsync(Ct);
        var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();

        // The stalled client: the SignalR JSON handshake and a subscription by hand, then only pings, never a read.
        using var stalled = new System.Net.WebSockets.ClientWebSocket();
        await stalled.ConnectAsync(new Uri(address.Replace("http", "ws", StringComparison.Ordinal) + "/inertia-live"), Ct);
        async Task SendAsync(string text) =>
            await stalled.SendAsync(System.Text.Encoding.UTF8.GetBytes(text + "\u001e"), System.Net.WebSockets.WebSocketMessageType.Text, true, Ct);
        var buffer = new byte[4096];
        await SendAsync("""{"protocol":"json","version":1}""");
        await stalled.ReceiveAsync(buffer, Ct);
        await SendAsync("""{"type":1,"invocationId":"1","target":"Subscribe","arguments":["public","stats"]}""");
        await stalled.ReceiveAsync(buffer, Ct);
        using var stopPinging = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var pinging = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await SendAsync("""{"type":6}""");
                    await Task.Delay(500, stopPinging.Token);
                }
            }
            catch (Exception)
            {
                // Aborted by the server, or the test ended.
            }
        }, Ct);

        var received = new ConcurrentQueue<int>();
        var count = 0;
        const int events = 2000, batch = 100;
        await using var reader = new HubConnectionBuilder().WithUrl(address + "/inertia-live", o => o.Transports = HttpTransportType.WebSockets).Build();
        reader.On<string, JsonElement>(InertiaLiveHub.ClientMethod, (_, payload) =>
        {
            received.Enqueue(payload.GetProperty("__inertia").GetProperty("props").GetProperty("n").GetInt32());
            Interlocked.Increment(ref count);
        });
        await reader.StartAsync(Ct);
        Assert.True(await reader.InvokeAsync<bool>("Subscribe", "public", "stats", Ct));

        var connections = app.Services.GetRequiredService<SignalRLiveConnections>();
        Assert.Equal(2, connections.All.Count());
        Assert.Equal(2, connections.Members("public:stats").Length);
        var live = app.Services.GetRequiredService<IInertiaLive>();
        var value = new string('x', 16 * 1024);
        // In batches the reading client keeps up with (1.6 MB each, within its 4 MiB budget); the stalled one falls behind for good.
        for (var i = 0; i < events; i++)
        {
            await live.PublishAsync(new LiveEvent("E", LiveChannel.Public("stats")), new Dictionary<string, object> { ["n"] = i, ["v"] = value }, cancellationToken: Ct);
            if ((i + 1) % batch != 0) continue;
            for (var wait = 0; wait < 600 && Volatile.Read(ref count) < i + 1; wait++) await Task.Delay(50, Ct);
        }

        Assert.Equal(Enumerable.Range(0, events), received);
        Assert.Equal(HubConnectionState.Connected, reader.State);
        // Without a bound the stalled connection held every event (about 16 KB each) for as long as it kept pinging.
        // SignalR can defer OnDisconnected until the stalled socket closes. Check the abort directly.
        Assert.Equal(reader.ConnectionId, Assert.Single(connections.All, c => !c.ConnectionAborted.IsCancellationRequested).ConnectionId);
        await stopPinging.CancelAsync();
        stalled.Abort();
        await pinging;
        await reader.StopAsync(Ct);
        await app.StopAsync(Ct);
    }
}
