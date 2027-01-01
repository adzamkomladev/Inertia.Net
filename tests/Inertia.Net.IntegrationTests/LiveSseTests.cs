using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Inertia.Net.Live.Sse;
using Inertia.Net.Live.SignalR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.IntegrationTests;

/// <summary><c>Inertia.Net.Live.Sse</c> end to end: a stream request names its channels, and <see cref="IInertiaLive"/> publishes.</summary>
public sealed class LiveSseTests
{
    private static readonly LiveEvent StatsChanged = new("StatsChanged", LiveChannel.Public("stats"));
    private static readonly LiveEvent OrderUpdated = new("OrderUpdated", LiveChannel.Private("orders.1"));
    private static readonly LiveEvent Unrelated = new("Unrelated", LiveChannel.Public("other"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<WebApplication> StartAsync(Action<InertiaLiveSseOptions>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSse(o =>
        {
            o.Authorize((_, channel, _) => ValueTask.FromResult(channel == OrderUpdated.Channel));
            configure?.Invoke(o);
        });
        var app = builder.Build();
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);
        return app;
    }

    private sealed class Stream(HttpResponseMessage response, StreamReader reader) : IAsyncDisposable
    {
        public HttpResponseMessage Response { get; } = response;

        public string? LastEventId { get; private set; }

        public int? Retry { get; private set; }

        public async Task<(string Event, string Data)> NextAsync(bool skipPings = true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (true)
            {
                string? type = null, data = null;
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(timeout.Token)))
                {
                    if (line.StartsWith("event: ", StringComparison.Ordinal)) type = line[7..];
                    else if (line.StartsWith("data: ", StringComparison.Ordinal)) data = line[6..];
                    else if (line.StartsWith("id: ", StringComparison.Ordinal)) LastEventId = line[4..];
                    else if (line.StartsWith("retry: ", StringComparison.Ordinal)) Retry = int.Parse(line[7..], System.Globalization.CultureInfo.InvariantCulture);
                }

                if (line is null) throw new EndOfStreamException();
                if (type is null) continue;
                if (skipPings && type == "ping") continue;
                return (type, data ?? "");
            }
        }

        public ValueTask DisposeAsync()
        {
            reader.Dispose();
            Response.Dispose();
            return default;
        }
    }

    private static async Task<Stream> OpenAsync(WebApplication app, string query, string? origin = null, string? lastEventId = null, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/inertia-live" + query);
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (origin is not null) request.Headers.Add("Origin", origin);
        if (lastEventId is not null) request.Headers.Add("Last-Event-ID", lastEventId);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        var response = await app.GetTestClient().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        return new Stream(response, new StreamReader(await response.Content.ReadAsStreamAsync(Ct)));
    }

    // The id a stream sends with a frame: the frame's shared part and the stream's token.
    private static string IdOf(SseConnection connection, byte[] frame) =>
        System.Text.Encoding.ASCII.GetString([.. frame, .. connection.IdSuffix]).Split('\n').Single(l => l.StartsWith("id: ", StringComparison.Ordinal))[4..];

    [Fact]
    public async Task A_stream_gets_its_authorized_channels_events_and_a_socket_id_the_publisher_can_leave_out()
    {
        await using var app = await StartAsync();
        await using var stream = await OpenAsync(app, "?channel=public:stats&channel=private:orders.1&channel=private:orders.2&channel=nope:x");
        Assert.Equal(HttpStatusCode.OK, stream.Response.StatusCode);
        Assert.Equal("text/event-stream", stream.Response.Content.Headers.ContentType?.MediaType);

        var (type, data) = await stream.NextAsync();
        Assert.Equal("connected", type);
        var connected = JsonNode.Parse(data)!;
        var socketId = connected["socketId"]!.GetValue<string>();
        Assert.Equal(32, socketId.Length);
        Assert.Equal(["private:orders.2", "nope:x"], connected["refused"]!.AsArray().Select(n => n!.GetValue<string>()));

        var live = app.Services.GetRequiredService<IInertiaLive>();
        await live.PublishAsync(Unrelated, cancellationToken: Ct);
        await live.PublishAsync(StatsChanged, exceptSocketId: socketId, cancellationToken: Ct);
        await live.PublishAsync(OrderUpdated, new Dictionary<string, int> { ["total"] = 3 }, cancellationToken: Ct);

        (type, data) = await stream.NextAsync();
        Assert.Equal("inertia", type);
        var message = JsonNode.Parse(data)!;
        Assert.Equal("private:orders.1", message["channel"]!.GetValue<string>());
        Assert.Equal("OrderUpdated", message["payload"]!["__inertia"]!["event"]!.GetValue<string>());
        Assert.Equal(3, message["payload"]!["__inertia"]!["props"]!["total"]!.GetValue<int>());

        await live.PublishAsync(StatsChanged, cancellationToken: Ct);
        Assert.Equal("public:stats", JsonNode.Parse((await stream.NextAsync()).Data)!["channel"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_idle_stream_gets_pings()
    {
        await using var app = await StartAsync(o => o.HeartbeatInterval = TimeSpan.FromMilliseconds(50));
        await using var stream = await OpenAsync(app, "?channel=public:stats");
        Assert.Equal("connected", (await stream.NextAsync()).Event);
        Assert.Equal("ping", (await stream.NextAsync(skipPings: false)).Event);
    }

    [Fact]
    public async Task Another_origin_and_too_many_channels_are_refused()
    {
        await using var app = await StartAsync(o => o.MaxSubscriptionsPerConnection = 2);
        await using (var other = await OpenAsync(app, "?channel=public:stats", origin: "https://evil.example"))
            Assert.Equal(HttpStatusCode.Forbidden, other.Response.StatusCode);
        await using (var many = await OpenAsync(app, "?channel=public:a&channel=public:b&channel=public:c"))
            Assert.Equal(HttpStatusCode.BadRequest, many.Response.StatusCode);
    }

    [Fact]
    public async Task A_connection_that_falls_behind_is_closed_so_its_client_reconnects()
    {
        await using var app = await StartAsync(o => o.MaxQueuedEvents = 1);
        var connections = app.Services.GetRequiredService<SseLiveConnections>();
        var connection = new SseConnection("slow", ["public:stats"], 1);
        connections.Add(connection);
        var live = app.Services.GetRequiredService<IInertiaLive>();
        await live.PublishAsync(StatsChanged, cancellationToken: Ct);
        await live.PublishAsync(StatsChanged, cancellationToken: Ct);
        Assert.True(connection.Queue.Reader.Completion.IsCompleted || connection.Queue.Reader.Count == 1);
        Assert.True(connection.Queue.Reader.TryRead(out _));
        await connection.Queue.Reader.Completion.WaitAsync(Ct);
    }

    [Fact]
    public async Task Signing_out_before_resuming_excludes_private_history_and_new_private_events()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("test").AddCookie("test");
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSse(o => o.Authorize((caller, _, _) =>
            ValueTask.FromResult(caller.User?.Identity?.IsAuthenticated == true)));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.MapGet("/login", http => http.SignInAsync(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity("test"))));
        app.MapGet("/logout", http => http.SignOutAsync());
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);
        using var client = app.GetTestClient();
        using var login = await client.GetAsync("/login", Ct);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        const string query = "?channel=private:orders.1&channel=public:stats";
        string? last;
        await using (var signedIn = await OpenAsync(app, query, cookie: cookie))
        {
            Assert.Empty(JsonNode.Parse((await signedIn.NextAsync()).Data)!["refused"]!.AsArray());
            last = signedIn.LastEventId;
            client.DefaultRequestHeaders.Add("Cookie", cookie);
            using var logout = await client.GetAsync("/logout", Ct);
            Assert.Contains("expires=", logout.Headers.GetValues("Set-Cookie").Single());
        }

        var live = app.Services.GetRequiredService<IInertiaLive>();
        await live.PublishAsync(OrderUpdated, cancellationToken: Ct);
        await using var anonymous = await OpenAsync(app, query, lastEventId: last);
        var handshake = JsonNode.Parse((await anonymous.NextAsync()).Data)!;
        Assert.Null(handshake["resumed"]); // the id was issued for another channel set: the client reloads instead
        Assert.Equal("private:orders.1", handshake["refused"]![0]!.GetValue<string>());
        await live.PublishAsync(OrderUpdated, cancellationToken: Ct);
        await live.PublishAsync(StatsChanged, cancellationToken: Ct);
        Assert.Contains("StatsChanged", (await anonymous.NextAsync()).Data);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Nonpositive_queue_byte_limits_are_rejected(int bytes)
    {
        var error = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() => StartAsync(o => o.MaxQueuedBytes = bytes));
        Assert.Contains("MaxQueuedBytes", error.Message);
    }

    [Fact]
    public async Task The_byte_limit_is_per_reader_and_draining_releases_capacity()
    {
        var connections = new SseLiveConnections(replayBytes: 0);
        var payload = JsonElement.Parse("{}");
        var size = SseLiveConnections.Event("public:stats", payload, null).Length;
        SseConnection Add(string id, long budget)
        {
            var stream = new SseConnection(id, ["public:stats"], 10) { MaxQueuedBytes = budget };
            connections.Add(stream);
            return stream;
        }
        var slow = Add("slow", size * 2);
        var fast = Add("fast", size);
        var tiny = Add("tiny", size - 1);
        await using var reader = InertiaLiveSseExtensions.StreamAsync(fast, [], TimeSpan.FromMinutes(1), null, TimeProvider.System, Ct).GetAsyncEnumerator(Ct);
        Assert.True(await reader.MoveNextAsync());
        for (var i = 0; i < 3; i++)
        {
            await connections.DeliverAsync(new LiveMessage(StatsChanged, payload), Ct);
            Assert.True(await reader.MoveNextAsync());
            Assert.Equal(size, reader.Current.Data.Length);
        }
        Assert.True(tiny.Queue.Reader.Completion.IsCompletedSuccessfully);
        Assert.True(slow.Queue.Reader.TryRead(out _));
        Assert.True(slow.Queue.Reader.TryRead(out _));
        Assert.True(slow.Queue.Reader.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task A_stream_that_reconnects_with_its_last_event_id_gets_what_it_missed_on_its_channels()
    {
        await using var app = await StartAsync();
        var live = app.Services.GetRequiredService<IInertiaLive>();
        string? lastId;
        await using (var first = await OpenAsync(app, "?channel=public:stats"))
        {
            Assert.Equal("connected", (await first.NextAsync()).Event);
            Assert.NotNull(first.LastEventId); // a quiet stream can resume from where it started
            await live.PublishAsync(StatsChanged, cancellationToken: Ct);
            Assert.Equal("inertia", (await first.NextAsync()).Event);
            lastId = first.LastEventId;
            Assert.NotNull(lastId);
        }

        await live.PublishAsync(Unrelated, cancellationToken: Ct);
        await live.PublishAsync(StatsChanged, new Dictionary<string, int> { ["n"] = 2 }, cancellationToken: Ct);
        await using var resumed = await OpenAsync(app, "?channel=public:stats", lastEventId: lastId);
        Assert.True(JsonNode.Parse((await resumed.NextAsync()).Data)!["resumed"]!.GetValue<bool>());
        var (type, data) = await resumed.NextAsync();
        Assert.Equal("inertia", type);
        Assert.Equal(2, JsonNode.Parse(data)!["payload"]!["__inertia"]!["props"]!["n"]!.GetValue<int>());

        // Live events follow the replay, with nothing skipped or repeated.
        await live.PublishAsync(StatsChanged, new Dictionary<string, int> { ["n"] = 3 }, cancellationToken: Ct);
        Assert.Equal(3, JsonNode.Parse((await resumed.NextAsync()).Data)!["payload"]!["__inertia"]!["props"]!["n"]!.GetValue<int>());

        // A stream the client reopens itself (a tab shown again) cannot set the header: the id comes in the URL.
        await using var reopened = await OpenAsync(app, $"?channel=public:stats&lastEventId={resumed.LastEventId}");
        Assert.True(JsonNode.Parse((await reopened.NextAsync()).Data)!["resumed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Replay_and_delivery_select_exact_keys_for_multiple_subscriptions()
    {
        var connections = new SseLiveConnections();
        var longName = new string('x', 150);
        SseConnection Stream() => new("subscriber", ["public:stats", $"private:{longName}"], 4);
        var initial = Stream();
        connections.Add(initial);
        connections.Remove(initial);
        var payload = JsonElement.Parse("{}");
        var events = new[] { StatsChanged, Unrelated, new LiveEvent("E", LiveChannel.Public(longName)),
            new LiveEvent("E", LiveChannel.Private(longName)) };
        foreach (var item in events)
            await connections.DeliverAsync(new LiveMessage(item, payload), Ct);

        var resumed = Stream();
        Assert.True(connections.Add(resumed, initial.Position));
        Assert.Equal(2, resumed.Replay.Length);
        Assert.Contains("public:stats", System.Text.Encoding.UTF8.GetString(resumed.Replay[0]));
        Assert.Contains($"private:{longName}", System.Text.Encoding.UTF8.GetString(resumed.Replay[1]));
        connections.Remove(initial); // A late close must leave the replacement registered.
        foreach (var item in events)
            await connections.DeliverAsync(new LiveMessage(item, payload), Ct);
        Assert.True(resumed.Queue.Reader.TryRead(out var first));
        Assert.Contains("public:stats", System.Text.Encoding.UTF8.GetString(first));
        Assert.True(resumed.Queue.Reader.TryRead(out var second));
        Assert.Contains($"private:{longName}", System.Text.Encoding.UTF8.GetString(second));
        Assert.False(resumed.Queue.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Replay_matches_long_channel_keys_without_truncating_the_name_or_ignoring_the_type()
    {
        var connections = new SseLiveConnections();
        var name = new string('x', 150);
        var channel = LiveChannel.Private(name);
        var stream = new SseConnection("first", [channel.Key], 4);
        connections.Add(stream);
        connections.Remove(stream);
        var payload = JsonElement.Parse("{}");
        foreach (var target in new[] { LiveChannel.Public(name), LiveChannel.Private(name + "x"), channel })
            await connections.DeliverAsync(new LiveMessage(new LiveEvent("E", target), payload), Ct);

        var resumed = new SseConnection("next", [channel.Key], 4);
        Assert.True(connections.Add(resumed, stream.Position));
        var frame = System.Text.Encoding.UTF8.GetString(Assert.Single(resumed.Replay));
        Assert.Contains($"\"channel\":\"{channel.Key}\"", frame);
    }

    [Fact]
    public async Task Replay_preserves_order_and_channel_selection_when_history_wraps_then_grows()
    {
        var connections = new SseLiveConnections(replayBytes: 3200);
        SseConnection Stream(string id) => new(id, ["public:stats"], 4);
        var initial = Stream("initial");
        connections.Add(initial);
        connections.Remove(initial);
        HashSet<string> set = ["public:stats"];

        // Only two large events fit. Once they age out, seven smaller events fit in the same budget.
        var large = JsonElement.Parse($"{{\"data\":\"{new string('x', 900)}\"}}");
        for (var i = 1; i <= 13; i++)
            await connections.DeliverAsync(new LiveMessage(StatsChanged, large), Ct);
        for (var i = 14; i <= 20; i++)
            await connections.DeliverAsync(new LiveMessage(i % 2 == 0 ? StatsChanged : Unrelated, JsonElement.Parse($"{{\"n\":{i}}}")), Ct);

        var expired = Stream("expired");
        Assert.False(connections.Add(expired, connections.IdFor(12, 0, set)));
        connections.Remove(expired);
        var resumed = Stream("resumed");
        Assert.True(connections.Add(resumed, connections.IdFor(13, 0, set)));
        Assert.Equal(4, resumed.Replay.Length);
        for (var i = 0; i < resumed.Replay.Length; i++)
        {
            var frame = System.Text.Encoding.UTF8.GetString(resumed.Replay[i]);
            var expected = 14 + i * 2;
            Assert.Contains($"\"n\":{expected}", frame);
            Assert.Equal(expected, connections.SequenceOf(IdOf(resumed, resumed.Replay[i]), set));
        }

        var old = connections.IdFor(20, 0, set);
        await connections.ResyncAsync(Ct);
        Assert.False(connections.Add(Stream("old"), old));
    }

    [Fact]
    public async Task Encoding_replaces_the_payload_in_the_replay_budget()
    {
        var connections = new SseLiveConnections(replayBytes: 3000);
        var original = new SseConnection("original", ["public:stats"], 2);
        connections.Add(original);
        var payload = JsonElement.Parse($"{{\"value\":\"{new string('x', 900)}\"}}");
        for (var i = 0; i < 2; i++) await connections.DeliverAsync(new LiveMessage(StatsChanged, payload), Ct);

        // Two frames fit, but not two frames plus their source documents.
        var resumed = new SseConnection("resumed", ["public:stats"], 2);
        Assert.True(connections.Add(resumed, original.Position));
        Assert.Equal(2, resumed.Replay.Length);
        foreach (var frame in resumed.Replay)
        {
            Assert.True(original.Queue.Reader.TryRead(out var queued));
            Assert.Same(queued, frame);
        }
    }

    [Fact]
    public async Task Lazy_frames_are_trimmed_after_replay_without_losing_the_selected_frames()
    {
        var connections = new SseLiveConnections(replayBytes: 1200);
        SseConnection Stream() => new(Guid.NewGuid().ToString("N"), ["public:stats"], 4);
        var first = Stream();
        connections.Add(first);
        connections.Remove(first);
        var start = first.Position!;
        HashSet<string> set = ["public:stats"];
        for (var i = 1; i <= 2; i++)
        {
            var payload = JsonElement.Parse($"{{\"n\":{i},\"v\":\"{new string('x', 150)}\"}}");
            await connections.DeliverAsync(new LiveMessage(StatsChanged, payload), Ct);
        }

        // Both unencoded entries fit. Encoding both pushes the oldest one outside the budget.
        var resumed = Stream();
        Assert.True(connections.Add(resumed, start));
        Assert.Equal(2, resumed.Replay.Length);
        Assert.Equal(1, connections.SequenceOf(IdOf(resumed, resumed.Replay[0]), set));
        Assert.Equal(2, connections.SequenceOf(IdOf(resumed, resumed.Replay[1]), set));
        Assert.False(connections.Add(Stream(), start));
        var boundary = Stream();
        Assert.True(connections.Add(boundary, connections.IdFor(1, 0, set)));
        Assert.Same(resumed.Replay[1], Assert.Single(boundary.Replay));
        var current = Stream();
        Assert.True(connections.Add(current, connections.IdFor(2, 0, set)));
        Assert.Empty(current.Replay);
        Assert.Equal(connections.IdFor(2, 0, set), current.Position);

        await connections.DeliverAsync(new LiveMessage(StatsChanged, JsonElement.Parse("""{"n":3}""")), Ct);
        Assert.True(resumed.Queue.Reader.TryRead(out var next));
        Assert.Equal(3, connections.SequenceOf(IdOf(resumed, next), set));
        Assert.False(resumed.Queue.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Current_id_resumes_even_after_an_oversized_event_empties_history()
    {
        var connections = new SseLiveConnections(replayBytes: 1);
        var first = new SseConnection("a", ["public:stats"], 1);
        connections.Add(first);
        await connections.DeliverAsync(new LiveMessage(StatsChanged, JsonElement.Parse("{}")), Ct);
        var currentId = connections.IdFor(1, 0, ["public:stats"]);
        Assert.False(connections.Add(new SseConnection("b", ["public:stats"], 1), first.Position));
        Assert.True(connections.Add(new SseConnection("c", ["public:stats"], 1), currentId));
        Assert.False(new SseLiveConnections(0).Add(new SseConnection("d", ["public:stats"], 1), currentId));
    }

    [Fact]
    public async Task A_stream_is_not_resumed_past_a_resync_an_evicted_event_or_an_unknown_id()
    {
        var connections = new SseLiveConnections(replayBytes: 1000);
        var payload = JsonDocument.Parse("""{"n":"x"}""").RootElement;
        var message = new LiveMessage(new LiveEvent("E", LiveChannel.Public("feed")), payload);
        string Id(SseConnection c) => IdOf(c, c.Queue.Reader.TryRead(out var f) ? f : []);
        SseConnection Stream() => new(Guid.NewGuid().ToString("N"), ["public:feed"], 8);

        var a = Stream();
        connections.Add(a);
        await connections.DeliverAsync(message, Ct);
        var id = Id(a);
        Assert.True(connections.Add(Stream(), id)); // nothing missed
        await connections.DeliverAsync(message, Ct);
        var b = Stream();
        Assert.True(connections.Add(b, id));
        Assert.Single(b.Replay);

        // An event with its frame counts ~490 bytes, so 1,000 bytes keep two: three more evict the event after `id`.
        for (var i = 0; i < 3; i++) await connections.DeliverAsync(message, Ct);
        Assert.False(connections.Add(Stream(), id));
        Assert.False(connections.Add(Stream(), "garbage"));
        Assert.False(connections.Add(Stream(), connections.IdFor(999, 0, ["public:feed"])));

        var c = Stream();
        connections.Add(c);
        await connections.DeliverAsync(message, Ct);
        var latest = Id(c);
        Assert.True(connections.Add(Stream(), latest));
        await connections.ResyncAsync(Ct);
        Assert.False(connections.Add(Stream(), latest));
    }

    [Fact]
    public async Task A_channel_granted_later_cannot_replay_its_earlier_events_with_an_older_id()
    {
        var allowed = false;
        await using var app = await StartAsync(o => o.Authorize((_, channel, _) => ValueTask.FromResult(allowed && channel == OrderUpdated.Channel)));
        var live = app.Services.GetRequiredService<IInertiaLive>();
        const string query = "?channel=public:stats&channel=private:orders.1";
        string? before;
        await using (var first = await OpenAsync(app, query))
        {
            Assert.Equal(["private:orders.1"], JsonNode.Parse((await first.NextAsync()).Data)!["refused"]!.AsArray().Select(n => n!.GetValue<string>()));
            await live.PublishAsync(StatsChanged, cancellationToken: Ct);
            Assert.Equal("inertia", (await first.NextAsync()).Event);
            before = first.LastEventId;
        }

        await live.PublishAsync(OrderUpdated, new Dictionary<string, string> { ["secret"] = "before access" }, cancellationToken: Ct);
        allowed = true;

        // The id was issued for public:stats alone: the wider set reloads instead of replaying the private event.
        await using var granted = await OpenAsync(app, query, lastEventId: before);
        var handshake = JsonNode.Parse((await granted.NextAsync()).Data)!;
        Assert.Empty(handshake["refused"]!.AsArray());
        Assert.Null(handshake["resumed"]);

        // Nor can the new stream's token be paired with an older event's sequence: it holds only from when the set was authorized.
        var forged = $"{before!.Split('.')[0]}.{granted.LastEventId!.Split('.')[1]}";
        await using var replayed = await OpenAsync(app, query, lastEventId: forged);
        Assert.Null(JsonNode.Parse((await replayed.NextAsync()).Data)!["resumed"]);
        await live.PublishAsync(StatsChanged, new Dictionary<string, int> { ["n"] = 2 }, cancellationToken: Ct);
        Assert.DoesNotContain("before access", (await replayed.NextAsync()).Data);

        // The stream's own id still resumes.
        await using var resumed = await OpenAsync(app, query, lastEventId: granted.LastEventId);
        Assert.True(JsonNode.Parse((await resumed.NextAsync()).Data)!["resumed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_refused_stream_id_does_not_replay_the_channel_once_it_is_granted()
    {
        var allowed = false;
        await using var app = await StartAsync(o => o.Authorize((_, channel, _) => ValueTask.FromResult(Volatile.Read(ref allowed) && channel == OrderUpdated.Channel)));
        var live = app.Services.GetRequiredService<IInertiaLive>();
        string? refusedId;
        await using (var refused = await OpenAsync(app, "?channel=private:orders.1"))
        {
            Assert.Single(JsonNode.Parse((await refused.NextAsync()).Data)!["refused"]!.AsArray());
            refusedId = refused.LastEventId; // the stream's starting point, with no channels
            Assert.NotNull(refusedId);
        }

        // Kept for replay though no stream here subscribes to it.
        for (var i = 1; i <= 3; i++)
            await live.PublishAsync(OrderUpdated, new Dictionary<string, int> { ["secret"] = i }, cancellationToken: Ct);
        Volatile.Write(ref allowed, true);

        await using var granted = await OpenAsync(app, $"?channel=private:orders.1&lastEventId={Uri.EscapeDataString(refusedId!)}");
        var handshake = JsonNode.Parse((await granted.NextAsync()).Data)!;
        Assert.Empty(handshake["refused"]!.AsArray());
        Assert.Null(handshake["resumed"]);
        await live.PublishAsync(OrderUpdated, new Dictionary<string, string> { ["after"] = "granted" }, cancellationToken: Ct);
        var (type, data) = await granted.NextAsync();
        Assert.Equal("inertia", type);
        Assert.Contains("\"after\":\"granted\"", data); // the first event, not a replayed secret
    }

    [Fact]
    public async Task An_id_resumes_only_a_stream_on_the_channel_set_it_was_issued_for()
    {
        var connections = new SseLiveConnections();
        var one = new SseConnection("one", ["public:stats"], 4);
        var two = new SseConnection("two", ["public:stats", "public:other"], 4);
        connections.Add(one);
        connections.Add(two);
        await connections.DeliverAsync(new LiveMessage(StatsChanged, JsonElement.Parse("{}")), Ct);
        Assert.True(one.Queue.Reader.TryRead(out var frame));
        Assert.True(two.Queue.Reader.TryRead(out var shared));
        Assert.Same(frame, shared); // still encoded once: only the token differs
        var idOne = IdOf(one, frame);
        var idTwo = IdOf(two, frame);
        Assert.NotEqual(idOne, idTwo);
        Assert.DoesNotContain("\n", idOne);

        Assert.False(connections.Add(new SseConnection("wider", ["public:stats", "public:other"], 4), idOne));
        Assert.False(connections.Add(new SseConnection("narrower", ["public:stats"], 4), idTwo));
        Assert.False(connections.Add(new SseConnection("other", ["public:other"], 4), idOne));
        Assert.True(connections.Add(new SseConnection("same", ["public:other", "public:stats"], 4), idTwo));
        Assert.True(connections.Add(new SseConnection("again", ["public:stats"], 4), idOne));

        // Not another instance's ids, an altered id, or the earlier "{epoch}.{sequence}" format.
        Assert.False(new SseLiveConnections().Add(new SseConnection("elsewhere", ["public:stats"], 4), idOne));
        var altered = idOne[..^2] + (idOne[^2] == 'A' ? 'B' : 'A') + idOne[^1];
        Assert.False(connections.Add(new SseConnection("altered", ["public:stats"], 4), altered));
        Assert.False(connections.Add(new SseConnection("legacy", ["public:stats"], 4), "0a1b2c3d.1"));
        Assert.Equal(-1, connections.SequenceOf(idOne, ["public:other"]));
    }

    [Fact]
    public async Task Ids_do_not_reveal_how_many_events_were_published()
    {
        var connections = new SseLiveConnections();
        HashSet<string> set = ["public:stats"];
        var stream = new SseConnection("s", set, 8);
        connections.Add(stream);
        for (var i = 0; i < 3; i++)
            await connections.DeliverAsync(new LiveMessage(i == 1 ? Unrelated : StatsChanged, JsonElement.Parse("{}")), Ct);
        Assert.True(stream.Queue.Reader.TryRead(out var first));
        Assert.True(stream.Queue.Reader.TryRead(out var second));
        var ids = new[] { stream.Position!, IdOf(stream, first), IdOf(stream, second) };
        Assert.Equal([0L, 1, 3], ids.Select(id => connections.SequenceOf(id, set)));
        Assert.All(ids, id => Assert.Equal(45, id.Length)); // two encrypted blocks, whatever the sequence
        Assert.Equal(3, ids.Select(id => id.Split('.')[0]).Distinct().Count());
    }

    [Fact]
    public async Task An_event_without_a_subscriber_here_keeps_its_bytes_not_its_document()
    {
        var connections = new SseLiveConnections();
        HashSet<string> set = ["public:stats"];
        var document = Deliver(connections, """{"n":[1,2,3]}""");
        Deliver(connections, "{\n  \"indented\": true\n}");
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(document.IsAlive);

        var resumed = new SseConnection("resumed", set, 4);
        Assert.True(connections.Add(resumed, connections.IdFor(0, 0, set)));
        Assert.Equal(2, resumed.Replay.Length);
        Assert.Contains("\"payload\":{\"n\":[1,2,3]}", System.Text.Encoding.UTF8.GetString(resumed.Replay[0]));
        var lines = System.Text.Encoding.UTF8.GetString([.. resumed.Replay[1], .. resumed.IdSuffix]).Split('\n');
        Assert.Equal(["event: inertia", "data: {\"channel\":\"public:stats\",\"payload\":{\"indented\":true}}"], lines[..2]);
        Assert.Equal(2, connections.SequenceOf(lines[2][4..], set));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference Deliver(SseLiveConnections connections, string json)
        {
            var parsed = JsonDocument.Parse(json);
            connections.DeliverAsync(new LiveMessage(StatsChanged, parsed.RootElement), Ct).GetAwaiter().GetResult();
            return new WeakReference(parsed);
        }
    }

    [Fact]
    public async Task Open_streams_closes_and_reconnects_are_measured()
    {
        await using var app = await StartAsync();
        var factory = app.Services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        var measured = new System.Collections.Concurrent.ConcurrentBag<(string Name, long Value, string? Tag)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Scope == factory && instrument.Name.StartsWith("inertia.live.sse.", StringComparison.Ordinal)) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => measured.Add((instrument.Name, value, tags.Length > 0 ? tags[0].Value as string : null)));
        listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => measured.Add((instrument.Name, value, null)));
        listener.Start();

        await using var stream = await OpenAsync(app, "?channel=public:stats", lastEventId: "00000000.1");
        Assert.Equal("connected", (await stream.NextAsync()).Event);
        listener.RecordObservableInstruments();
        await app.Services.GetRequiredService<SseLiveConnections>().ResyncAsync(Ct);

        Assert.Contains(("inertia.live.sse.streams", 1L, (string?)null), measured);
        Assert.Contains(("inertia.live.sse.queued_bytes", 0L, (string?)null), measured);
        Assert.Contains(("inertia.live.sse.reconnects", 1L, (string?)"reload"), measured);
        Assert.Contains(("inertia.live.sse.closed", 1L, (string?)"resync"), measured);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public async Task A_nonpositive_stream_lifetime_is_rejected_at_startup(int milliseconds)
    {
        var exception = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() =>
            StartAsync(o => o.MaxStreamLifetime = TimeSpan.FromMilliseconds(milliseconds)));
        Assert.Contains("MaxStreamLifetime", exception.Message, StringComparison.Ordinal);
        await using var valid = await StartAsync(o => o.MaxStreamLifetime = TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_stream_past_its_lifetime_ends_with_a_retry_and_the_reconnect_is_authorized_again()
    {
        var clock = new FakeTimeProvider();
        var lifetime = TimeSpan.FromMinutes(10);
        var allowed = true;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSse(o =>
        {
            o.MaxStreamLifetime = lifetime;
            o.Authorize((_, channel, _) => ValueTask.FromResult(allowed && channel == OrderUpdated.Channel));
        });
        await using var app = builder.Build();
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);

        string? lastId;
        await using (var stream = await OpenAsync(app, "?channel=private:orders.1"))
        {
            var connected = JsonNode.Parse((await stream.NextAsync()).Data)!;
            Assert.Empty(connected["refused"]!.AsArray());
            lastId = stream.LastEventId;

            allowed = false; // the user lost access while the stream was open
            clock.Advance(lifetime - TimeSpan.FromSeconds(1));
            Assert.Equal("ping", (await stream.NextAsync(skipPings: false)).Event); // still open, only heartbeats
            Assert.Null(stream.Retry);

            clock.Advance(TimeSpan.FromSeconds(1));
            while (stream.Retry is null) Assert.Equal("ping", (await stream.NextAsync(skipPings: false)).Event);
            Assert.InRange(stream.Retry!.Value, 1_000, (int)SseLiveConnections.ResyncSpread.TotalMilliseconds);
        }

        await using var reconnected = await OpenAsync(app, "?channel=private:orders.1", lastEventId: lastId);
        var again = JsonNode.Parse((await reconnected.NextAsync()).Data)!;
        Assert.Equal(["private:orders.1"], again["refused"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public async Task A_stream_without_a_lifetime_is_not_closed_by_the_passage_of_time()
    {
        var clock = new FakeTimeProvider();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive().AddSse();
        await using var app = builder.Build();
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);
        await using var stream = await OpenAsync(app, "?channel=public:stats");
        Assert.Equal("connected", (await stream.NextAsync()).Event);
        clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal("ping", (await stream.NextAsync(skipPings: false)).Event);
        Assert.Null(stream.Retry);
    }

    private sealed class CountingPipeWriter : System.IO.Pipelines.PipeWriter
    {
        private byte[] _buffer = new byte[256 * 1024];
        public long Unflushed { get; private set; }
        public long MaxUnflushed { get; private set; }
        public long Total { get; private set; }
        public int Flushes { get; private set; }

        public override void Advance(int bytes)
        {
            Unflushed += bytes;
            Total += bytes;
            MaxUnflushed = Math.Max(MaxUnflushed, Unflushed);
        }

        public override Memory<byte> GetMemory(int sizeHint = 0) => EnsureBuffer(sizeHint);

        public override Span<byte> GetSpan(int sizeHint = 0) => EnsureBuffer(sizeHint).Span;

        private Memory<byte> EnsureBuffer(int sizeHint)
        {
            if (_buffer.Length < sizeHint) _buffer = new byte[sizeHint];
            return _buffer;
        }

        public override ValueTask<System.IO.Pipelines.FlushResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            Flushes++;
            Unflushed = 0;
            return default;
        }

        public override void CancelPendingFlush() { }

        public override void Complete(Exception? exception = null) { }
    }

    [Theory]
    [InlineData(64 * 1024, 256, 32)]
    [InlineData(4 * 1024, 256, 100)]
    [InlineData(1024, 1000, 0)]
    public async Task Queued_frames_and_a_replay_never_leave_more_than_the_flush_threshold_plus_a_frame_unflushed(int frameSize, int queued, int replayed)
    {
        var connection = new SseConnection("big", ["public:feed"], queued + 1);
        var frame = new byte[frameSize];
        Array.Fill(frame, (byte)'x');
        connection.Replay = [.. Enumerable.Range(0, replayed).Select(_ => frame)];
        for (var i = 0; i < queued; i++) Assert.True(connection.TryEnqueue(frame));
        connection.Close(); // the stream ends once the queue is drained
        var writer = new CountingPipeWriter();

        var items = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromMinutes(1), null, TimeProvider.System, Ct);
        await InertiaLiveSseExtensions.WriteStreamAsync(writer, connection, items, Ct);

        Assert.Equal(2L + (queued + replayed) * (long)frameSize + "event: connected\ndata: \n\n".Length, writer.Total);
        Assert.Equal(0, writer.Unflushed); // the end flushes what is left
        Assert.True(writer.MaxUnflushed <= InertiaLiveSseExtensions.FlushThreshold + frameSize, $"{writer.MaxUnflushed} unflushed");
        var minimumFlushes = (queued + replayed) * (long)frameSize / (InertiaLiveSseExtensions.FlushThreshold + frameSize);
        Assert.True(writer.Flushes >= minimumFlushes, $"{writer.Flushes} flushes");
        if (frameSize < InertiaLiveSseExtensions.FlushThreshold) Assert.True(writer.Flushes < queued + replayed);
    }

    [Fact]
    public async Task Replay_alone_flushes_the_handshake_full_batches_and_a_final_partial_batch_before_waiting()
    {
        var connection = new SseConnection("resume", ["public:feed"], 1) { Replay = [.. Enumerable.Repeat(new byte[256], 1000)] };
        var writer = new CountingPipeWriter();
        var items = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromMinutes(1), null, TimeProvider.System, Ct);
        var writing = InertiaLiveSseExtensions.WriteStreamAsync(writer, connection, items, Ct);
        Assert.False(writing.IsCompleted);
        Assert.Equal(5, writer.Flushes); // connected, 3 x 256 frames, 232 frames
        Assert.Equal(0, writer.Unflushed);
        connection.Close();
        await writing;
        Assert.Equal(5, writer.Flushes);
    }

    [Fact]
    public async Task A_run_of_small_queued_events_is_flushed_once_not_per_event()
    {
        var connection = new SseConnection("small", ["public:feed"], 100);
        for (var i = 0; i < 50; i++) Assert.True(connection.TryEnqueue("event: inertia\ndata: {}\n\n"u8.ToArray()));
        connection.Close();
        var writer = new CountingPipeWriter();
        var items = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromMinutes(1), null, TimeProvider.System, Ct);
        await InertiaLiveSseExtensions.WriteStreamAsync(writer, connection, items, Ct);
        Assert.True(writer.Flushes <= 3, $"{writer.Flushes} flushes");
    }

    [Fact]
    public async Task A_stopping_app_ends_each_stream_with_a_spread_out_retry()
    {
        await using var app = await StartAsync();
        await using var stream = await OpenAsync(app, "?channel=public:stats");
        Assert.Equal("connected", (await stream.NextAsync()).Event);

        var stop = app.StopAsync(Ct);
        Assert.Equal("ping", (await stream.NextAsync(skipPings: false)).Event);
        Assert.InRange(stream.Retry!.Value, 1_000, (int)SseLiveConnections.ResyncSpread.TotalMilliseconds);
        await stop.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_closed_stream_that_does_not_end_is_aborted_and_one_that_ends_is_not()
    {
        var clock = new FakeTimeProvider();
        var stalled = new SseConnection("stalled", ["public:stats"], 1, clock) { AbortAfter = TimeSpan.FromMilliseconds(50) };
        var aborted = new TaskCompletionSource();
        stalled.Abort = () => aborted.TrySetResult();
        stalled.Close();
        clock.Advance(stalled.AbortAfter);
        await aborted.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var finished = new SseConnection("finished", ["public:stats"], 1, clock) { AbortAfter = TimeSpan.FromMilliseconds(50) };
        var abortedToo = false;
        finished.Abort = () => abortedToo = true;
        finished.Close();
        finished.Ended();
        clock.Advance(finished.AbortAfter);
        await Task.Delay(200, Ct);
        Assert.False(abortedToo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sse_does_not_inherit_a_policy_configured_only_for_the_hub(bool hubFirst)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia();
        var live = builder.Services.AddInertiaLive();
        if (!hubFirst) live.AddSse();
        live.AddSignalR(o => o.Authorize((_, _, _) => ValueTask.FromResult(true)));
        if (hubFirst) live.AddSse();
        await using var app = builder.Build();
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);

        await using var stream = await OpenAsync(app, "?channel=private:orders.1");
        var connected = JsonNode.Parse((await stream.NextAsync()).Data)!;
        Assert.Equal(["private:orders.1"], connected["refused"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public async Task A_stalled_write_is_aborted_at_expiry()
    {
        var lifetime = new AbortRecorder();
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature>(lifetime);
        var clock = new FakeTimeProvider();
        var expiry = InertiaLiveSseExtensions.AbortAtExpiryAsync(http, clock.GetUtcNow().AddMinutes(1), clock, Ct);
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(lifetime.Aborted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await expiry.WaitAsync(Ct);
        Assert.True(lifetime.Aborted);
    }

    private sealed class AbortRecorder : Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature
    {
        public bool Aborted { get; private set; }

        public CancellationToken RequestAborted { get; set; }

        public void Abort() => Aborted = true;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_event_stream_stops_at_expiry_while_waiting_or_draining(bool draining)
    {
        var connection = new SseConnection("stream", ["private:orders.1"], 2);
        var clock = new FakeTimeProvider();
        var deadline = clock.GetUtcNow().AddMinutes(1);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromMinutes(1), deadline, clock, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync()); // connected
        if (draining)
        {
            Assert.True(connection.Queue.Writer.TryWrite("before expiry"u8.ToArray()));
            Assert.True(connection.Queue.Writer.TryWrite("queued"u8.ToArray()));
            Assert.True(await stream.MoveNextAsync());
        }

        var next = draining ? default : stream.MoveNextAsync();
        clock.Advance(TimeSpan.FromMinutes(2));
        if (draining) next = stream.MoveNextAsync();
        else Assert.True(connection.Queue.Writer.TryWrite("after expiry"u8.ToArray()));
        Assert.False(await next);
    }

    [Fact]
    public async Task An_event_is_encoded_once_for_every_subscriber_and_a_resync_asks_for_a_spread_out_reconnect()
    {
        var connections = new SseLiveConnections(replayBytes: 0);
        var a = new SseConnection("a", ["public:feed"], 4);
        var b = new SseConnection("b", ["public:feed"], 4);
        connections.Add(a);
        connections.Add(b);
        var payload = JsonDocument.Parse("""{"n":"x"}""").RootElement;
        await connections.DeliverAsync(new LiveMessage(new LiveEvent("E", LiveChannel.Public("feed")), payload), Ct);
        Assert.True(a.Queue.Reader.TryRead(out var first));
        Assert.True(b.Queue.Reader.TryRead(out var second));
        Assert.Same(first, second);
        Assert.Equal("event: inertia\ndata: {\"channel\":\"public:feed\",\"payload\":{\"n\":\"x\"}}\n\n", System.Text.Encoding.UTF8.GetString(first));

        await using var stream = InertiaLiveSseExtensions.StreamAsync(a, "{}"u8.ToArray(), TimeSpan.FromMinutes(1), null, TimeProvider.System, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync()); // connected
        await connections.ResyncAsync(Ct);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("ping", stream.Current.EventType);
        Assert.InRange(stream.Current.ReconnectionInterval!.Value, TimeSpan.FromSeconds(1), SseLiveConnections.ResyncSpread);
        Assert.False(await stream.MoveNextAsync());
    }

    [Fact]
    public async Task A_stream_keeps_sending_pings_and_events_after_reusing_its_timer()
    {
        var connection = new SseConnection("t", ["public:feed"], 4);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromMilliseconds(20), null, TimeProvider.System, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync());
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal("ping", stream.Current.EventType);
            Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
            Assert.True(await stream.MoveNextAsync());
            Assert.Equal("inertia", stream.Current.EventType);
        }

        connection.Close();
        Assert.False(await stream.MoveNextAsync());
    }

    [Fact]
    public async Task Idle_heartbeats_do_not_consume_the_pending_read()
    {
        var clock = new FakeTimeProvider();
        var interval = TimeSpan.FromSeconds(15);
        var connection = new SseConnection("t", ["public:feed"], 4);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), interval, null, clock, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync());

        for (var i = 0; i < 3; i++)
        {
            var next = stream.MoveNextAsync();
            Assert.False(next.IsCompleted);
            // Handle the first ping late. The next one must be scheduled relative to it, not to the original timer grid.
            clock.Advance(i == 0 ? interval + TimeSpan.FromSeconds(1) : interval);
            Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
            Assert.Equal("ping", stream.Current.EventType);
        }

        var delivery = stream.MoveNextAsync();
        Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
        Assert.True(await delivery);
        Assert.Equal("inertia", stream.Current.EventType);
    }

    [Fact]
    public async Task An_event_postpones_the_next_idle_ping_by_a_full_heartbeat()
    {
        var clock = new FakeTimeProvider();
        var interval = TimeSpan.FromSeconds(15);
        var connection = new SseConnection("t", ["public:feed"], 4);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), interval, null, clock, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync());

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("inertia", stream.Current.EventType);

        var next = stream.MoveNextAsync();
        clock.Advance(TimeSpan.FromSeconds(5)); // 15 s after connecting, 5 s after the event
        await Task.Delay(50, Ct);
        Assert.False(next.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("ping", stream.Current.EventType);
    }

    [Fact]
    public void A_queued_ping_does_not_count_against_the_event_limit()
    {
        var connection = new SseConnection("t", ["public:feed"], 1);
        Assert.True(connection.Queue.Writer.TryWrite([])); // the heartbeat's slot
        connection.PingQueued = 1;
        Assert.True(connection.TryEnqueue("{}"u8.ToArray()));
        Assert.False(connection.TryEnqueue("{}"u8.ToArray()));
    }

    [Fact]
    public void A_ping_queued_while_an_event_is_admitted_never_makes_it_overflow()
    {
        var connection = new SseConnection("t", ["public:feed"], 2);
        Assert.True(connection.TryEnqueue("{}"u8.ToArray()));
        Assert.True(connection.Queue.Writer.TryWrite([])); // the ping lands before its flag is read
        Assert.True(connection.TryEnqueue("{}"u8.ToArray()));
        Assert.False(connection.TryEnqueue("{}"u8.ToArray()));
    }

    [Fact]
    public async Task Heartbeats_continue_after_a_ping_skipped_for_a_queued_event()
    {
        var clock = new FakeTimeProvider();
        var interval = TimeSpan.FromSeconds(15);
        var connection = new SseConnection("t", ["public:feed"], 4);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), interval, null, clock, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync());
        Assert.True(connection.TryEnqueue("{}"u8.ToArray()));
        Assert.True(await stream.MoveNextAsync()); // stops at the first event

        clock.Advance(interval); // the ping is queued while the stream is not reading
        Assert.Equal(1, connection.PingQueued);
        Assert.True(connection.TryEnqueue("{}"u8.ToArray())); // an event behind it makes it unnecessary
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("inertia", stream.Current.EventType);

        var next = stream.MoveNextAsync();
        clock.Advance(interval);
        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("ping", stream.Current.EventType);
    }

    [Fact]
    public async Task A_ping_that_finds_the_queue_full_is_retried_after_the_queue_drains()
    {
        var clock = new FakeTimeProvider();
        var interval = TimeSpan.FromSeconds(15);
        var connection = new SseConnection("t", ["public:feed"], 1);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), interval, null, clock, Ct)
            .GetAsyncEnumerator(Ct);
        Assert.True(await stream.MoveNextAsync());
        Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
        Assert.True(await stream.MoveNextAsync()); // stops at the first event
        // The stream is not reading: fill the event slot and the heartbeat's slot, then let the heartbeat fire.
        Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
        Assert.True(connection.Queue.Writer.TryWrite("{}"u8.ToArray()));
        clock.Advance(interval);
        Assert.Equal(0, connection.PingQueued);

        Assert.True(await stream.MoveNextAsync());
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("inertia", stream.Current.EventType);
        var next = stream.MoveNextAsync();
        for (var i = 0; i < 4 && !next.IsCompleted; i++)
        {
            clock.Advance(interval);
            await Task.Delay(20, Ct);
        }

        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("ping", stream.Current.EventType);
    }

    [Fact]
    public async Task Cancelling_an_idle_stream_ends_it_with_a_cancellation()
    {
        var clock = new FakeTimeProvider();
        var connection = new SseConnection("t", ["public:feed"], 4);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var stream = InertiaLiveSseExtensions.StreamAsync(connection, "{}"u8.ToArray(), TimeSpan.FromSeconds(15), null, clock, cancel.Token)
            .GetAsyncEnumerator(cancel.Token);
        Assert.True(await stream.MoveNextAsync());
        var next = stream.MoveNextAsync();
        Assert.False(next.IsCompleted);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
    }

    [Fact]
    public async Task With_SignalR_registered_first_SSE_still_uses_its_own_authorizer()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia();
        builder.Services.AddInertiaLive()
            .AddSignalR(o => o.Authorize((_, _, _) => ValueTask.FromResult(true)))   // permissive
            .AddSse(o => o.Authorize((_, channel, _) => ValueTask.FromResult(channel == OrderUpdated.Channel)));
        await using var app = builder.Build();
        app.MapInertiaLiveSse();
        await app.StartAsync(Ct);

        await using var stream = await OpenAsync(app, "?channel=private:orders.1&channel=private:orders.2");
        var connected = JsonNode.Parse((await stream.NextAsync()).Data)!;
        Assert.Equal(["private:orders.2"], connected["refused"]!.AsArray().Select(n => n!.GetValue<string>()));
    }
}

/// <summary>The SSE stream's bytes are written by hand: they must match what <see cref="System.Net.ServerSentEvents.SseFormatter"/> writes.</summary>
public sealed class LiveSseWireTests
{
    public static TheoryData<string, string, int?, string?> Items => new()
    {
        { "connected", """{"id":"a","refused":[]}""", null, null },
        { "connected", """{"id":"a","refused":[]}""", null, "0a1b2c3d.42" },
        { "ping", "", null, null },
        { "ping", "", 7345, null },
    };

    [Theory]
    [MemberData(nameof(Items))]
    public async Task Events_are_written_as_the_formatter_writes_them(string type, string data, int? retryMilliseconds, string? id)
    {
        var item = new System.Net.ServerSentEvents.SseItem<ReadOnlyMemory<byte>>(System.Text.Encoding.UTF8.GetBytes(data), type)
        {
            ReconnectionInterval = retryMilliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : null,
            EventId = id,
        };
        using var expected = new MemoryStream();
        await System.Net.ServerSentEvents.SseFormatter.WriteAsync(ToAsync(item), expected, static (i, w) => System.Buffers.BuffersExtensions.Write(w, i.Data.Span), TestContext.Current.CancellationToken);

        var pipe = new System.IO.Pipelines.Pipe();
        InertiaLiveSseExtensions.WriteEvent(pipe.Writer, item);
        await pipe.Writer.CompleteAsync();
        var read = await pipe.Reader.ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(expected.ToArray()), System.Text.Encoding.UTF8.GetString(System.Buffers.BuffersExtensions.ToArray(read.Buffer)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0a1b2c3d.42")]
    public async Task A_live_event_frame_is_what_the_formatter_writes(string? id)
    {
        var payload = JsonDocument.Parse("""{"n":"x\ny"}""").RootElement;
        var item = new System.Net.ServerSentEvents.SseItem<string>("""{"channel":"public:feed","payload":{"n":"x\ny"}}""", "inertia") { EventId = id };
        using var expected = new MemoryStream();
        await System.Net.ServerSentEvents.SseFormatter.WriteAsync(ToAsync(item), expected, TestContext.Current.CancellationToken);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(expected.ToArray()), System.Text.Encoding.UTF8.GetString(SseLiveConnections.Event("public:feed", payload, id)));
    }

    [Fact]
    public async Task An_indented_payload_is_sent_on_one_data_line()
    {
        var connections = new SseLiveConnections(replayBytes: 0);
        var connection = new SseConnection("a", ["public:feed"], 4);
        connections.Add(connection);
        var payload = JsonDocument.Parse("{\n  \"n\": \"x\"\n}").RootElement;
        await connections.DeliverAsync(new LiveMessage(new LiveEvent("E", LiveChannel.Public("feed")), payload), TestContext.Current.CancellationToken);
        Assert.True(connection.Queue.Reader.TryRead(out var data));
        Assert.Equal("event: inertia\ndata: {\"channel\":\"public:feed\",\"payload\":{\"n\":\"x\"}}\n\n", System.Text.Encoding.UTF8.GetString(data));
    }

    private static byte[] FrameWrittenWithWriteTo(string channel, JsonElement payload, string? id)
    {
        using var stream = new MemoryStream();
        stream.Write("event: inertia\ndata: "u8);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("channel", channel);
            writer.WritePropertyName("payload");
            payload.WriteTo(writer);
            writer.WriteEndObject();
        }

        stream.Write("\n"u8);
        if (id is not null) stream.Write(System.Text.Encoding.ASCII.GetBytes($"id: {id}\n"));
        stream.Write("\n"u8);
        return stream.ToArray();
    }

    [Theory]
    [InlineData("""{"n":1,"s":"x\ny","a":[1,2.5,true,null],"o":{"k":"v"}}""", null)]
    [InlineData("""[]""", "0a1b2c3d.7")]
    [InlineData("\"plain text\"", null)]
    [InlineData("""{"tab":"a\tb","nested":{"deep":[[],{}]},"n":-0.5e3}""", "e.1")]
    public void A_compact_ascii_payload_frame_is_byte_equal_to_the_one_the_json_writer_makes(string json, string? id)
    {
        var payload = JsonDocument.Parse(json).RootElement;
        Assert.Equal(FrameWrittenWithWriteTo("public:feed", payload, id), SseLiveConnections.Event("public:feed", payload, id));
    }

    [Theory]
    [InlineData("{\n  \"n\": 1,\n  \"s\": \"x\\ny\"\n}")]
    [InlineData("{\r\n\t\"a\" : [ 1,\r\n 2 ],\r\n\"b\":{\n\"c\":\"d\"}\r\n}")]
    [InlineData("\n[1,\n2]\n")]
    public void An_indented_payload_still_yields_a_single_data_line_with_the_same_content(string json)
    {
        var payload = JsonDocument.Parse(json).RootElement;
        var frame = System.Text.Encoding.UTF8.GetString(SseLiveConnections.Event("public:feed", payload, "e.2"));
        var lines = frame.Split('\n');
        Assert.Equal(["event: inertia", lines[1], "id: e.2", "", ""], lines);
        Assert.StartsWith("data: ", lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain('\r', frame);
        var data = JsonNode.Parse(lines[1]["data: ".Length..])!;
        Assert.Equal("public:feed", (string?)data["channel"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), data["payload"]));
        Assert.Equal(FrameWrittenWithWriteTo("public:feed", payload, "e.2"), SseLiveConnections.Event("public:feed", payload, "e.2"));
    }

    private static async IAsyncEnumerable<T> ToAsync<T>(T item)
    {
        await Task.Yield();
        yield return item;
    }
}
