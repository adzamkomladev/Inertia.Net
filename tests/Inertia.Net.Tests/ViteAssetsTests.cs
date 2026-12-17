using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

/// <summary>A throw-away content root with helpers to write files into it.</summary>
internal sealed class TempRoot : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "inertia-tests-" + Guid.NewGuid().ToString("N"));

    public TempRoot() => Directory.CreateDirectory(Path);

    public string Write(string relative, string content)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

public sealed class ViteAssetsTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => _root.Dispose();

    private ViteAssets Create(Action<ViteOptions>? configure = null, string environment = "Production")
    {
        var options = new InertiaOptions();
        configure?.Invoke(options.Vite);
        return new ViteAssets(Options.Create(options), new TestHostEnvironment(_root.Path, environment), _time);
    }

    private static HttpContext Ctx(string pathBase = "") => new DefaultHttpContext { Request = { PathBase = pathBase } };

    private void Manifest(string json, string path = "wwwroot/build/.vite/manifest.json") => _root.Write(path, json);

    private static string[] Lines(string tags) => tags.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Manifest_reader_follows_the_serializer_rules()
    {
        // BOM, unknown members of any shape, a duplicate (last wins), escaped names, nulls.
        var json = "﻿{\"a.js\":{\"file\":\"a-1.js\",\"src\":\"a.js\",\"isEntry\":true,\"css\":[\"a.css\"],\"imports\":[\"_v.js\"],"
            + "\"extra\":{\"x\":[1,{\"file\":\"no\"}]},\"fi\\u006ce\":\"a-2.js\",\"integrity\":null},\"n\":null,"
            + "\"_v.js\":{\"file\":\"v.js\",\"isDynamicEntry\":true,\"dynamicImports\":[],\"assets\":null,\"name\":\"v\",\"File\":\"case\"}}";
        var chunks = ViteManifestChunk.ParseManifest(System.Text.Encoding.UTF8.GetBytes(json))!;

        Assert.Equal(["a.js", "n", "_v.js"], chunks.Keys);
        var a = chunks["a.js"];
        Assert.Equal(("a-2.js", "a.js", true, false), (a.File, a.Src, a.IsEntry, a.IsDynamicEntry));
        Assert.Equal(["a.css"], a.Css!);
        Assert.Equal(["_v.js"], a.Imports!);
        Assert.Null(a.Integrity);
        Assert.Null(chunks["n"]);
        var v = chunks["_v.js"];
        Assert.Equal(("v.js", "v", true), (v.File, v.Name, v.IsDynamicEntry));
        Assert.Empty(v.DynamicImports!);
        Assert.Null(v.Assets);
        Assert.Null(ViteManifestChunk.ParseManifest("null"u8.ToArray()));
        Assert.Empty(ViteManifestChunk.ParseManifest("{}"u8.ToArray())!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"a\":{\"isEntry\":\"yes\"}}")]
    [InlineData("{\"a\":{\"css\":\"a.css\"}}")]
    [InlineData("{\"a\":{\"file\":1}}")]
    [InlineData("{\"a\":[]}")]
    [InlineData("{\"a\":{}} x")]
    [InlineData("{\"a\":{\"file\":\"a.js\"}")]
    [InlineData("{\"a\":{}, }")]
    [InlineData("{/* c */\"a\":{}}")]
    public void Manifest_reader_rejects_what_the_serializer_rejects(string json) =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ViteManifestChunk.ParseManifest(System.Text.Encoding.UTF8.GetBytes(json)));

    private const string Sample = """
        {
          "src/app.tsx": { "file": "assets/app-1.js", "src": "src/app.tsx", "isEntry": true, "css": ["assets/app-1.css"], "imports": ["_vendor.js", "_ui.js"] },
          "_vendor.js": { "file": "assets/vendor-2.js", "css": ["assets/vendor-2.css"], "imports": ["_ui.js"] },
          "_ui.js": { "file": "assets/ui-3.js", "css": ["assets/app-1.css", "assets/ui-3.css"], "imports": ["_vendor.js"] },
          "src/admin.tsx": { "file": "assets/admin-4.js", "isEntry": true, "imports": ["_vendor.js"] },
          "src/app.css": { "file": "assets/style-5.css", "isEntry": true },
          "src/lazy.tsx": { "file": "assets/lazy-6.js", "isDynamicEntry": true }
        }
        """;

    [Fact]
    public void Production_tags_collect_css_recursively_dedupe_and_survive_import_cycles()
    {
        Manifest(Sample);
        var tags = Create().RenderTags(Ctx(), "src/app.tsx");

        Assert.Equal(
            [
                """<link rel="stylesheet" href="/build/assets/app-1.css">""",
                """<link rel="stylesheet" href="/build/assets/vendor-2.css">""",
                """<link rel="stylesheet" href="/build/assets/ui-3.css">""",
                """<script type="module" src="/build/assets/app-1.js"></script>""",
                """<link rel="modulepreload" href="/build/assets/vendor-2.js">""",
                """<link rel="modulepreload" href="/build/assets/ui-3.js">""",
            ],
            Lines(tags));
    }

    [Fact]
    public void Integrity_comes_from_the_manifest_chunk_of_each_file_when_enabled()
    {
        Manifest("""
            {
              "src/app.tsx": { "file": "assets/app.js", "isEntry": true, "css": ["assets/app.css", "assets/plain.css"], "imports": ["_v.js"], "integrity": "sha384-app" },
              "_v.js": { "file": "assets/v.js", "integrity": "sha384-v\"x" },
              "style": { "file": "assets/app.css", "integrity": "sha384-css" }
            }
            """);

        Assert.Equal(
            [
                """<link rel="stylesheet" href="/build/assets/app.css" integrity="sha384-css" crossorigin="anonymous">""",
                """<link rel="stylesheet" href="/build/assets/plain.css">""",
                """<script type="module" src="/build/assets/app.js" integrity="sha384-app"></script>""",
                """<link rel="modulepreload" href="/build/assets/v.js" integrity="sha384-v&quot;x">""",
            ],
            Lines(Create(o => o.Integrity = true).RenderTags(Ctx(), "src/app.tsx")));
        Assert.DoesNotContain("integrity", Create().RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_page_modules_share_the_fallback_without_displacing_a_real_module()
    {
        Manifest("""
            {
              "app": {"file":"app.js","dynamicImports":["pages/Home"]},
              "pages/Home": {"file":"home.js","isDynamicEntry":true}
            }
            """);
        var assets = Create(o => o.PageModule = static c => c);
        var context = Ctx();
        var fallback = assets.RenderTagsUtf8(context, ["app"], "app");
        for (var i = 0; i < 260; i++)
            Assert.Same(fallback, assets.RenderTagsUtf8(context, ["app"], "app", $"missing/{i}"));
        var home = assets.RenderTagsUtf8(context, ["app"], "app", "pages/Home");
        Assert.Contains("home.js", System.Text.Encoding.UTF8.GetString(home), StringComparison.Ordinal);
        Assert.Same(home, assets.RenderTagsUtf8(context, ["app"], "app", "pages/Home"));
    }

    [Fact]
    public void More_than_256_page_modules_are_all_served_from_the_cache()
    {
        var pages = Enumerable.Range(0, 300).Select(i => $"pages/P{i}").ToArray();
        Manifest("{\"app\":{\"file\":\"app.js\",\"isEntry\":true,\"dynamicImports\":[" + string.Join(',', pages.Select(p => $"\"{p}\""))
            + "]}," + string.Join(',', pages.Select((p, i) => $"\"{p}\":{{\"file\":\"p{i}.js\",\"isDynamicEntry\":true}}")) + "}");
        var assets = Create(o => o.PageModule = static c => c);
        var context = Ctx("/app");
        var first = pages.Select(page => assets.RenderTagsUtf8(context, ["app"], "app", page)).ToArray();
        Assert.Equal(300, assets.CachedTagSets);
        for (var i = 0; i < pages.Length; i++)
        {
            Assert.Same(first[i], assets.RenderTagsUtf8(context, ["app"], "app", pages[i]));
            Assert.Contains($"href=\"/app/build/p{i}.js\"", System.Text.Encoding.UTF8.GetString(first[i]), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Path_bases_share_one_cached_tag_set_and_keep_their_own_spelling()
    {
        Manifest(Sample.Replace("\"isEntry\": true, \"css\"", "\"isEntry\": true, \"dynamicImports\": [\"src/lazy.tsx\"], \"css\"", StringComparison.Ordinal));
        var assets = Create(o => o.Prefetch = VitePrefetch.Aggressive);
        var plain = assets.RenderTags(Ctx(), "src/app.tsx");
        foreach (var pathBase in new[] { "/app", "/App", "/APP", "/a+b&c", "/caf\u00e9" })
        {
            var encoded = new PathString(pathBase).ToUriComponent();
            var html = System.Text.Encodings.Web.HtmlEncoder.Default.Encode(encoded);
            var json = System.Text.Json.JsonSerializer.Serialize(encoded)[1..^1];
            var expected = plain.Replace("href=\"/build/", $"href=\"{html}/build/", StringComparison.Ordinal)
                .Replace("src=\"/build/", $"src=\"{html}/build/", StringComparison.Ordinal)
                .Replace("\"/build/assets/lazy", $"\"{json}/build/assets/lazy", StringComparison.Ordinal);
            Assert.Equal(expected, assets.RenderTags(Ctx(pathBase), "src/app.tsx"));
        }

        Assert.Contains("q=[\"/build/assets/lazy-6.js\"]", plain, StringComparison.Ordinal);
        Assert.Equal(1, assets.CachedTagSets);
    }

    [Fact]
    public void Page_import_hints_only_follow_static_javascript_once_and_leave_styles_to_vite()
    {
        Manifest("""
            {
              "app": {"file":"app.js","imports":["vendor"],"dynamicImports":["Home","Admin"]},
              "vendor": {"file":"vendor.js"},
              "Home": {"file":"home.js","isDynamicEntry":true,"imports":["app","missing","layout","style","vendor","alias"],"css":["home.css"]},
              "layout": {"file":"layout.mjs","imports":["nested","vendor"],"dynamicImports":["Admin"],"integrity":"sha384-layout","css":["layout.css"]},
              "alias": {"file":"layout.mjs"},
              "nested": {"file":"nested.js","imports":["Home","layout"]},
              "style": {"file":"style.css","imports":["Admin"]},
              "Admin": {"file":"admin.js","isDynamicEntry":true}
            }
            """);
        var options = new InertiaOptions { CspNonce = _ => "abc" };
        options.Vite.AssetBaseUrl = "https://cdn.example/site/";
        options.Vite.Integrity = true;
        options.Vite.PageModule = static c => c;
        var environment = new TestHostEnvironment(_root.Path, "Production");
        string[] Tags() => Lines(System.Text.Encoding.UTF8.GetString(new ViteAssets(Options.Create(options), environment, _time)
            .RenderTagsUtf8(Ctx(), ["app"], "app", "Home")));

        var original = Tags();
        Assert.Equal(3, original.Length);
        options.Vite.PreloadPageImports = true;
        Assert.Equal([
            .. original,
            """<link rel="modulepreload" nonce="abc" href="https://cdn.example/site/layout.mjs" integrity="sha384-layout">""",
            """<link rel="modulepreload" nonce="abc" href="https://cdn.example/site/nested.js">"""
        ], Tags());
    }

    [Fact]
    public void Page_import_walk_is_bounded_even_on_a_deep_chain_and_skips_unsplit_builds()
    {
        var imports = Enumerable.Range(0, 300).Select(i => $$""" "{{i}}":{"file":"{{i}}.js","imports":["{{i + 1}}"]}""");
        Manifest("""{"app":{"file":"app.js","dynamicImports":["Home"]},"Home":{"file":"home.js","isDynamicEntry":true,"imports":["0"]},"""
            + string.Join(',', imports) + "}");
        var vite = Create(o =>
        {
            o.PageModule = static c => c;
            o.PreloadPageImports = true;
        });
        string Tags(string component) => System.Text.Encoding.UTF8.GetString(vite.RenderTagsUtf8(Ctx("/site"), ["app"], "app", component));

        Assert.Contains("/site/build/255.js", Tags("Home"), StringComparison.Ordinal);
        Assert.DoesNotContain("/site/build/256.js", Tags("Home"), StringComparison.Ordinal);
        Assert.DoesNotContain("modulepreload", Tags("app"), StringComparison.Ordinal);
    }

    [Fact]
    public void Current_page_module_preloads_once_and_other_dynamic_entries_still_prefetch()
    {
        Manifest("""
            {
              "app": {"file":"app.js","dynamicImports":["pages/Home","pages/Other"]},
              "pages/Home": {"file":"home.js","isDynamicEntry":true},
              "pages/Other": {"file":"other.js","isDynamicEntry":true},
              "admin": {"file":"admin.js"}
            }
            """);
        var assets = Create(o =>
        {
            o.PageModule = component => "pages/" + component;
            o.Prefetch = VitePrefetch.Waterfall;
        });
        string Tags(string entry, string page) => System.Text.Encoding.UTF8.GetString(assets.RenderTagsUtf8(Ctx("/site"), [entry], entry, page));

        var tags = Lines(Tags("app", "Home"));
        Assert.Equal("""<link rel="modulepreload" href="/site/build/home.js">""", Assert.Single(tags, line => line.Contains("home.js", StringComparison.Ordinal)));
        Assert.Contains("\"/site/build/other.js\"", string.Join('\n', tags), StringComparison.Ordinal);
        Assert.Contains("rel=\"modulepreload\" href=\"/site/build/other.js\"", Tags("app", "Other"), StringComparison.Ordinal);
        Assert.DoesNotContain("modulepreload", Tags("app", "Missing"), StringComparison.Ordinal);
        Assert.DoesNotContain("home.js", Tags("admin", "Home"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("app.js")]
    [InlineData("page.js")]
    [InlineData("style.css")]
    [InlineData("asset.svg")]
    public async Task Published_readiness_follows_both_import_kinds_and_reports_missing_files(string? missing)
    {
        Manifest("""
            {
              "app": {"file":"app.js","dynamicImports":["page"]},
              "page": {"file":"page.js","imports":["app"],"css":["style.css"],"assets":["asset.svg"]}
            }
            """, "client-manifest.json");
        foreach (var file in new[] { "app.js", "page.js", "style.css", "asset.svg" })
        {
            if (file != missing) _root.Write("wwwroot/build/" + file, "");
        }

        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddKeyedSingleton("docs", Create(o => o.ManifestPath = "client-manifest.json"));
        services.AddLogging();
        services.AddHealthChecks().AddInertiaVite(["app"], mount: "docs");
        using var provider = services.BuildServiceProvider();
        var health = provider.GetRequiredService<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckService>();
        var entry = (await health.CheckHealthAsync(TestContext.Current.CancellationToken)).Entries["inertia-vite-docs"];
        Assert.Equal(missing is null ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy
            : Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy, entry.Status);
        if (missing is not null) Assert.Contains(missing, entry.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Multiple_entries_share_deduplication_and_css_entries_become_stylesheets()
    {
        Manifest(Sample);
        var lines = Lines(Create().RenderTags(Ctx(), "src/app.tsx", "src/admin.tsx", "src/app.css"));

        Assert.Equal(lines.Length, lines.Distinct().Count());
        Assert.Contains("""<script type="module" src="/build/assets/admin-4.js"></script>""", lines);
        Assert.Contains("""<link rel="stylesheet" href="/build/assets/style-5.css">""", lines);
        Assert.Single(lines, l => l.Contains("vendor-2.js", StringComparison.Ordinal));
    }

    [Fact]
    public void Legacy_manifest_location_is_used_as_a_fallback()
    {
        Manifest(Sample, "wwwroot/build/manifest.json");
        Assert.Contains("assets/app-1.js", Create().RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Custom_manifest_path_is_relative_to_the_content_root()
    {
        Manifest(Sample, "dist/m.json");
        Assert.Contains("assets/app-1.js", Create(v => v.ManifestPath = "dist/m.json").RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_entry_lists_the_available_entries()
    {
        Manifest(Sample);
        var ex = Assert.Throws<InvalidOperationException>(() => Create().RenderTags(Ctx(), "src/nope.tsx"));

        Assert.Contains("src/nope.tsx", ex.Message, StringComparison.Ordinal);
        Assert.Contains("src/app.tsx, src/admin.tsx, src/app.css", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("src/lazy.tsx", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_manifest_in_production_explains_where_it_looked()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Create().RenderTags(Ctx(), "src/app.tsx"));
        Assert.Contains(Path.Combine("build", ".vite", "manifest.json"), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PathBase_and_AssetBaseUrl_shape_the_asset_urls()
    {
        Manifest(Sample);
        Manifest(Sample, "wwwroot/dist/.vite/manifest.json");
        Assert.Contains("""src="/shop/build/assets/app-1.js""", Create().RenderTags(Ctx("/shop"), "src/app.tsx"), StringComparison.Ordinal);
        Assert.Contains("""src="https://cdn.example.com/b/assets/app-1.js""", Create(v => v.AssetBaseUrl = "https://cdn.example.com/b/").RenderTags(Ctx("/shop"), "src/app.tsx"), StringComparison.Ordinal);
        Assert.Contains("""src="/shop/dist/assets/app-1.js""", Create(v => v.BuildDirectory = "dist").RenderTags(Ctx("/shop"), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Production_tags_are_cached_per_entries_and_path_base()
    {
        Manifest(Sample);
        var vite = Create();
        Assert.Same(vite.RenderTagsUtf8(Ctx(), ["src/app.tsx"]), vite.RenderTagsUtf8(Ctx(), ["src/app.tsx"]));
        Assert.NotSame(vite.RenderTagsUtf8(Ctx(), ["src/app.tsx"]), vite.RenderTagsUtf8(Ctx("/x"), ["src/app.tsx"]));
    }

    [Fact]
    public void A_fixed_asset_base_url_shares_one_tag_set_across_path_bases()
    {
        Manifest(Sample);
        var cdn = Create(v => v.AssetBaseUrl = "https://cdn.example/build");
        var first = cdn.RenderTagsUtf8(Ctx("/t0"), ["src/app.tsx"]);
        for (var i = 1; i < 320; i++)
            Assert.Same(first, cdn.RenderTagsUtf8(Ctx($"/t{i}"), ["src/app.tsx"]));
        Assert.Contains("""src="https://cdn.example/build/assets/app-1.js""", System.Text.Encoding.UTF8.GetString(first), StringComparison.Ordinal);
        Assert.DoesNotContain("/t0", System.Text.Encoding.UTF8.GetString(first), StringComparison.Ordinal);

        // Without a CDN every path base keeps its own URLs, past the cache limit too.
        var local = Create();
        for (var i = 0; i < 320; i++)
        {
            var tags = local.RenderTags(Ctx($"/t{i}"), "src/app.tsx");
            Assert.Contains($"""src="/t{i}/build/assets/app-1.js""", tags, StringComparison.Ordinal);
            Assert.Contains($"""href="/t{i}/build/assets/app-1.css""", tags, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_fixed_asset_base_url_keeps_page_modules_integrity_and_prefetch_apart()
    {
        Manifest("""
            {
              "app": {"file":"app.js","isEntry":true,"css":["app.css"],"dynamicImports":["pages/Home","pages/Other"],"integrity":"sha384-app"},
              "style": {"file":"app.css","integrity":"sha384-css"},
              "pages/Home": {"file":"home.js","isDynamicEntry":true,"integrity":"sha384-home"},
              "pages/Other": {"file":"other.js","isDynamicEntry":true}
            }
            """);
        var assets = Create(o =>
        {
            o.AssetBaseUrl = "https://cdn.example/b";
            o.Integrity = true;
            o.PageModule = component => "pages/" + component;
            o.Prefetch = VitePrefetch.Waterfall;
        });
        string Tags(string pathBase, string page) => System.Text.Encoding.UTF8.GetString(assets.RenderTagsUtf8(Ctx(pathBase), ["app"], "app", page));

        var home = Tags("/a", "Home");
        Assert.Equal(home, Tags("/b", "Home"));
        Assert.Contains("""<link rel="stylesheet" href="https://cdn.example/b/app.css" integrity="sha384-css" crossorigin="anonymous">""", home, StringComparison.Ordinal);
        Assert.Contains("""<link rel="modulepreload" href="https://cdn.example/b/home.js" integrity="sha384-home">""", home, StringComparison.Ordinal);
        Assert.Contains("\"https://cdn.example/b/other.js\"", home, StringComparison.Ordinal); // prefetched
        var other = Tags("/b", "Other");
        Assert.NotEqual(home, other);
        Assert.Contains("""<link rel="modulepreload" href="https://cdn.example/b/other.js">""", other, StringComparison.Ordinal);
        Assert.Equal(other, Tags("/a", "Other"));
    }

    [Fact]
    public void A_shared_tag_set_never_keeps_a_request_nonce()
    {
        Manifest(Sample);
        var options = new InertiaOptions { CspNonce = context => context.Items["nonce"] as string };
        options.Vite.AssetBaseUrl = "https://cdn.example/build";
        var assets = new ViteAssets(Options.Create(options), new TestHostEnvironment(_root.Path, "Production"), _time);
        HttpContext WithNonce(string pathBase, string? nonce)
        {
            var context = Ctx(pathBase);
            context.Items["nonce"] = nonce;
            return context;
        }

        var one = assets.RenderTags(WithNonce("/a", "n0nce1"), "src/app.tsx");
        var two = assets.RenderTags(WithNonce("/b", "n0nce2"), "src/app.tsx");
        var none = assets.RenderTags(WithNonce("/c", null), "src/app.tsx");
        Assert.Equal(Lines(one).Length, CountOf(one, "nonce=\"n0nce1\""));
        Assert.DoesNotContain("n0nce2", one, StringComparison.Ordinal);
        Assert.Equal(Lines(two).Length, CountOf(two, "nonce=\"n0nce2\""));
        Assert.DoesNotContain("n0nce1", two, StringComparison.Ordinal);
        Assert.DoesNotContain("nonce", none, StringComparison.Ordinal);
        Assert.Equal(none, one.Replace(" nonce=\"n0nce1\"", "", StringComparison.Ordinal));
    }

    [Fact]
    public void A_shared_tag_set_reloads_with_the_manifest_in_development()
    {
        var path = _root.Write("wwwroot/build/.vite/manifest.json", Sample);
        var vite = Create(v => v.AssetBaseUrl = "https://cdn.example/build", environment: "Development");
        Assert.Contains("app-1.js", vite.RenderTags(Ctx("/a"), "src/app.tsx"), StringComparison.Ordinal);

        File.WriteAllText(path, """{ "src/app.tsx": { "file": "assets/app-9.js", "isEntry": true } }""");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.Contains("https://cdn.example/build/assets/app-9.js", vite.RenderTags(Ctx("/b"), "src/app.tsx"), StringComparison.Ordinal);
        Assert.Contains("https://cdn.example/build/assets/app-9.js", vite.RenderTags(Ctx("/a"), "src/app.tsx"), StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value) =>
        (text.Length - text.Replace(value, "", StringComparison.Ordinal).Length) / value.Length;

    [Fact]
    public void Production_never_rereads_the_manifest()
    {
        var path = _root.Write("wwwroot/build/.vite/manifest.json", Sample);
        var vite = Create();
        var first = vite.RenderTags(Ctx(), "src/app.tsx");

        File.WriteAllText(path, """{ "src/app.tsx": { "file": "assets/other.js", "isEntry": true } }""");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(first, vite.RenderTags(Ctx(), "src/app.tsx"));
    }

    [Fact]
    public void Development_reloads_the_manifest_when_it_changes()
    {
        var path = _root.Write("wwwroot/build/.vite/manifest.json", Sample);
        var vite = Create(environment: "Development");
        Assert.Contains("app-1.js", vite.RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);

        File.WriteAllText(path, """{ "src/app.tsx": { "file": "assets/app-9.js", "isEntry": true } }""");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Assert.Contains("app-1.js", vite.RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal); // throttled
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.Contains("app-9.js", vite.RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_first_manifest_candidate_is_rechecked_in_production()
    {
        Manifest(Sample, "wwwroot/build/manifest.json");
        var vite = Create();
        var legacy = vite.ManifestHash();
        Assert.NotEqual("", legacy);
        Assert.Equal(legacy, vite.ManifestHash());

        Manifest("""{ "src/app.tsx": { "file": "assets/app-2.js", "isEntry": true } }""");
        _time.Advance(TimeSpan.FromSeconds(2));
        var current = vite.ManifestHash();
        Assert.NotEqual(legacy, current);

        // The first candidate is final outside Development: a later change is not read.
        Manifest("""{ "src/app.tsx": { "file": "assets/app-3.js", "isEntry": true } }""");
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(current, vite.ManifestHash());
    }

    [Fact]
    public void Development_rehashes_the_manifest_when_it_changes()
    {
        var path = _root.Write("wwwroot/build/.vite/manifest.json", Sample);
        var vite = Create(environment: "Development");
        var first = vite.ManifestHash();

        File.WriteAllText(path, """{ "src/app.tsx": { "file": "assets/app-9.js", "isEntry": true } }""");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(first, vite.ManifestHash()); // throttled
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.NotEqual(first, vite.ManifestHash());
    }

    [Fact]
    public void Hot_file_switches_to_dev_server_tags()
    {
        _root.Write("wwwroot/hot", "http://localhost:5173/\n");
        var vite = Create(environment: "Development");

        Assert.True(vite.IsDevServerRunning);
        Assert.Equal(
            [
                """<script type="module" src="http://localhost:5173/@vite/client"></script>""",
                """<script type="module" src="http://localhost:5173/src/app.tsx"></script>""",
                """<link rel="stylesheet" href="http://localhost:5173/src/app.css">""",
            ],
            Lines(vite.RenderTags(Ctx("/shop"), "src/app.tsx", "/src/app.css")));
    }

    [Fact]
    public void Hot_file_appearing_and_disappearing_is_noticed_in_development()
    {
        Manifest(Sample);
        var vite = Create(environment: "Development");
        Assert.False(vite.IsDevServerRunning);

        var hot = _root.Write("wwwroot/hot", "http://localhost:5173");
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(vite.IsDevServerRunning);

        File.Delete(hot);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(vite.IsDevServerRunning);
        Assert.Contains("/build/assets/app-1.js", vite.RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Hot_file_is_ignored_outside_development_but_DevServerUrl_always_wins()
    {
        _root.Write("wwwroot/hot", "http://localhost:5173");
        Assert.False(Create().IsDevServerRunning);

        var vite = Create(v => v.DevServerUrl = "https://dev.test:3000");
        Assert.True(vite.IsDevServerRunning);
        Assert.Contains("https://dev.test:3000/@vite/client", vite.RenderTags(Ctx(), "src/app.tsx"), StringComparison.Ordinal);
    }

    [Fact]
    public void Custom_hot_file_path_is_used()
    {
        _root.Write("run/vite.url", "http://localhost:1234");
        Assert.True(Create(v => v.HotFilePath = "run/vite.url", "Development").IsDevServerRunning);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://x/'; alert(1); //")]
    [InlineData("not a url")]
    public void Suspicious_hot_file_content_is_rejected(string content)
    {
        _root.Write("wwwroot/hot", content);
        Assert.Throws<InvalidOperationException>(() => Create(environment: "Development").RenderReactRefresh(Ctx()));
    }

    [Fact]
    public void React_refresh_preamble_is_dev_only()
    {
        Manifest(Sample);
        Assert.Equal("", Create().RenderReactRefresh(Ctx()));
        Assert.Equal("", Create(environment: "Development").RenderReactRefresh(Ctx()));

        _root.Write("wwwroot/hot", "http://localhost:5173");
        Assert.Equal(
            "<script type=\"module\">import RefreshRuntime from 'http://localhost:5173/@react-refresh';RefreshRuntime.injectIntoGlobalHook(window);window.$RefreshReg$ = () => {};window.$RefreshSig$ = () => (type) => type;window.__vite_plugin_react_preamble_installed__ = true;</script>\n",
            Create(environment: "Development").RenderReactRefresh(Ctx()));
    }

    [Fact]
    public void No_entries_is_an_error()
    {
        Assert.Throws<ArgumentException>(() => Create().RenderTags(Ctx()));
    }
}
