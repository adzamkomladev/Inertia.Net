using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static Inertia.Net.Inertia;

namespace Inertia.Net.Tests;

/// <summary><see cref="InertiaOptions.CspNonce"/> and <see cref="ViteOptions.Prefetch"/>.</summary>
public sealed class CspAndPrefetchTests : IDisposable
{
    private const string Manifest = """
        {
          "src/app.tsx": { "file": "assets/app-1.js", "isEntry": true, "css": ["assets/app-1.css"], "imports": ["_vendor.js"], "dynamicImports": ["src/pages/Home.tsx", "src/pages/Users.tsx"] },
          "_vendor.js": { "file": "assets/vendor-2.js" },
          "src/pages/Home.tsx": { "file": "assets/Home-3.js", "isDynamicEntry": true, "imports": ["_vendor.js", "_chart.js"] },
          "src/pages/Users.tsx": { "file": "assets/Users-4.js", "isDynamicEntry": true, "css": ["assets/Users-4.css"], "dynamicImports": ["src/pages/Deep.tsx"] },
          "src/pages/Deep.tsx": { "file": "assets/Deep-5.js", "isDynamicEntry": true },
          "_chart.js": { "file": "assets/chart-6.js" }
        }
        """;

    private readonly TempRoot _root = new();

    public CspAndPrefetchTests() => _root.Write("wwwroot/build/.vite/manifest.json", Manifest);

    public void Dispose() => _root.Dispose();

    private ViteAssets Create(Action<InertiaOptions>? configure = null, string environment = "Production")
    {
        var options = new InertiaOptions();
        configure?.Invoke(options);
        return new ViteAssets(Options.Create(options), new TestHostEnvironment(_root.Path, environment), new FakeTimeProvider());
    }

    private static HttpContext Context(string? nonce = null)
    {
        var context = new DefaultHttpContext();
        if (nonce is not null)
        {
            context.Items["nonce"] = nonce;
        }

        return context;
    }

    private static void UseNonce(InertiaOptions o) => o.CspNonce = http => http.Items["nonce"] as string;

    [Fact]
    public void Every_production_tag_carries_the_nonce_and_the_cached_tags_stay_plain()
    {
        var vite = Create(UseNonce);
        var tags = vite.RenderTags(Context("abc+/=="), "src/app.tsx");
        Assert.Equal(
            """
            <link rel="stylesheet" nonce="abc+/==" href="/build/assets/app-1.css">
            <script type="module" nonce="abc+/==" src="/build/assets/app-1.js"></script>
            <link rel="modulepreload" nonce="abc+/==" href="/build/assets/vendor-2.js">

            """.ReplaceLineEndings("\n"),
            tags);

        // A request without a nonce (and the next one with another) gets the same cached tags.
        Assert.DoesNotContain("nonce", vite.RenderTags(Context(), "src/app.tsx"), StringComparison.Ordinal);
        Assert.Contains("nonce=\"xyz\"", vite.RenderTags(Context("xyz"), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Dev_server_tags_and_the_react_preamble_carry_the_nonce()
    {
        var vite = Create(o =>
        {
            UseNonce(o);
            o.Vite.DevServerUrl = "http://localhost:5173";
        });
        var tags = vite.RenderTags(Context("n1"), "src/app.tsx");
        Assert.Contains("<script type=\"module\" nonce=\"n1\" src=\"http://localhost:5173/@vite/client\"></script>", tags, StringComparison.Ordinal);
        Assert.Contains("<script type=\"module\" nonce=\"n1\" src=\"http://localhost:5173/src/app.tsx\"></script>", tags, StringComparison.Ordinal);
        Assert.StartsWith("<script type=\"module\" nonce=\"n1\">import RefreshRuntime", vite.RenderReactRefresh(Context("n1")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("<script>")]
    [InlineData("abc===")]
    [InlineData("=")]
    public void Nonces_that_are_not_base64_are_refused(string nonce)
    {
        var vite = Create(UseNonce);
        Assert.Throws<InvalidOperationException>(() => vite.RenderTags(Context(nonce), "src/app.tsx"));
    }

    [Fact]
    public async Task The_page_script_carries_the_nonce()
    {
        var harness = new Harness(UseNonce);
        var context = harness.Context();
        context.Items["nonce"] = "r4nd0m";
        var html = await Harness.ExecuteAsync(context, Render("Home"));
        Assert.Contains("<script data-page=\"app\" nonce=\"r4nd0m\" type=\"application/json\">", html, StringComparison.Ordinal);

        var plain = await Harness.ExecuteAsync(harness.Context(), Render("Home"));
        Assert.Contains("<script data-page=\"app\" type=\"application/json\">", plain, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_with_vite_tags_resolves_the_nonce_once_and_writes_it_on_every_tag()
    {
        _root.Write("app.html", "<html><head>@vite(\"src/app.tsx\")</head><body>@inertia</body></html>");
        var calls = 0;
        var harness = new Harness(o => o.CspNonce = http =>
        {
            calls++;
            return http.Items["nonce"] as string;
        }, contentRoot: _root.Path);
        foreach (var nonce in new[] { "first", "second" })
        {
            calls = 0;
            var context = harness.Context();
            context.Items["nonce"] = nonce;
            var html = await Harness.ExecuteAsync(context, Render("Home"));
            Assert.Equal(1, calls);
            Assert.Contains($"<link rel=\"stylesheet\" nonce=\"{nonce}\" href=\"/build/assets/app-1.css\">\n<script type=\"module\" nonce=\"{nonce}\" src=\"/build/assets/app-1.js\"></script>",
                html, StringComparison.Ordinal);
            Assert.Contains($"<script data-page=\"app\" nonce=\"{nonce}\"", html, StringComparison.Ordinal);
        }

        var plain = await Harness.ExecuteAsync(harness.Context(), Render("Home"));
        Assert.DoesNotContain("nonce", plain, StringComparison.Ordinal);
    }

    [Fact]
    public void No_prefetch_script_by_default()
    {
        Assert.DoesNotContain("prefetch", Create().RenderTags(Context(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Waterfall_prefetches_the_dynamic_chunks_breadth_first_without_the_loaded_ones()
    {
        var tags = Create(o =>
        {
            UseNonce(o);
            o.Vite.Prefetch = VitePrefetch.Waterfall;
            o.Vite.PrefetchConcurrency = 2;
        }).RenderTags(Context("n0"), "src/app.tsx");

        var script = tags[tags.IndexOf("<script nonce=\"n0\">(()=>", StringComparison.Ordinal)..];
        Assert.Contains(
            """q=["/build/assets/Home-3.js","/build/assets/Users-4.js","/build/assets/Users-4.css","/build/assets/chart-6.js","/build/assets/Deep-5.js"]""",
            script,
            StringComparison.Ordinal);
        Assert.Contains("for(let i=0;i<2;i++)next()", script, StringComparison.Ordinal);
        Assert.Contains("l.rel='prefetch'", script, StringComparison.Ordinal);
        Assert.Contains("if(navigator.connection?.saveData)return", script, StringComparison.Ordinal);
        Assert.EndsWith("</script>\n", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Page_allowlists_are_isolated_without_page_modules_and_cannot_widen_the_global_selection()
    {
        var vite = Create(o =>
        {
            o.Vite.Prefetch = VitePrefetch.Waterfall;
            o.Vite.PrefetchEntries = ["src/pages/Home.tsx", "src/pages/Users.tsx"];
            o.Vite.PrefetchEntriesForPage = page => page switch
            {
                "Dashboard" => ["src/pages/Users.tsx", "src/pages/Deep.tsx"],
                "Users" => ["src/pages/Home.tsx"],
                "Empty" => [],
                _ => null
            };
        });
        string Tags(string? page) => System.Text.Encoding.UTF8.GetString(vite.RenderTagsUtf8(Context(), ["src/app.tsx"], "src/app.tsx", page));

        Assert.Contains("""q=["/build/assets/Users-4.js","/build/assets/Users-4.css"]""", Tags("Dashboard"), StringComparison.Ordinal);
        Assert.Contains("""q=["/build/assets/Home-3.js","/build/assets/chart-6.js"]""", Tags("Users"), StringComparison.Ordinal);
        Assert.DoesNotContain("prefetch", Tags("Empty"), StringComparison.Ordinal);
        Assert.DoesNotContain("prefetch", Tags("Unknown"), StringComparison.Ordinal);
        Assert.DoesNotContain("prefetch", Tags(null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(VitePrefetch.Waterfall, 1)]
    [InlineData(VitePrefetch.Aggressive, 2)]
    public void Prefetch_budget_counts_styles_but_not_current_page_preloads(VitePrefetch mode, int parallel)
    {
        var vite = Create(o =>
        {
            o.Vite.PageModule = _ => "src/pages/Home.tsx";
            o.Vite.PreloadPageImports = true;
            o.Vite.Prefetch = mode;
            o.Vite.PrefetchConcurrency = 1;
            o.Vite.PrefetchMaxFiles = 2;
        });
        var tags = System.Text.Encoding.UTF8.GetString(vite.RenderTagsUtf8(Context(), ["src/app.tsx"], "src/app.tsx", "Home"));
        Assert.Contains("""rel="modulepreload" href="/build/assets/chart-6.js""", tags, StringComparison.Ordinal);
        Assert.Contains("""q=["/build/assets/Users-4.js","/build/assets/Users-4.css"]""", tags, StringComparison.Ordinal);
        Assert.Contains($"for(let i=0;i<{parallel};i++)next()", tags, StringComparison.Ordinal);
    }

    [Fact]
    public void Zero_budget_disables_prefetch_and_negative_budgets_are_invalid()
    {
        var vite = Create(o =>
        {
            o.Vite.Prefetch = VitePrefetch.Aggressive;
            o.Vite.PrefetchMaxFiles = 0;
        });
        Assert.DoesNotContain("prefetch", vite.RenderTags(Context(), "src/app.tsx"), StringComparison.Ordinal);
        var options = new InertiaOptions();
        options.Vite.PrefetchMaxFiles = -1;
        Assert.Contains("Vite.PrefetchMaxFiles must be non-negative.", new InertiaOptionsValidator().Validate(null, options).Failures!);
    }

    [Fact]
    public void Aggressive_starts_every_download_at_once()
    {
        var tags = Create(o => o.Vite.Prefetch = VitePrefetch.Aggressive).RenderTags(Context(), "src/app.tsx");
        Assert.Contains("<script>(()=>", tags, StringComparison.Ordinal);
        Assert.Contains("for(let i=0;i<5;i++)next()", tags, StringComparison.Ordinal);
    }

    [Fact]
    public void Selected_prefetches_include_static_dependencies_but_not_other_dynamic_imports()
    {
        var vite = Create(o =>
        {
            UseNonce(o);
            o.Vite.PageModule = _ => "src/pages/Home.tsx";
            o.Vite.Prefetch = VitePrefetch.Waterfall;
            o.Vite.PrefetchEntries = ["src/pages/Home.tsx", "src/pages/Users.tsx", "missing.tsx"];
        });
        var context = Context("abc");
        context.Request.PathBase = "/app";
        var tags = System.Text.Encoding.UTF8.GetString(vite.RenderTagsUtf8(context, ["src/app.tsx"], "src/app.tsx", "Home"));
        Assert.Contains("""<link rel="modulepreload" nonce="abc" href="/app/build/assets/Home-3.js">""", tags, StringComparison.Ordinal);
        Assert.Contains("""q=["/app/build/assets/Users-4.js","/app/build/assets/Users-4.css","/app/build/assets/chart-6.js"]""",
            tags, StringComparison.Ordinal);
        Assert.DoesNotContain("Deep-5.js", tags, StringComparison.Ordinal);
    }

    [Fact]
    public void A_nested_selection_does_not_prefetch_its_dynamic_parent_and_an_empty_list_disables_prefetch()
    {
        var tags = Create(o =>
        {
            o.Vite.Prefetch = VitePrefetch.Aggressive;
            o.Vite.PrefetchEntries = ["src/pages/Deep.tsx"];
        }).RenderTags(Context(), "src/app.tsx");
        Assert.Contains("""q=["/build/assets/Deep-5.js"]""", tags, StringComparison.Ordinal);

        var empty = Create(o =>
        {
            o.Vite.Prefetch = VitePrefetch.Waterfall;
            o.Vite.PrefetchEntries = [];
        }).RenderTags(Context(), "src/app.tsx");
        Assert.DoesNotContain("prefetch", empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Prefetch_urls_follow_the_asset_base_url_and_cannot_close_the_script()
    {
        _root.Write("wwwroot/build/.vite/manifest.json", """
            {
              "src/app.tsx": { "file": "assets/app.js", "isEntry": true, "dynamicImports": ["src/x.tsx"] },
              "src/x.tsx": { "file": "assets/</script>.js", "isDynamicEntry": true }
            }
            """);
        var tags = Create(o =>
        {
            o.Vite.Prefetch = VitePrefetch.Waterfall;
            o.Vite.AssetBaseUrl = "https://cdn.example.com/build/";
        }).RenderTags(Context(), "src/app.tsx");
        Assert.Contains("\"https://cdn.example.com/build/assets/\\u003C/script\\u003E.js\"", tags, StringComparison.Ordinal);
        Assert.Equal(1, tags.Split("</script>").Length - 2); // the module script and the prefetch script close once each
    }

    [Fact]
    public void Prefetch_concurrency_must_be_positive()
    {
        var options = new InertiaOptions();
        options.Vite.PrefetchConcurrency = 0;
        Assert.Contains("Vite.PrefetchConcurrency must be positive.", new InertiaOptionsValidator().Validate(null, options).Failures!);
    }
}
