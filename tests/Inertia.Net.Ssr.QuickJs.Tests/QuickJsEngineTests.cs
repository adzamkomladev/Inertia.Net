using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Inertia.Net.Ssr.QuickJs.Tests;

/// <summary>The engine on its own: parity with the Node SSR server, limits, recycling and failures.</summary>
public sealed class QuickJsEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("inertia-quickjs-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    internal static string Fixture(params string[] path) => Path.Join([AppContext.BaseDirectory, "Fixtures", .. path]);

    internal static byte[] Page(string name) => File.ReadAllBytes(Fixture("pages", name + ".json"));

    private string Bundle(string script)
    {
        var path = Path.Join(_root, Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        return path;
    }

    internal static async Task<QuickJsEngine> StartAsync(string bundle, Action<QuickJsSsrOptions>? configure = null, SsrOptions? ssr = null)
    {
        Native.Require();
        var options = new QuickJsSsrOptions { BundlePath = bundle, Workers = 1 };
        configure?.Invoke(options);
        // Exact recycle counts; production runtimes draw theirs within ±25%.
        var engine = new QuickJsEngine(options, ssr ?? new SsrOptions(), AppContext.BaseDirectory, NullLogger.Instance) { RecycleThreshold = static renders => renders };
        await engine.StartAsync(TestContext.Current.CancellationToken);
        return engine;
    }

    // The golden files' form: head lines, a marker, the body.
    private static string Normalize(SsrRender render) =>
        Encoding.UTF8.GetString(render.Head.Span) + "\n<!--inertia-body-->\n" + Encoding.UTF8.GetString(render.Body.Span);

    // A worker replaces its runtime after completing the render that asked for it, so the count may trail that render briefly.
    internal static int Recycled(QuickJsEngine engine, int expected)
    {
        SpinWait.SpinUntil(() => Volatile.Read(ref engine.Recycles) >= expected, TimeSpan.FromSeconds(10));
        return Volatile.Read(ref engine.Recycles);
    }

    private static Task<SsrEngineResult> RenderAsync(QuickJsEngine engine, byte[] page) =>
        engine.RenderAsync(page, TestContext.Current.CancellationToken).AsTask();

    private static Task<SsrEngineResult> RenderUntilAsync(QuickJsEngine engine, byte[] page, CancellationToken cancellationToken) =>
        engine.RenderAsync(page, cancellationToken).AsTask();

    [Fact]
    public async Task Every_generation_renders_once_on_its_own_thread_with_one_page_per_batch()
    {
        var captures = 0;
        var ssr = new SsrOptions { Mode = SsrMode.Required };
        ssr.Concurrency.MaxActive = 1;
        using var warmup = new SsrWorkerWarmup(ssr, _ =>
        {
            Interlocked.Increment(ref captures);
            return Task.FromResult("warm"u8.ToArray());
        }, NullLogger.Instance);
        ssr.Warmup = warmup;
        using var engine = await StartAsync(Bundle("""
            let calls = 0
            globalThis.renderInertiaPage = json => {
              if ((++calls === 1) !== (json === 'warm')) throw Error('wrong generation')
              return { head: [], body: String(calls) }
            }
            """), o => { o.Workers = 3; o.RecycleAfterRenders = 1; }, ssr);
        Assert.Equal(3, engine.WarmWorkers);
        Assert.Equal(1, captures);
        var burst = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => RenderAsync(engine, "{}"u8.ToArray())));
        foreach (var result in burst)
        {
            using var render = Assert.IsType<SsrRender>(result.Render);
            Assert.Equal("2", Encoding.UTF8.GetString(render.Body.Span));
        }
        // The three replacements share the startup page instead of each running the pipeline again.
        Assert.True(SpinWait.SpinUntil(() => engine.WarmWorkers == 3, TimeSpan.FromSeconds(5)));
        Assert.Equal(1, Volatile.Read(ref captures));
    }

    [Theory]
    [InlineData(SsrMode.Preferred, true)]
    [InlineData(SsrMode.Required, false)]
    public async Task Failed_generation_never_counts_as_warm(SsrMode mode, bool ready)
    {
        var ssr = new SsrOptions { Mode = mode };
        using var warmup = new SsrWorkerWarmup(ssr, _ => Task.FromResult("warm"u8.ToArray()), NullLogger.Instance);
        ssr.Warmup = warmup;
        using var engine = await StartAsync(Bundle("""
            globalThis.renderInertiaPage = json => {
              if (json === 'warm') throw Error('failed')
              return { head: [], body: 'ok' }
            }
            """), ssr: ssr);
        Assert.Equal(ready, engine.IsReady);
        Assert.Equal(0, engine.WarmWorkers);
        if (ready)
        {
            using var render = Assert.IsType<SsrRender>((await RenderAsync(engine, "{}"u8.ToArray())).Render);
            Assert.Equal("ok", Encoding.UTF8.GetString(render.Body.Span));
        }
    }

    [Fact]
    public async Task Reload_warms_new_isolates_before_publishing_the_bundle()
    {
        Native.Require();
        var ssr = new SsrOptions { Mode = SsrMode.Required };
        var captures = 0;
        using var warmup = new SsrWorkerWarmup(ssr, _ =>
        {
            Interlocked.Increment(ref captures);
            return Task.FromResult("warm"u8.ToArray());
        }, NullLogger.Instance);
        ssr.Warmup = warmup;
        var path = Bundle(Script("old"));
        var options = new QuickJsSsrOptions { BundlePath = path, Workers = 2 };
        using var engine = ReloadingSsrEngine.Create(path, _root, true,
            () => new QuickJsEngine(options, ssr, _root, NullLogger.Instance), NullLogger.Instance);
        var token = TestContext.Current.CancellationToken;
        await engine.StartAsync(token);
        Assert.True(engine.IsReady);
        File.WriteAllText(path, Script("updated"));
        using var render = Assert.IsType<SsrRender>((await engine.RenderAsync("visitor"u8.ToArray(), token)).Render);
        Assert.Equal("updated:true", Encoding.UTF8.GetString(render.Body.Span));
        Assert.Equal(1, captures); // the reload reuses the page captured at startup

        static string Script(string marker) => $$"""
            let warm = false
            globalThis.renderInertiaPage = json => {
              if (json === 'warm') warm = true
              return { head: [], body: '{{marker}}:' + warm }
            }
            """;
    }

    [Fact]
    public async Task A_stalled_page_build_cannot_block_startup_past_the_deadline()
    {
        var ssr = new SsrOptions { Mode = SsrMode.Required, WorkerWarmupTimeout = TimeSpan.FromMilliseconds(250) };
        var gate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var warmup = new SsrWorkerWarmup(ssr, _ => gate.Task, NullLogger.Instance);
        ssr.Warmup = warmup;
        try
        {
            using var engine = await StartAsync(Bundle("globalThis.renderInertiaPage = () => ({ head: [], body: 'ok' })"), ssr: ssr)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(engine.IsReady);
            Assert.Equal(0, engine.WarmWorkers);
        }
        finally { gate.TrySetResult([]); }
    }

    [Theory]
    [InlineData("react", "home")]
    [InlineData("react", "todos-25")]
    [InlineData("react", "todos-100")]
    [InlineData("vue", "home")]
    [InlineData("vue", "todos-25")]
    [InlineData("vue", "todos-100")]
    [InlineData("svelte", "home")]
    [InlineData("svelte", "todos-25")]
    [InlineData("svelte", "todos-100")]
    public async Task Pages_render_as_the_node_server_renders_them(string framework, string page)
    {
        using var engine = await StartAsync(Fixture(framework, "embedded.js"));
        Assert.True(engine.IsReady);
        var golden = File.ReadAllText(Fixture(framework, page + ".html")).TrimEnd('\n', '\r');
        for (var i = 0; i < 3; i++)
        {
            var result = await RenderAsync(engine, Page(page));
            using var render = Assert.IsType<SsrRender>(result.Render);
            Assert.Equal(golden, Normalize(render));
        }
    }

    [Theory]
    [InlineData("react", "todos-25")]
    [InlineData("vue", "todos-25")]
    [InlineData("svelte", "todos-100")]
    public async Task A_head_and_body_object_renders_the_same_page_as_its_json_text(string framework, string page)
    {
        // The fixture bundles return JSON text; this one returns the object that text encodes.
        var bundle = Bundle(File.ReadAllText(Fixture(framework, "embedded.js")) + """
            ;{ const render = globalThis.renderInertiaPage; globalThis.renderInertiaPage = async json => JSON.parse(await render(json)) }
            """);
        using var engine = await StartAsync(bundle);
        var golden = File.ReadAllText(Fixture(framework, page + ".html")).TrimEnd('\n', '\r');
        for (var i = 0; i < 2; i++)
        {
            using var render = Assert.IsType<SsrRender>((await RenderAsync(engine, Page(page))).Render);
            Assert.Equal(golden, Normalize(render));
        }
    }

    [Theory]
    [InlineData("""({ head: ["<title>é</title>", "<meta>"], body: "<div>✓</div>" })""", "<title>é</title>\n<meta>\n<!--inertia-body-->\n<div>✓</div>")]
    [InlineData("""Promise.resolve({ head: [], body: "" })""", "\n<!--inertia-body-->\n")]
    public async Task A_head_and_body_object_is_read_without_json(string value, string expected)
    {
        using var engine = await StartAsync(Bundle($"globalThis.renderInertiaPage = () => {value}"));
        using var render = Assert.IsType<SsrRender>((await RenderAsync(engine, "{}"u8.ToArray())).Render);
        Assert.Equal(expected, Normalize(render));
    }

    [Theory]
    [InlineData("""({ head: "<title>", body: "" })""", "RenderError")]
    [InlineData("""({ head: [1], body: "" })""", "RenderError")]
    [InlineData("""({ head: [], body: 1 })""", "RenderError")]
    [InlineData("""({ get head() { throw new Error("no head") }, body: "" })""", "RenderError")]
    [InlineData("""({ head: [], body: "\uD800" })""", "InvalidResponse")]
    public async Task Head_and_body_objects_of_the_wrong_shape_fail_and_the_worker_recovers(string value, string failure)
    {
        using var engine = await StartAsync(Bundle($$"""
            let calls = 0
            globalThis.renderInertiaPage = () => ++calls === 1 ? {{value}} : { head: [], body: "ok" }
            """));
        Assert.Equal(Enum.Parse<SsrFailure>(failure), (await RenderAsync(engine, "{}"u8.ToArray())).Failure);
        using var render = Assert.IsType<SsrRender>((await RenderAsync(engine, "{}"u8.ToArray())).Render);
        Assert.Equal("ok", Encoding.UTF8.GetString(render.Body.Span));
    }

    [Fact]
    public async Task A_head_and_body_object_over_the_response_limit_is_too_large()
    {
        using var engine = await StartAsync(Bundle("""globalThis.renderInertiaPage = () => ({ head: [], body: "x".repeat(1000) })"""),
            ssr: new SsrOptions { MaxResponseBytes = 100 });
        Assert.Equal(SsrFailure.ResponseTooLarge, (await RenderAsync(engine, "{}"u8.ToArray())).Failure);
    }

    [Fact]
    public async Task A_synchronous_render_function_is_supported()
    {
        using var engine = await StartAsync(Bundle("""globalThis.renderInertiaPage = (json) => JSON.stringify({ head: ["<title>t</title>"], body: "<div>" + JSON.parse(json).component + "</div>" })"""));
        using var render = (await RenderAsync(engine, """{"component":"Sync"}"""u8.ToArray())).Render!;
        Assert.Equal("<title>t</title>\n<!--inertia-body-->\n<div>Sync</div>", Normalize(render));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_render_can_capture_bounded_console_messages_for_its_component(bool enabled)
    {
        Native.Require();
        var script = Bundle("""
            globalThis.renderInertiaPage = json => {
              if (JSON.parse(json).component === "Logging") {
                console.warn("first\nline", { toString() { throw new Error("must not inspect values") } });
                for (let i = 0; i < 100; i++) console.error("x".repeat(510));
              }
              return JSON.stringify({ head: [], body: "<p>ok</p>" });
            };
            """);
        var logger = new ConsoleLogger();
        var options = new QuickJsSsrOptions { BundlePath = script, Workers = 1, LogJavaScriptConsole = enabled };
        using var engine = new QuickJsEngine(options, new SsrOptions(), _root, logger);
        await engine.StartAsync(TestContext.Current.CancellationToken);
        using var logged = Assert.IsType<SsrRender>((await RenderAsync(engine, """{"component":"Logging","props":{"token":"unused-private-marker"}}"""u8.ToArray())).Render);
        var messages = logger.Events.Where(item => item.Message.Contains("SSR console", StringComparison.Ordinal)).ToArray();
        if (enabled)
        {
            Assert.Contains((LogLevel.Warning, "quickjs SSR console (Logging) first line [value]"), messages);
            Assert.InRange(messages.Length, 2, 16);
            Assert.InRange(messages.Sum(item => Encoding.UTF8.GetByteCount(item.Message.Split(") ", 2)[1])), 1, 2048);
            Assert.DoesNotContain(messages, item => item.Message.Contains("unused-private-marker", StringComparison.Ordinal));
        }
        else Assert.Empty(messages);

        var before = logger.Events.Count;
        using var next = Assert.IsType<SsrRender>((await RenderAsync(engine, """{"component":"Silent"}"""u8.ToArray())).Render);
        Assert.Equal(before, logger.Events.Count);
    }

    private sealed class ConsoleLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Events { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Events.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task A_script_past_the_deadline_is_interrupted_and_the_worker_recovers()
    {
        using var engine = await StartAsync(Bundle("""
            globalThis.renderInertiaPage = (json) => {
              if (JSON.parse(json).component === "Loop") for (;;) {}
              return JSON.stringify({ head: [], body: "<p>ok</p>" })
            }
            """));
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var result = await RenderUntilAsync(engine, """{"component":"Loop"}"""u8.ToArray(), deadline.Token);
        Assert.Equal(SsrFailure.Timeout, result.Failure);
        Assert.Equal(1, Recycled(engine, 1));

        using var next = (await RenderAsync(engine, """{"component":"Ok"}"""u8.ToArray())).Render!;
        Assert.Equal("<p>ok</p>", Encoding.UTF8.GetString(next.Body.Span));
    }

    [Fact]
    public async Task A_render_over_the_memory_limit_fails_and_the_worker_recovers()
    {
        using var engine = await StartAsync(Bundle("""
            globalThis.renderInertiaPage = (json) => {
              if (JSON.parse(json).component === "Big") { const a = []; for (;;) a.push(new Array(10000).fill(1)) }
              return JSON.stringify({ head: [], body: "<p>ok</p>" })
            }
            """), o => o.MemoryLimitBytes = 16 * 1024 * 1024);
        // A second allocation failure while building the exception stack used to terminate the process.
        // Exercise repeated failures and verify that each replacement runtime can render a normal page.
        var large = """{"component":"Big"}"""u8.ToArray();
        var small = """{"component":"Ok"}"""u8.ToArray();
        for (var attempt = 1; attempt <= 8; attempt++)
        {
            var result = await RenderAsync(engine, large);
            Assert.Equal(SsrFailure.RenderError, result.Failure);
            Assert.Contains("MemoryLimitBytes", result.Message, StringComparison.Ordinal);
            Assert.Equal(attempt, Recycled(engine, attempt));
            using var render = Assert.IsType<SsrRender>((await RenderAsync(engine, small)).Render);
            Assert.Equal("<p>ok</p>", Encoding.UTF8.GetString(render.Body.Span));
        }
    }

    [Fact]
    public async Task Workers_recycle_their_runtime_after_the_configured_renders_and_keep_the_output()
    {
        using var engine = await StartAsync(Fixture("svelte", "embedded.js"), o => o.RecycleAfterRenders = 3);
        var golden = File.ReadAllText(Fixture("svelte", "home.html")).TrimEnd('\n', '\r');
        for (var i = 0; i < 7; i++)
        {
            using var render = (await RenderAsync(engine, Page("home"))).Render!;
            Assert.Equal(golden, Normalize(render));
        }

        Assert.Equal(2, Recycled(engine, 2));
    }

    [Fact]
    public async Task A_heap_above_the_limit_recycles_the_runtime()
    {
        using var engine = await StartAsync(Fixture("react", "embedded.js"), o => o.MaxHeapBytes = 1);
        for (var i = 0; i < 50; i++) (await RenderAsync(engine, Page("home"))).Render!.Dispose();
        Assert.Equal(1, Recycled(engine, 1)); // read every 50 renders
    }

    [Fact]
    public async Task Script_errors_are_render_errors_with_their_stack()
    {
        using var engine = await StartAsync(Bundle("""globalThis.renderInertiaPage = async () => { throw new TypeError("window is not defined") }"""));
        var result = await RenderAsync(engine, "{}"u8.ToArray());
        Assert.Equal(SsrFailure.RenderError, result.Failure);
        Assert.Equal("TypeError: window is not defined", result.Message);
        Assert.Contains("bundle.js", result.Stack, StringComparison.Ordinal);
        Assert.Equal(0, engine.Recycles); // nothing left queued, so the runtime is kept
    }

    [Theory]
    [InlineData("new Promise(() => {})", "RenderError")]
    [InlineData("'not json'", "InvalidResponse")]
    [InlineData("42", "RenderError")]
    public async Task Results_that_are_not_a_page_fail(string value, string failure)
    {
        using var engine = await StartAsync(Bundle($"globalThis.renderInertiaPage = () => {value}"));
        Assert.Equal(Enum.Parse<SsrFailure>(failure), (await RenderAsync(engine, "{}"u8.ToArray())).Failure);
    }

    [Fact]
    public async Task Output_over_the_response_limit_is_not_parsed()
    {
        var ssr = new SsrOptions { MaxResponseBytes = 100 };
        using var engine = await StartAsync(Fixture("react", "embedded.js"), ssr: ssr);
        Assert.Equal(SsrFailure.ResponseTooLarge, (await RenderAsync(engine, Page("todos-25"))).Failure);
    }

    [Fact]
    public async Task A_missing_bundle_or_one_without_the_render_function_is_not_ready()
    {
        using var missing = await StartAsync(Path.Join(_root, "missing.js"));
        Assert.False(missing.IsReady);
        Assert.Equal(SsrFailure.Unknown, (await RenderAsync(missing, "{}"u8.ToArray())).Failure);

        using var empty = await StartAsync(Bundle("globalThis.other = 1"));
        Assert.False(empty.IsReady);
        using var invalid = await StartAsync(Bundle("this is not javascript"));
        Assert.False(invalid.IsReady);
    }

    [Fact]
    public async Task Cancelling_startup_stops_a_bundle_whose_top_level_code_does_not_finish()
    {
        Native.Require();
        var options = new QuickJsSsrOptions { BundlePath = Bundle("for (;;) {}"), Workers = 2 };
        using var engine = new QuickJsEngine(options, new SsrOptions(), AppContext.BaseDirectory, NullLogger.Instance);
        using var startup = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var start = engine.StartAsync(startup.Token);
        Assert.Same(start, await Task.WhenAny(start, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.False(engine.IsReady);
    }

    [Fact]
    public async Task A_bundle_that_does_not_finish_loading_within_the_startup_timeout_is_not_ready()
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var engine = await StartAsync(Bundle("for (;;) {}"), o => (o.Workers, o.StartupTimeout) = (2, TimeSpan.FromMilliseconds(300)));
        Assert.False(engine.IsReady);
        Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_render_completes_before_its_worker_reloads_the_bundle()
    {
        // Loading takes 500 ms; with a recycle after every render, the render itself must not wait for the reload.
        using var engine = await StartAsync(Bundle("""
            { const end = Date.now() + 500; while (Date.now() < end) {} }
            globalThis.renderInertiaPage = () => JSON.stringify({ head: [], body: "<p>ok</p>" })
            """), o => o.RecycleAfterRenders = 1);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using (var render = (await RenderAsync(engine, "{}"u8.ToArray())).Render!) Assert.Equal("<p>ok</p>", Encoding.UTF8.GetString(render.Body.Span));
        Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
        Assert.NotNull((await RenderAsync(engine, "{}"u8.ToArray())).Render); // waits for the reload, then renders
        Assert.Equal(2, Recycled(engine, 2));
    }

    // "sync" queues a job and returns at once; "throw" queues one and throws; any other page reports, before any job runs, how many ran.
    private const string JobsBundle = """
        let ran = 0
        globalThis.renderInertiaPage = (json) => {
          const kind = JSON.parse(json).kind
          if (kind === "sync" || kind === "throw") Promise.resolve().then(() => { ran++ })
          if (kind === "throw") throw new Error("failed")
          return kind === "sync" ? JSON.stringify({ head: [], body: "sync" }) : Promise.resolve(JSON.stringify({ head: [], body: String(ran) }))
        }
        """;

    [Fact]
    public async Task Jobs_a_synchronous_render_queues_run_within_that_render()
    {
        using var engine = await StartAsync(Bundle(JobsBundle));
        (await RenderAsync(engine, """{"kind":"sync"}"""u8.ToArray())).Render!.Dispose();
        using var render = (await RenderAsync(engine, """{"kind":"count"}"""u8.ToArray())).Render!;
        Assert.Equal("1", Encoding.UTF8.GetString(render.Body.Span));
        Assert.Equal(0, engine.Recycles);
    }

    [Fact]
    public async Task Jobs_a_failed_render_leaves_never_run_in_another_render()
    {
        using var engine = await StartAsync(Bundle(JobsBundle));
        Assert.Equal(SsrFailure.RenderError, (await RenderAsync(engine, """{"kind":"throw"}"""u8.ToArray())).Failure);
        using var render = (await RenderAsync(engine, """{"kind":"count"}"""u8.ToArray())).Render!;
        Assert.Equal("0", Encoding.UTF8.GetString(render.Body.Span)); // a fresh runtime
        Assert.Equal(1, Recycled(engine, 1));
    }

    [Fact]
    public async Task Renders_run_on_every_worker_at_once()
    {
        using var engine = await StartAsync(Fixture("react", "embedded.js"), o => o.Workers = 4);
        var golden = File.ReadAllText(Fixture("react", "todos-25.html")).TrimEnd('\n', '\r');
        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => RenderAsync(engine, Page("todos-25"))));
        foreach (var result in results)
        {
            using var render = result.Render!;
            Assert.Equal(golden, Normalize(render));
        }
    }

    [Fact]
    public async Task Dispatch_is_bounded_even_when_waiting_requests_keep_cancelling()
    {
        using var engine = await StartAsync(Bundle("globalThis.renderInertiaPage = () => { for (;;) {} }"));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var page = "{}"u8.ToArray();
        var running = RenderUntilAsync(engine, page, stop.Token);
        try
        {
            for (var i = 0; i < 100; i++)
            {
                using var cancel = new CancellationTokenSource();
                var queued = RenderUntilAsync(engine, page, cancel.Token);
                await cancel.CancelAsync();
                var result = await queued.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
                if (result.Failure == SsrFailure.Overloaded) return;
                Assert.Equal(SsrFailure.Timeout, result.Failure);
            }

            Assert.Fail("Cancelled renders accumulated without a dispatch limit.");
        }
        finally
        {
            await stop.CancelAsync();
            await running;
        }
    }

    [Fact]
    public async Task A_render_cancelled_while_queued_completes_at_once_and_is_never_run()
    {
        using var engine = await StartAsync(Bundle("""
            let runs = 0
            globalThis.renderInertiaPage = () => { runs++; const end = Date.now() + 300; while (Date.now() < end) {} return JSON.stringify({ head: [], body: String(runs) }) }
            """));
        var running = RenderAsync(engine, "{}"u8.ToArray());
        using var cancel = new CancellationTokenSource();
        var queued = RenderUntilAsync(engine, "{}"u8.ToArray(), cancel.Token);
        await cancel.CancelAsync();

        Assert.Equal(SsrFailure.Timeout, (await queued.WaitAsync(TimeSpan.FromMilliseconds(250), TestContext.Current.CancellationToken)).Failure);
        Assert.False(running.IsCompleted); // completed while the worker was still busy, so the worker never reads its page
        using (var first = (await running).Render!) Assert.Equal("1", Encoding.UTF8.GetString(first.Body.Span));
        using var next = (await RenderAsync(engine, "{}"u8.ToArray())).Render!;
        Assert.Equal("2", Encoding.UTF8.GetString(next.Body.Span)); // the cancelled render never ran
        Assert.Equal(0, engine.Recycles);
    }

    [Fact]
    public async Task Disposing_finishes_queued_renders_and_refuses_new_ones()
    {
        var engine = await StartAsync(Fixture("react", "embedded.js"));
        var renders = Enumerable.Range(0, 5).Select(_ => RenderAsync(engine, Page("home"))).ToArray();
        engine.Dispose();
        foreach (var render in renders) (await render).Render?.Dispose();
        Assert.False(engine.IsReady);
        Assert.Equal(SsrFailure.Unknown, (await RenderAsync(engine, Page("home"))).Failure);
    }
}
