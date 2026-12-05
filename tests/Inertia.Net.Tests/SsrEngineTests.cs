using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

/// <summary>An embedded renderer (<see cref="SsrOptions.UseEngine"/>) goes through the gateway's policy, cache, breaker and fallbacks.</summary>
public sealed class SsrEngineTests
{
    private const string Body = "<div data-server-rendered=\"true\" id=\"app\"><h1>engine</h1></div>";

    private sealed class FakeEngine : ISsrEngine
    {
        public Func<CancellationToken, ValueTask<SsrEngineResult>> Render { get; set; } =
            _ => ValueTask.FromResult(SsrEngineResult.Rendered(new SsrRender("<title>T</title>", Body)));

        public bool Ready { get; set; } = true;

        public int Renders;

        public bool Disposed { get; private set; }

        public string? LastPage { get; private set; }

        public string Name => "fake";

        public bool IsReady => Ready && !Disposed;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Renders);
            LastPage = Encoding.UTF8.GetString(pageJson.Span);
            return Render(cancellationToken);
        }

        public void Dispose() => Disposed = true;
    }

    private static async Task<Harness> StartAsync(FakeEngine engine, Action<InertiaOptions>? configure = null, bool start = true)
    {
        var harness = new Harness(o =>
        {
            o.Ssr.UseEngine("UseFake", _ => engine);
            configure?.Invoke(o);
        });
        if (start) await harness.Services.GetRequiredService<SsrNodeProcess>().StartAsync(TestContext.Current.CancellationToken);
        return harness;
    }

    private static Task<string> GetAsync(Harness harness, string url = "/") =>
        Harness.ExecuteAsync(harness.Context(url), Render("Home", new InertiaProps { ["a"] = 1 }));

    [Fact]
    public async Task Pages_are_rendered_by_the_engine_in_preferred_mode()
    {
        var engine = new FakeEngine();
        var harness = await StartAsync(engine);

        Assert.Equal(SsrMode.Preferred, harness.Services.GetRequiredService<IOptions<InertiaOptions>>().Value.Ssr.Mode);
        var html = await GetAsync(harness);
        Assert.Contains(Body, html, StringComparison.Ordinal);
        Assert.Contains("<title>T</title>", html, StringComparison.Ordinal);
        Assert.Contains("\"component\":\"Home\"", engine.LastPage, StringComparison.Ordinal);
        Assert.Equal(1, engine.Renders);
    }

    [Fact]
    public async Task An_engine_that_is_not_started_or_ready_falls_back_to_client_rendering()
    {
        var engine = new FakeEngine();
        var unstarted = await StartAsync(engine, start: false);
        Assert.DoesNotContain("data-server-rendered", await GetAsync(unstarted), StringComparison.Ordinal);

        var notReady = await StartAsync(new FakeEngine { Ready = false });
        Assert.DoesNotContain("data-server-rendered", await GetAsync(notReady), StringComparison.Ordinal);
        Assert.Equal(0, engine.Renders);
    }

    [Fact]
    public async Task A_required_engine_that_is_not_ready_fails_at_startup_and_per_page()
    {
        var engine = new FakeEngine { Ready = false };
        var harness = new Harness(o =>
        {
            o.Ssr.UseEngine("UseFake", _ => engine);
            o.Ssr.Mode = SsrMode.Required;
        });
        var startup = await Assert.ThrowsAsync<InertiaSsrException>(() =>
            harness.Services.GetRequiredService<SsrNodeProcess>().StartAsync(TestContext.Current.CancellationToken));
        Assert.Equal("startup", startup.Type);
        var page = await Assert.ThrowsAsync<InertiaSsrException>(() => GetAsync(harness));
        Assert.Equal("not-ready", page.Type);
    }

    [Fact]
    public async Task A_render_error_is_reported_with_its_stack_and_falls_back()
    {
        var failures = new List<SsrRenderFailed>();
        var engine = new FakeEngine { Render = _ => ValueTask.FromResult(SsrEngineResult.Failed(SsrFailure.RenderError, "boom", "at Home")) };
        var harness = await StartAsync(engine, o => o.Ssr.OnRenderFailed = failures.Add);

        Assert.DoesNotContain("data-server-rendered", await GetAsync(harness, "/page"), StringComparison.Ordinal);
        var failure = Assert.Single(failures);
        Assert.Equal("boom", failure.Error);
        Assert.Equal("render", failure.Type);
        Assert.Equal("at Home", failure.Stack);
        Assert.Equal("/page", failure.Url);
    }

    [Fact]
    public async Task A_render_past_the_deadline_is_a_timeout_and_counts_toward_the_circuit()
    {
        var failures = new List<SsrRenderFailed>();
        var engine = new FakeEngine
        {
            Render = async cancellationToken =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return default;
            },
        };
        var harness = await StartAsync(engine, o =>
        {
            o.Ssr.Timeout = TimeSpan.FromMilliseconds(50);
            o.Ssr.CircuitBreaker.FailureThreshold = 2;
            o.Ssr.OnRenderFailed = failures.Add;
        });

        for (var i = 0; i < 3; i++)
        {
            Assert.DoesNotContain("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        }

        Assert.All(failures, f => Assert.Equal("timeout", f.Type));
        Assert.Equal(2, engine.Renders); // the third page finds the circuit open
        var health = new InertiaSsrHealthCheck(harness.Services.GetRequiredService<SsrGateway>()).Check(HealthStatus.Unhealthy);
        Assert.Equal(HealthStatus.Unhealthy, health.Status);
        Assert.Contains("embedded", health.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_page_is_an_invalid_response()
    {
        var failures = new List<SsrRenderFailed>();
        var engine = new FakeEngine { Render = _ => ValueTask.FromResult(SsrEngineResult.Rendered(new SsrRender("", ""))) };
        var harness = await StartAsync(engine, o => o.Ssr.OnRenderFailed = failures.Add);

        Assert.DoesNotContain("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        Assert.Equal("response", Assert.Single(failures).Type);
    }

    [Fact]
    public async Task A_render_over_the_response_limit_is_not_served()
    {
        var failures = new List<SsrRenderFailed>();
        var harness = await StartAsync(new FakeEngine(), o =>
        {
            o.Ssr.MaxResponseBytes = Body.Length;
            o.Ssr.OnRenderFailed = failures.Add;
        });

        Assert.DoesNotContain("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        Assert.Equal("response-too-large", Assert.Single(failures).Type);
    }

    [Theory]
    [InlineData(SsrMode.Preferred)]
    [InlineData(SsrMode.Required)]
    public async Task An_engine_that_cannot_be_created_follows_the_mode(SsrMode mode)
    {
        var harness = new Harness(o =>
        {
            o.Ssr.UseEngine("UseFake", _ => throw new DllNotFoundException("inertia_fake"));
            o.Ssr.Mode = mode;
        });
        var starting = harness.Services.GetRequiredService<SsrNodeProcess>().StartAsync(TestContext.Current.CancellationToken);
        if (mode == SsrMode.Required)
        {
            Assert.Equal("startup", (await Assert.ThrowsAsync<InertiaSsrException>(() => starting)).Type);
            return;
        }

        await starting;
        Assert.DoesNotContain("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cached_render_skips_the_engine()
    {
        var engine = new FakeEngine();
        var harness = await StartAsync(engine, o => o.Ssr.Cache.Duration = TimeSpan.FromMinutes(1));

        Assert.Contains(Body, await GetAsync(harness), StringComparison.Ordinal);
        Assert.Contains(Body, await GetAsync(harness), StringComparison.Ordinal);
        Assert.Equal(1, engine.Renders);
    }

    [Fact]
    public async Task Stopping_disposes_the_engine_and_stops_renders()
    {
        var engine = new FakeEngine();
        var harness = await StartAsync(engine);
        var process = harness.Services.GetRequiredService<SsrNodeProcess>();
        Assert.True(process.IsReady);

        await process.StopAsync(TestContext.Current.CancellationToken);
        Assert.True(engine.Disposed);
        Assert.False(process.IsReady);
        Assert.DoesNotContain("data-server-rendered", await GetAsync(harness), StringComparison.Ordinal);
        Assert.Equal(0, engine.Renders);
    }

    [Theory]
    [InlineData(true, "remove Ssr.UseNodeProcess()")]
    [InlineData(false, "Ssr.Urls is not used with Ssr.UseFake()")]
    public void An_engine_cannot_be_combined_with_ssr_servers(bool nodeProcess, string message)
    {
        var options = new InertiaOptions();
        options.Ssr.UseEngine("UseFake", _ => new FakeEngine());
        if (nodeProcess) options.Ssr.UseNodeProcess();
        else options.Ssr.Urls.Add("http://127.0.0.1:13714");

        var result = new InertiaOptionsValidator().Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(message, result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, 8, 2)]
    [InlineData(null, 8, 8)]
    [InlineData(16, 8, 8)]
    public void An_engine_has_no_more_render_slots_than_its_capacity(int? capacity, int maxActive, int permits)
    {
        var ssr = new SsrOptions();
        ssr.UseEngine("UseFake", _ => new FakeEngine(), capacity);
        ssr.Concurrency.MaxActive = maxActive;
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new InertiaMetrics(services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        using var engine = new SsrEndpoint("0", "embedded", "", 0, ssr, TimeProvider.System, metrics);
        using var dev = new SsrEndpoint("dev", "http://localhost:5173", "/__inertia_ssr", null, ssr, TimeProvider.System, metrics);

        Assert.Equal(permits, engine.Limiter!.GetStatistics()!.CurrentAvailablePermits);
        Assert.Equal(maxActive, dev.Limiter!.GetStatistics()!.CurrentAvailablePermits); // the Vite dev server is not the engine
    }

    [Fact]
    public void An_engine_keeps_its_render_slots_when_the_limit_is_disabled()
    {
        var ssr = new SsrOptions();
        ssr.UseEngine("UseFake", _ => new FakeEngine(), capacity: 2);
        ssr.Concurrency.MaxActive = 0;
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var metrics = new InertiaMetrics(services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        using var engine = new SsrEndpoint("0", "embedded", "", 0, ssr, TimeProvider.System, metrics);
        using var dev = new SsrEndpoint("dev", "http://localhost:5173", "/__inertia_ssr", null, ssr, TimeProvider.System, metrics);

        // Renders beyond the engine's workers wait in the gateway, within the render deadline, rather than in the engine's own queue.
        Assert.Equal(2, engine.Limiter!.GetStatistics()!.CurrentAvailablePermits);
        Assert.Null(dev.Limiter);
    }
}
