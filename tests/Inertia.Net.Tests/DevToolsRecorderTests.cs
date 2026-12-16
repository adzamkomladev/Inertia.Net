using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

public sealed class DevToolsRecorderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Poll_and_live_refresh_explain_filtered_work_even_without_a_body(bool poll)
    {
        var harness = Recording(o =>
        {
            o.MaxResponseBytes = 0;
            o.PartialPageBudgetBytes = 1;
        });
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsPartial("stats,ignored", "ignored");
        if (poll) context.Request.Headers["X-Inertia-Devtools-Poll"] = "true";
        var capture = recorder.Begin(context)!;
        var calls = 0;
        var stats = Inertia.Prop(() => ++calls);
        if (!poll) stats.Live(LiveChannel.Public("updates"), "Updated");
        await Harness.ExecuteAsync(context, Inertia.Render("TestComponent", new InertiaProps
        {
            ["stats"] = stats,
            ["unselected"] = Inertia.Prop(() => ++calls),
            ["ignored"] = Inertia.Prop(() => ++calls),
            ["eager"] = 42,
        }));
        await recorder.CompleteAsync(context, capture, false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        Assert.Null(capture.PageJson);
        Assert.Equal(1, calls);
        var work = entry["propWork"]!;
        Assert.Equal("only", (string?)work["unselected"]!["reason"]);
        Assert.Equal("except", (string?)work["ignored"]!["reason"]);
        Assert.Equal("eager", (string?)work["eager"]!["input"]);
        Assert.Equal(0, (int?)work["unselected"]!["loaders"]);
        Assert.Equal(1, (int?)work["stats"]!["loaders"]);
        Assert.Equal(1, (int?)work["stats"]!["bytes"]);
        Assert.Equal("bypass", (string?)work["stats"]!["outcome"]);
        Assert.Contains(harness.Logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("partial page", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cached_loader_and_initial_skips_are_measured_without_private_cache_identity()
    {
        var clock = new FakeTimeProvider();
        var harness = new Harness(timeProvider: clock, environment: "Development",
            configureServices: services => services.AddInertiaDevTools(o => o.FullPageBudgetBytes = 0));
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var calls = 0;
        for (var i = 0; i < 3; i++)
        {
            if (i == 2) clock.Advance(TimeSpan.FromSeconds(65));
            var context = harness.Context().AsInertia();
            var capture = recorder.Begin(context)!;
            await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps
            {
                ["stats"] = Inertia.Prop(() => ++calls).Cache("tenant:private", TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)),
                ["later"] = Inertia.Defer(() => ++calls),
                ["extra"] = Inertia.Optional(() => ++calls),
            }));
            await recorder.CompleteAsync(context, capture, false);
            var work = (await ReadEntryAsync(harness, capture.Id))["propWork"]!;
            Assert.Equal(i switch { 0 => "miss", 1 => "fresh", _ => "stale" }, (string?)work["stats"]!["outcome"]);
            Assert.Equal(i == 0 ? "loader" : "memory", (string?)work["stats"]!["layer"]);
            Assert.Equal(i == 0 ? 1 : 0, (int?)work["stats"]!["loaders"]);
            Assert.Equal("deferred", (string?)work["later"]!["reason"]);
            Assert.Equal("optional", (string?)work["extra"]!["reason"]);
            Assert.DoesNotContain("tenant:private", work.ToJsonString(), StringComparison.Ordinal);
        }
        Assert.Equal(1, calls);
        Assert.Equal(3, harness.Logs.Entries.Count(e => e.Message.Contains("full page", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Reusing_a_sibling_after_a_refused_write_counts_one_loader()
    {
        var store = new CachedPropsTests.RecordingStore { FailWrites = true };
        var harness = new Harness(environment: "Development", configureServices: services =>
        {
            services.AddSingleton<IInertiaCacheStore>(store);
            services.AddInertiaDevTools();
        });
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        var capture = recorder.Begin(context)!;
        var calls = 0;
        InertiaProp Value() => Inertia.Prop(() => ++calls).Cache("shared", TimeSpan.FromMinutes(1));
        await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps { ["a"] = Value(), ["b"] = Value() }));
        await recorder.CompleteAsync(context, capture, false);
        var work = (await ReadEntryAsync(harness, capture.Id))["propWork"]!;
        Assert.Equal(1, calls);
        Assert.Equal(1, (int?)work["a"]!["loaders"]);
        Assert.Equal(0, (int?)work["b"]!["loaders"]);
        Assert.Equal("joined", (string?)work["b"]!["layer"]);
    }

    [Fact]
    public async Task Wide_skipped_input_has_bounded_paths_and_records()
    {
        var harness = Recording();
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsPartial("selected");
        var capture = recorder.Begin(context)!;
        var wide = new InertiaProps { [new string('x', 1000)] = 1 };
        for (var i = 0; i < 2000; i++) wide["key" + i] = i;
        await Harness.ExecuteAsync(context, Inertia.Render("TestComponent", wide));
        await recorder.CompleteAsync(context, capture, false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        Assert.True((bool?)entry["propWorkTruncated"]);
        var work = entry["propWork"]!.AsObject();
        Assert.Equal(DevToolsCapture.MaxPaths, work.Count);
        Assert.All(work, pair => Assert.True(pair.Key.Length <= DevToolsCapture.MaxPathLength));
    }

    [Theory]
    [InlineData("always", "", false)]
    [InlineData("optional", "", false)]
    [InlineData("merge", "value", true)]
    [InlineData("merge", " other, value ", true)]
    [InlineData("merge", "", false)]
    public async Task Recorded_prop_kinds_and_reset_flags_match_the_definitions(string kind, string reset, bool isReset)
    {
        var harness = Recording();
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        context.Request.Headers[InertiaHeaders.Reset] = reset;
        var capture = recorder.Begin(context)!;
        var prop = kind switch
        {
            "always" => Inertia.Always(1),
            "optional" => Inertia.Optional(() => 1),
            _ => Inertia.Merge(new[] { 1 }),
        };
        await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps { ["value"] = prop }));
        await recorder.CompleteAsync(context, capture, false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        Assert.Equal(kind, (string?)entry["props"]!["value"]!["inertiaType"]);
        if (kind == "merge") Assert.Equal(isReset, (bool?)entry["props"]!["value"]!["reset"]);
        Assert.Equal("always", (string?)entry["props"]!["errors"]!["inertiaType"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_loader_records_its_duration(bool parallel)
    {
        var harness = Recording();
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        var capture = recorder.Begin(context)!;
        var slow = Inertia.Prop(async ct => { await Task.Delay(40, ct); return 1; });
        if (parallel) slow.Parallel();
        await Harness.ExecuteAsync(context, Inertia.Render("Page", new InertiaProps { ["slow"] = slow, ["plain"] = 2 }));
        await recorder.CompleteAsync(context, capture, false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        Assert.InRange((double)entry["props"]!["slow"]!["durationMs"]!, 30, 10_000);
        Assert.Null(entry["props"]!["plain"]!["durationMs"]); // a value has no loader
    }

    [Fact]
    public async Task Each_loader_gets_a_child_activity_only_while_a_listener_is_attached()
    {
        var stopped = new List<System.Diagnostics.Activity>();
        // The listener sees every test's activities; this test keeps those under a root of its own.
        using var root = new System.Diagnostics.Activity("test").Start();
        using (var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == InertiaDiagnostics.ActivitySourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
            ActivityStopped = activity => { if (activity.TraceId == root.TraceId) lock (stopped) stopped.Add(activity); },
        })
        {
            System.Diagnostics.ActivitySource.AddActivityListener(listener);
            await new Harness().PageAsync(new InertiaProps
            {
                ["a"] = Inertia.Prop(async ct => { await Task.Yield(); return 1; }),
                ["b"] = Inertia.Prop(async ct => { await Task.Yield(); return 2; }).Parallel(),
            });
        }

        System.Diagnostics.Activity[] props;
        lock (stopped) props = [.. stopped.Where(a => a.OperationName == "inertia.prop" && (string?)a.GetTagItem("inertia.prop") is "a" or "b")];
        Assert.Equal(["a", "b"], props.Select(a => (string?)a.GetTagItem("inertia.prop")).Order());
        var render = Assert.Single(stopped, a => a.OperationName == "inertia.render");
        Assert.All(props, a => Assert.Equal(render.SpanId, a.ParentSpanId));
    }

    [Theory]
    [InlineData("Production", true, false, true)]
    [InlineData("Staging", true, false, true)]
    [InlineData("Development", true, false, false)]
    [InlineData("Production", false, false, false)]
    [InlineData("Production", null, false, false)]
    [InlineData("Production", true, true, false)]
    public void Recording_without_a_reader_warns_only_when_enabled_outside_development(string environment, bool? enabled, bool authorize, bool warns)
    {
        var harness = new Harness(environment: environment, configureServices: services => services.AddInertiaDevTools(options =>
        {
            options.Enabled = enabled;
            if (authorize) options.Authorize = _ => true;
        }));
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        Assert.Equal(enabled ?? environment == "Development", recorder.Enabled);
        Assert.Equal(warns ? 1 : 0, harness.Logs.Entries.Count(entry => entry.Level == LogLevel.Warning));
        if (warns)
        {
            Assert.Contains("InertiaDevToolsOptions.Authorize", Assert.Single(harness.Logs.Entries).Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("127.0.0.1", "localhost", StatusCodes.Status200OK)]
    [InlineData("::1", "[::1]:5000", StatusCodes.Status200OK)]
    [InlineData("127.0.0.1", "app.localhost", StatusCodes.Status200OK)]
    [InlineData(null, "localhost", StatusCodes.Status404NotFound)] // a Unix socket or pipe, often behind a proxy
    [InlineData("10.0.0.5", "localhost", StatusCodes.Status404NotFound)]
    [InlineData("127.0.0.1", "attacker.example", StatusCodes.Status404NotFound)]
    public async Task Without_a_reader_development_serves_entries_only_to_this_machine(string? remote, string host, int status)
    {
        var harness = new Harness(environment: "Development", configureServices: services => services.AddInertiaDevTools());
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = new DefaultHttpContext { RequestServices = harness.Services };
        context.Connection.RemoteIpAddress = remote is null ? null : IPAddress.Parse(remote);
        context.Request.Host = HostString.FromUriComponent(host);
        context.Response.Body = new MemoryStream();

        await recorder.ListEntriesAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.7")]
    [InlineData("Forwarded", "for=203.0.113.7")]
    [InlineData("X-Forwarded-Host", "app.example.com")]
    [InlineData("X-Real-IP", "203.0.113.7")]
    [InlineData("Via", "1.1 proxy")]
    [InlineData("Sec-Fetch-Site", "cross-site")]
    public async Task Without_a_reader_development_refuses_a_request_forwarded_by_a_local_proxy(string header, string value)
    {
        var harness = new Harness(environment: "Development", configureServices: services => services.AddInertiaDevTools());
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = new DefaultHttpContext { RequestServices = harness.Services };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = HostString.FromUriComponent("127.0.0.1:5000");
        context.Request.Headers[header] = value;
        context.Response.Body = new MemoryStream();

        await recorder.ListEntriesAsync(context);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task Redacted_entries_keep_every_other_value_and_the_page_is_written_unchanged()
    {
        var harness = Recording();
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        var request = """{"email":"a@b.c","password":"p1","nested":[{"token":"t1","keep":[1,{"secret":"s"}]}]}"""u8.ToArray();
        context.Request.Body = new MemoryStream(request);
        context.Request.ContentLength = request.Length;
        var capture = recorder.Begin(context)!;
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Account", new InertiaProps
        {
            ["user"] = new Dictionary<string, object?>
            {
                ["name"] = "Ann",
                ["password"] = "hunter2",
                ["keys"] = new object?[] { new Dictionary<string, object?> { ["apiKey"] = "k1", ["label"] = "main" }, null, 3.5 },
            },
            ["password"] = "top",
            ["list"] = new[] { 1, 2 },
        }));
        await recorder.CompleteAsync(context, capture, failed: false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        foreach (var name in new[] { "id", "timestamp", "utime", "serverTimingMs" }) entry["__meta"]!.AsObject().Remove(name);
        foreach (var (_, prop) in entry["props"]!.AsObject()) prop!.AsObject().Remove("durationMs");
        entry["http"]!.AsObject().Remove("requestHeaders");
        entry["http"]!.AsObject().Remove("responseHeaders");
        entry.Remove("renderSource");
        var work = entry["propWork"]!;
        Assert.Null(work["user"]!["bytes"]);
        Assert.Null(work["user.password"]);
        Assert.Equal(5, (int?)work["user.name"]!["bytes"]);
        entry.Remove("propWork");

        // The browser got the real values; the entry has each sensitive value replaced and nothing else changed.
        Assert.Contains("hunter2", body, StringComparison.Ordinal);
        Assert.Equal(ExpectedRedactedEntry, entry.ToJsonString());
    }

    // Recorded before the redacting write stopped cloning the page: the output must not change.
    private const string ExpectedRedactedEntry = """
        {"__meta":{"method":"POST","url":":///","status":200,"requestType":"navigate","component":"Account","tabUuid":null,"batchId":null,"responseBytes":215},"http":{"requestBody":{"status":"present","value":{"email":"a@b.c","password":"[REDACTED]","nested":[{"token":"[REDACTED]","keep":[1,{"secret":"[REDACTED]"}]}]}},"responseBody":{"status":"present","value":{"component":"Account","props":{"errors":{},"user":{"name":"Ann","password":"[REDACTED]","keys":[{"apiKey":"[REDACTED]","label":"main"},null,3.5]},"password":"[REDACTED]","list":[1,2]},"url":"/","version":"","sharedProps":["errors"]}}},"props":{"errors":{"shared":true,"inertiaType":"always","deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"rescued":false},"user":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"password":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"list":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.name":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.password":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys.0":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys.0.apiKey":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys.0.label":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys.1":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false},"user.keys.2":{"inertiaType":null,"deferGroup":null,"once":false,"live":false,"reset":false,"mergeDirection":null,"deepMerge":false,"shared":false,"rescued":false}},"propValues":{"errors":{},"user":{"name":"Ann","password":"[REDACTED]","keys":[{"apiKey":"[REDACTED]","label":"main"},null,3.5]},"password":"[REDACTED]","list":[1,2]},"propValueBytes":{"errors":2,"list":5},"route":{"uri":"","name":null,"action":null},"componentPath":null}
        """;

    [Fact]
    public async Task The_page_is_copied_into_the_entry_with_its_escapes_and_number_text_and_only_its_own_url_redacted()
    {
        var harness = Recording();
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context("/report?token=abc&page=2").AsInertia();
        var capture = recorder.Begin(context)!;
        var raw = """{"n":1.50,"big":1E+30,"s":"a\"b\u2028<\u00e9","url":"/x?token=keep-me","nested":{"apiToken":{"deep":[1]}}}""";
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Report", new InertiaProps { ["raw"] = JsonNode.Parse(raw), ["n"] = 0.1 }));
        await recorder.CompleteAsync(context, capture, failed: false);
        var entry = await ReadEntryAsync(harness, capture.Id);
        var text = entry.ToJsonString();

        var page = JsonNode.Parse(body)!;
        var expected = page["props"]!["raw"]!.DeepClone();
        expected["nested"]!["apiToken"] = "[REDACTED]";
        Assert.True(JsonNode.DeepEquals(expected, entry["propValues"]!["raw"]));
        Assert.True(JsonNode.DeepEquals(expected, entry["http"]!["responseBody"]!["value"]!["props"]!["raw"]));
        Assert.Contains("1.50", text, StringComparison.Ordinal);
        Assert.Contains("1E+30", text, StringComparison.Ordinal);
        Assert.Equal("/report?token=%5BREDACTED%5D&page=2", (string?)entry["http"]!["responseBody"]!["value"]!["url"]);
        Assert.Equal("/x?token=keep-me", (string?)entry["propValues"]!["raw"]!["url"]); // a prop named url is data, not the page's url
    }

    [Fact]
    public void A_duration_on_a_plain_path_does_not_change_the_other_plain_paths()
    {
        var capture = new DevToolsCapture("id", 0);
        var request = new InertiaRequest(new HeaderDictionary());
        capture.RecordProp("a", null, request);
        capture.RecordProp("b", null, request);
        capture.RecordDuration("a", TimeSpan.FromMilliseconds(5));

        Assert.Equal(5, (double)capture.PropMetadata["a"]["durationMs"]!);
        Assert.DoesNotContain("durationMs", capture.PropMetadata["b"].Keys);
    }

    private static Harness Recording(Action<InertiaDevToolsOptions>? configure = null) =>
        new(environment: "Development", configureServices: services => services.AddInertiaDevTools(configure));

    // Records an Inertia visit to a page whose one prop is `size` characters; returns the response body and the stored entry.
    private static async Task<(string Body, JsonObject Entry)> RecordAsync(Harness harness, int size, string tab = "t")
    {
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        context.Request.Headers["X-Inertia-Devtools-Tab"] = tab;
        var capture = recorder.Begin(context)!;
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Report", new InertiaProps { ["text"] = new string('x', size) }));
        await recorder.CompleteAsync(context, capture, failed: false);
        return (body, await ReadEntryAsync(harness, capture.Id));
    }

    private static async Task<JsonObject> ReadEntryAsync(Harness harness, string id)
    {
        var read = new DefaultHttpContext { RequestServices = harness.Services };
        read.Connection.RemoteIpAddress = IPAddress.Loopback;
        read.Request.Host = new HostString("localhost");
        read.Request.RouteValues["id"] = id;
        read.Response.Body = new MemoryStream();
        await harness.Services.GetRequiredService<DevToolsRecorder>().GetEntryAsync(read);
        return (JsonObject)JsonNode.Parse(Harness.Body(read))!;
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_page_over_the_response_limit_is_recorded_without_its_body(int over, bool kept)
    {
        var (_, probe) = await RecordAsync(Recording(), 10_000);
        var size = (int)probe["__meta"]!["responseBytes"]!;
        var harness = Recording(o => o.MaxResponseBytes = size - over);

        var (body, entry) = await RecordAsync(harness, 10_000);

        Assert.Equal(size, System.Text.Encoding.UTF8.GetByteCount(body)); // the browser still gets the whole page
        var meta = entry["__meta"]!;
        Assert.Equal("Report", (string?)meta["component"]);
        Assert.Equal("navigate", (string?)meta["requestType"]);
        Assert.Equal(200, (int)meta["status"]!);
        Assert.Equal(size, (int)meta["responseBytes"]!);
        var response = entry["http"]!["responseBody"]!;
        if (kept)
        {
            Assert.Equal("present", (string?)response["status"]);
            Assert.Equal(10_000, ((string?)response["value"]!["props"]!["text"])!.Length);
        }
        else
        {
            Assert.Equal("omitted", (string?)response["status"]);
            Assert.Equal("too-large", (string?)response["reason"]);
            Assert.Null(entry["propValues"]?["text"]);
        }
    }

    [Fact]
    public async Task Retained_entries_stay_within_the_byte_budget_across_tabs()
    {
        var (_, probe) = await RecordAsync(Recording(), 50_000);
        var entrySize = probe.ToJsonString().Length;
        var harness = Recording(o => o.MaxTotalBytes = entrySize * 3L + entrySize / 2);
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();

        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() => RecordOnlyAsync(harness, 50_000, "tab" + (i % 3)), TestContext.Current.CancellationToken)));

        Assert.InRange(recorder.RetainedBytes, 1, entrySize * 3L + entrySize / 2);
        Assert.Equal(3, recorder.Count);
    }

    [Fact]
    public async Task An_entry_larger_than_the_whole_budget_is_not_kept()
    {
        var harness = Recording(o => o.MaxTotalBytes = 1_000);
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var body = await RecordOnlyAsync(harness, 50_000, "t");
        Assert.Contains("\"text\"", body, StringComparison.Ordinal);
        Assert.Equal(0, recorder.Count);
        Assert.Equal(0, recorder.RetainedBytes);
    }

    private static async Task<string> RecordOnlyAsync(Harness harness, int size, string tab)
    {
        var recorder = harness.Services.GetRequiredService<DevToolsRecorder>();
        var context = harness.Context().AsInertia();
        context.Request.Headers["X-Inertia-Devtools-Tab"] = tab;
        var capture = recorder.Begin(context)!;
        var body = await Harness.ExecuteAsync(context, Inertia.Render("Report", new InertiaProps { ["text"] = new string('x', size) }));
        await recorder.CompleteAsync(context, capture, failed: false);
        return body;
    }
}
