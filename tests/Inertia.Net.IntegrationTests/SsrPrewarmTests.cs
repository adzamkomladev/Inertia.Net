using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Inertia.Net.IntegrationTests;

/// <summary><see cref="SsrCacheOptions.PrewarmPaths"/> and <see cref="IInertiaSsrPrewarmer"/>: pages rendered before the first visit.</summary>
public sealed class SsrPrewarmTests
{
    private sealed class Renderer : HttpMessageHandler
    {
        public ConcurrentDictionary<string, int> Calls { get; } = new();

        public int Total => Calls.Values.Sum();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var server = request.RequestUri!.Host;
            var call = Calls.AddOrUpdate(server, 1, (_, count) => count + 1);
            var json = $$"""{"head":[],"body":"<div id=\"app\" data-server-rendered=\"true\">{{server}} render {{call}}</div>"}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private sealed record Seen(string Path, bool Prewarm, int Cookies, string? Accept);

    private static readonly ConcurrentQueue<string> Completed = new();

    private static async Task<(WebApplication App, Renderer Renderer, ConcurrentQueue<Seen> Seen)> StartAsync(string[] paths, string[]? spPaths = null, bool globalCache = true)
    {
        var renderer = new Renderer();
        var seen = new ConcurrentQueue<Seen>();
        var root = Path.Join(Path.GetTempPath(), "inertia-prewarm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Join(root, "app.html"), "<html><body>@inertia</body></html>");
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root, EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHttpClient(SsrGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer);
        void Configure(InertiaOptions o, string server, string[] warm)
        {
            o.Version = "1";
            o.Ssr.Mode = SsrMode.Preferred;
            o.Ssr.Urls.Add("http://" + server);
            o.Ssr.Cache.Duration = globalCache ? TimeSpan.FromMinutes(5) : TimeSpan.Zero;
            o.Ssr.Cache.RenderBehind = true; // a visit that misses is rendered on the client: a server render in it is a cache hit
            foreach (var path in warm) o.Ssr.Cache.PrewarmPaths.Add(path);
        }

        builder.Services.AddInertia(o => Configure(o, "main", paths));
        if (spPaths is not null) builder.Services.AddInertia("sp", o => Configure(o, "sp", spPaths));
        var app = builder.Build();
        app.Use((http, next) =>
        {
            seen.Enqueue(new Seen(http.Request.Path + http.Request.QueryString, http.Request.Headers.ContainsKey("X-Inertia-Prewarm"),
                http.Request.Cookies.Count, http.Request.Headers.Accept));
            if (http.Request.Path == "/callbacks")
            {
                http.Response.OnCompleted(() =>
                {
                    Completed.Enqueue("done");
                    return Task.CompletedTask;
                });
                http.Response.OnStarting(() => throw new InvalidOperationException("starting failed"));
                return Task.CompletedTask;
            }

            return next(http);
        });
        if (spPaths is not null)
        {
            app.Map("/dashboard", branch =>
            {
                branch.UseInertia("sp");
                branch.Run(http => Render("Dashboard").ExecuteAsync(http));
            });
        }

        app.UseInertia();
        app.UseRouting();
        app.MapGet("/", () => Render("Home"));
        app.MapGet("/users", (string? page) => Render("Users", new InertiaProps { ["page"] = page }).WithSsrCache(TimeSpan.FromMinutes(5)));
        app.MapGet("/boom", IResult () => throw new InvalidOperationException("boom"));
        app.MapGet("/articles/{slug}", (string slug) => slug == "café" ? Render("Article") : Results.NotFound());
        app.MapGet("/warm", async (HttpContext http, IHttpContextAccessor accessor, IInertiaSsrPrewarmer prewarmer) =>
        {
            await prewarmer.WarmAsync(["/"], http.RequestAborted);
            return ReferenceEquals(accessor.HttpContext, http) ? "kept" : "lost";
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        return (app, renderer, seen);
    }

    // The renderer is called before the gateway caches its result, so tests wait for the whole warm-up instead.
    private static Task WarmedAsync(WebApplication app) =>
        app.Services.GetRequiredService<SsrPrewarmer>().Warming.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private static async Task<string> VisitAsync(WebApplication app, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", "session=visitor");
        using var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_first_visit_to_a_warmed_page_is_a_cache_hit()
    {
        var (app, renderer, _) = await StartAsync(["/", "/users?page=2"]);
        await using var _app = app;
        await WarmedAsync(app);

        Assert.Contains("main render", await VisitAsync(app, "/"), StringComparison.Ordinal);
        Assert.Contains("main render", await VisitAsync(app, "/users?page=2"), StringComparison.Ordinal);
        Assert.Equal(2, renderer.Total);

        // A page that was not warmed misses (and is rendered behind).
        Assert.DoesNotContain("data-server-rendered", await VisitAsync(app, "/users?page=3"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Prewarm_fills_each_selected_query_variant_with_per_response_caching()
    {
        var (app, renderer, seen) = await StartAsync(["/users?page=1", "/users?page=2", "/", "/users?page=1"], globalCache: false);
        await using var _app = app;
        await WarmedAsync(app);

        Assert.Single(seen, visit => visit is { Prewarm: true, Path: "/users?page=1" });
        Assert.Equal(2, renderer.Total);
        Assert.Contains("main render", await VisitAsync(app, "/users?page=1"), StringComparison.Ordinal);
        Assert.Contains("main render", await VisitAsync(app, "/users?page=2"), StringComparison.Ordinal);
        Assert.Equal(2, renderer.Total);

        Assert.Contains("main render", await VisitAsync(app, "/"), StringComparison.Ordinal);
        Assert.Equal(3, renderer.Total);
    }

    [Fact]
    public async Task Prewarm_requests_are_anonymous_html_visits()
    {
        var (app, renderer, seen) = await StartAsync(["/"]);
        await using var _app = app;
        await WarmedAsync(app);

        var prewarm = Assert.Single(seen, s => s.Prewarm);
        Assert.Equal("/", prewarm.Path);
        Assert.Equal(0, prewarm.Cookies);
        Assert.Equal("text/html", prewarm.Accept);
    }

    [Fact]
    public async Task A_failing_path_does_not_stop_the_others()
    {
        var (app, renderer, seen) = await StartAsync(["/boom", "/missing", "/"]);
        await using var _app = app;
        await WarmedAsync(app);

        Assert.Equal(3, seen.Count(s => s.Prewarm));
        Assert.Contains("main render 1", await VisitAsync(app, "/"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_mount_warms_its_paths_with_its_own_renderer()
    {
        var (app, renderer, _) = await StartAsync(["/"], spPaths: ["/dashboard"]);
        await using var _app = app;
        await WarmedAsync(app);

        Assert.Contains("main render 1", await VisitAsync(app, "/"), StringComparison.Ordinal);
        Assert.Contains("sp render 1", await VisitAsync(app, "/dashboard"), StringComparison.Ordinal);
        Assert.Equal(1, renderer.Calls["main"]);
        Assert.Equal(1, renderer.Calls["sp"]);
    }

    [Fact]
    public async Task Pages_can_be_warmed_on_demand()
    {
        var (app, renderer, _) = await StartAsync([]);
        await using var _app = app;
        var prewarmer = app.Services.GetRequiredService<IInertiaSsrPrewarmer>();

        await prewarmer.WarmAsync(["/users?page=5", "/"], TestContext.Current.CancellationToken);
        Assert.Equal(2, renderer.Total);
        Assert.Contains("main render", await VisitAsync(app, "/users?page=5"), StringComparison.Ordinal);
        Assert.Equal(2, renderer.Total);
        foreach (var invalid in new[] { "users", "//other-host/users", "/users#section" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => prewarmer.WarmAsync(["/users?page=6", invalid], TestContext.Current.CancellationToken));
        }

        Assert.Equal(2, renderer.Total);
    }

    [Fact]
    public async Task Warming_from_a_request_keeps_its_http_context()
    {
        var (app, renderer, _) = await StartAsync([]);
        await using var _app = app;

        Assert.Equal("kept", await app.GetTestClient().GetStringAsync("/warm", TestContext.Current.CancellationToken));
        Assert.Equal(1, renderer.Total);
    }

    [Fact]
    public async Task Encoded_paths_are_routed_decoded()
    {
        var (app, renderer, _) = await StartAsync(["/articles/caf%C3%A9"]);
        await using var _app = app;
        await WarmedAsync(app);

        Assert.Contains("main render 1", await VisitAsync(app, "/articles/caf%C3%A9"), StringComparison.Ordinal);
        Assert.Equal(1, renderer.Total);
    }

    [Fact]
    public async Task A_status_a_starting_callback_sets_is_the_status_prewarm_checks()
    {
        var (app, _, _) = await StartAsync([]);
        await using var _app = app;
        var status = await SsrPrewarmer.RequestAsync(http =>
        {
            http.Response.OnStarting(() =>
            {
                http.Response.StatusCode = StatusCodes.Status302Found;
                return Task.CompletedTask;
            });
            return Task.CompletedTask;
        }, app.Services.GetRequiredService<IHttpContextFactory>(), "http", "localhost", "/", TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status302Found, status);
    }

    [Fact]
    public async Task Completion_callbacks_run_when_a_starting_callback_throws()
    {
        var (app, _, seen) = await StartAsync([]);
        await using var _app = app;
        var before = Completed.Count;

        await app.Services.GetRequiredService<IInertiaSsrPrewarmer>().WarmAsync(["/callbacks"], TestContext.Current.CancellationToken);
        Assert.Contains(seen, s => s.Path == "/callbacks" && s.Prewarm);
        Assert.Equal(before + 1, Completed.Count);
    }
}
