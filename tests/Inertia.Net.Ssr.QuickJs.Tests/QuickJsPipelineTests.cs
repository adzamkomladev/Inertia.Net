using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Ssr.QuickJs.Tests;

/// <summary>Skips a test when this machine's native library was not built (eng/quickjs/build-native.sh).</summary>
internal static class Native
{
    public static string FileName => OperatingSystem.IsWindows() ? "inertia_quickjs.dll"
        : OperatingSystem.IsMacOS() ? "libinertia_quickjs.dylib" : "libinertia_quickjs.so";

    public static bool Available => File.Exists(Path.Join(AppContext.BaseDirectory, FileName));

    // CI sets INERTIA_QUICKJS_TEST_REQUIRE_NATIVE=1 where it provides the library, so a missing one fails instead of skipping.
    public static void Require()
    {
        if (Available || Environment.GetEnvironmentVariable(QuickJsPipelineTests.NoNative) == "1") return;
        var message = $"{FileName} is not built: run eng/quickjs/build-native.sh <rid>.";
        Assert.False(Environment.GetEnvironmentVariable("INERTIA_QUICKJS_TEST_REQUIRE_NATIVE") == "1", message);
        Assert.Skip(message);
    }
}

/// <summary><c>UseQuickJs</c> in an app: pages rendered through the SSR gateway, mounts, overload and startup failures.</summary>
public sealed class QuickJsPipelineTests : IDisposable
{
    internal const string NoNative = "INERTIA_QUICKJS_TEST_NO_NATIVE";

    private readonly string _root = Directory.CreateTempSubdirectory("inertia-quickjs-app-").FullName;

    public QuickJsPipelineTests() => File.WriteAllText(Path.Join(_root, "app.html"), "<html><head>@inertiaHead</head><body>@inertia</body></html>");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class TestEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = root;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private async Task<ServiceProvider> StartAsync(Action<InertiaOptions> configure, Action<IServiceCollection>? services = null)
    {
        Native.Require();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton<IHostEnvironment>(new TestEnvironment(_root));
        collection.AddInertia(configure);
        services?.Invoke(collection);
        var app = collection.BuildServiceProvider();
        foreach (var hosted in app.GetServices<IHostedService>()) await hosted.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<string> GetAsync(IServiceProvider app, string component = "Home/Index", string? mount = null)
    {
        await using var scope = app.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = "GET";
        context.Request.Path = "/";
        context.Response.Body = new MemoryStream();
        if (mount is not null) context.Features.Set(new InertiaFeature { Context = context, Mount = mount });
        // The fixture Home page's props.
        var props = new InertiaProps();
        foreach (var (key, value) in System.Text.Json.Nodes.JsonNode.Parse(QuickJsEngineTests.Page("home"))!["props"]!.AsObject())
        {
            if (key != "errors") props[key] = value?.DeepClone();
        }

        await Render(component, props).ExecuteAsync(context);
        return Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    }

    private static string Bundle(string framework) => QuickJsEngineTests.Fixture(framework, "embedded.js");

    [Fact]
    public async Task Pages_are_server_rendered_in_the_app_process()
    {
        await using var app = await StartAsync(o => o.Ssr.UseQuickJs(q => q.BundlePath = Bundle("react")));

        Assert.Equal(SsrMode.Preferred, app.GetRequiredService<IOptions<InertiaOptions>>().Value.Ssr.Mode);
        var html = await GetAsync(app, "Home");
        Assert.Contains("data-server-rendered=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("Probe", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Bundle_reload_is_development_only_and_keeps_the_last_valid_bundle(bool reloads)
    {
        var environment = reloads ? Environments.Development : Environments.Production;
        var bundle = Path.Join(_root, "reload.js");
        WriteBundle("original-bundle");
        await using var app = await StartAsync(o =>
        {
            o.Ssr.UseQuickJs(q =>
            {
                q.BundlePath = bundle;
                q.Workers = 1;
                q.ReloadBundleOnChange = true;
            });
            o.Ssr.Cache.Duration = TimeSpan.FromMinutes(5);
        }, services => services.AddSingleton<IHostEnvironment>(new TestEnvironment(_root) { EnvironmentName = environment }));

        Assert.Equal(reloads, app.GetRequiredService<SsrNodeProcess>().Engine!.ReloadsBundle);
        Assert.Contains("original-bundle", await GetAsync(app), StringComparison.Ordinal);
        WriteBundle("new-bundle");
        var current = reloads ? "new-bundle" : "original-bundle";
        Assert.Contains(current, await GetAsync(app), StringComparison.Ordinal);
        File.WriteAllText(bundle, "invalid syntax ! ?");
        Assert.Contains(current, await GetAsync(app), StringComparison.Ordinal);
        WriteBundle("repaired-bundle");
        Assert.Contains(reloads ? "repaired-bundle" : "original-bundle", await GetAsync(app), StringComparison.Ordinal);

        void WriteBundle(string marker) => File.WriteAllText(bundle,
            $$"""globalThis.renderInertiaPage = () => JSON.stringify({ head: [], body: "<p>{{marker}}</p>" });""");
    }

    [Fact]
    public async Task A_development_preferred_mount_recovers_when_its_missing_bundle_is_created()
    {
        var bundle = Path.Join(_root, "built-later.js");
        await using var app = await StartAsync(o => o.Ssr.UseQuickJs(q =>
        {
            q.BundlePath = bundle;
            q.Workers = 1;
            q.ReloadBundleOnChange = true;
        }), services => services.AddSingleton<IHostEnvironment>(new TestEnvironment(_root) { EnvironmentName = Environments.Development }));

        Assert.DoesNotContain("data-server-rendered", await GetAsync(app), StringComparison.Ordinal);
        File.WriteAllText(bundle, """globalThis.renderInertiaPage = () => JSON.stringify({ head: [], body: "<p>built-later</p>" });""");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!(await GetAsync(app)).Contains("<p>built-later</p>", StringComparison.Ordinal))
            await Task.Delay(25, timeout.Token);
    }

    [Fact]
    public async Task A_page_the_bundle_cannot_render_falls_back_to_the_client()
    {
        var failures = new List<SsrRenderFailed>();
        await using var app = await StartAsync(o =>
        {
            o.Ssr.UseQuickJs(q => q.BundlePath = Bundle("react"));
            o.Ssr.OnRenderFailed = failures.Add;
        });

        var html = await GetAsync(app, "Missing/Page");
        Assert.DoesNotContain("data-server-rendered", html, StringComparison.Ordinal);
        Assert.Contains("<script data-page=\"app\"", html, StringComparison.Ordinal);
        Assert.Equal("render", Assert.Single(failures).Type);
    }

    [Fact]
    public async Task Each_mount_renders_with_its_own_bundle()
    {
        await using var app = await StartAsync(o => o.Ssr.UseQuickJs(q => q.BundlePath = Bundle("react")),
            services => services.AddInertia("admin", o => o.Ssr.UseQuickJs(q => q.BundlePath = Bundle("svelte"))));

        var main = app.GetRequiredService<SsrNodeProcess>().Engine!;
        var admin = app.GetRequiredKeyedService<SsrNodeProcess>("admin").Engine!;
        Assert.NotSame(main, admin);
        var page = QuickJsEngineTests.Page("home");
        using var react = (await main.RenderAsync(page, TestContext.Current.CancellationToken)).Render!;
        using var svelte = (await admin.RenderAsync(page, TestContext.Current.CancellationToken)).Render!;
        Assert.NotEqual(Encoding.UTF8.GetString(react.Body.Span), Encoding.UTF8.GetString(svelte.Body.Span));
        Assert.Contains("data-server-rendered", await GetAsync(app, "Home", mount: "admin"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Renders_beyond_the_workers_and_queue_fall_back_as_overloaded()
    {
        var root = Directory.CreateTempSubdirectory("inertia-quickjs-slow-").FullName;
        var slow = Path.Join(root, "slow.js");
        File.WriteAllText(slow, """globalThis.renderInertiaPage = () => { const end = Date.now() + 300; while (Date.now() < end) {} return JSON.stringify({ head: [], body: "<div data-server-rendered=\"true\">slow</div>" }) }""");
        await using var app = await StartAsync(o =>
        {
            o.Ssr.UseQuickJs(q => (q.BundlePath, q.Workers) = (slow, 1)); // one render at once, below the default MaxActive of 8
            o.Ssr.Concurrency.MaxQueued = 0;
        });

        var pages = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => GetAsync(app), TestContext.Current.CancellationToken)));
        Assert.Equal(1, pages.Count(html => html.Contains("data-server-rendered", StringComparison.Ordinal)));
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public async Task A_missing_bundle_renders_on_the_client_or_fails_startup_when_required()
    {
        await using var preferred = await StartAsync(o => o.Ssr.UseQuickJs(q => q.BundlePath = "ssr/missing.js"));
        Assert.DoesNotContain("data-server-rendered", await GetAsync(preferred, "Home"), StringComparison.Ordinal);

        var error = await Assert.ThrowsAsync<InertiaSsrException>(() => StartAsync(o =>
        {
            o.Ssr.UseQuickJs(q => q.BundlePath = "ssr/missing.js");
            o.Ssr.Mode = SsrMode.Required;
        }));
        Assert.Equal("startup", error.Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuickJs_cannot_be_combined_with_ssr_servers(bool nodeProcess)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment(_root));
        services.AddInertia(o =>
        {
            o.Ssr.UseQuickJs();
            if (nodeProcess) o.Ssr.UseNodeProcess();
            else o.Ssr.Urls.Add("http://127.0.0.1:13714");
        });
        using var app = services.BuildServiceProvider();
        var error = Assert.Throws<OptionsValidationException>(() => app.GetRequiredService<IOptions<InertiaOptions>>().Value);
        Assert.Contains("UseQuickJs()", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 1000, 1L, 2L << 20, 1)]
    [InlineData(1, 0, 1L, 2L << 20, 1)]
    [InlineData(1, 1000, 0L, 2L << 20, 1)]
    [InlineData(1, 1000, 1L, 1024L, 1)]
    [InlineData(1, 1000, 1L, 2L << 20, 0)]
    [InlineData(1, 1000, 1L, 2L << 20, int.MaxValue)]
    public void Settings_out_of_range_are_rejected(int workers, int recycle, long maxHeap, long memoryLimit, int startupSeconds) =>
        Assert.Throws<ArgumentException>(() => new SsrOptions().UseQuickJs(q =>
        {
            q.StartupTimeout = TimeSpan.FromSeconds(startupSeconds);
            q.Workers = workers;
            q.RecycleAfterRenders = recycle;
            q.MaxHeapBytes = maxHeap;
            q.MemoryLimitBytes = memoryLimit;
        }));

    // A copy of this test assembly without the native library runs this same test in a child process (with the variable set).
    [Fact]
    public async Task A_missing_native_library_renders_on_the_client()
    {
        if (Environment.GetEnvironmentVariable(NoNative) == "1")
        {
            Assert.False(Native.Available);
            await using var app = await StartAsync(o => o.Ssr.UseQuickJs(q => q.BundlePath = Bundle("react")));
            Assert.False(app.GetRequiredService<SsrNodeProcess>().IsReady);
            Assert.DoesNotContain("data-server-rendered", await GetAsync(app, "Home"), StringComparison.Ordinal);
            return;
        }

        Native.Require();
        var copy = Directory.CreateTempSubdirectory("inertia-quickjs-nonative-").FullName;
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == Native.FileName) continue;
                var target = Path.Join(copy, Path.GetRelativePath(AppContext.BaseDirectory, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = copy };
            foreach (var argument in new[] { "exec", Path.Join(copy, "Inertia.Net.Ssr.QuickJs.Tests.dll"), "-method", $"{typeof(QuickJsPipelineTests).FullName}.{nameof(A_missing_native_library_renders_on_the_client)}" })
                start.ArgumentList.Add(argument);
            start.Environment[NoNative] = "1";
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var errors = child.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await child.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(child.ExitCode == 0, await output + await errors);
            Assert.Contains("Total: 1, Errors: 0, Failed: 0, Skipped: 0", await output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
