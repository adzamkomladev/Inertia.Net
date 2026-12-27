using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

/// <summary><c>CacheInertiaOutput()</c>: whole-response caching keyed on the Inertia headers, never for per-visitor state.</summary>
public sealed class OutputCacheTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_variants_covered_by_the_output_key_are_stored(bool compressed)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache(o => o.AddBasePolicy(p => p.SetVaryByHeader("X-Region"), excludeDefaultPolicy: true));
        builder.Services.AddResponseCompression();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        if (compressed) app.UseResponseCompression();
        var calls = 0;
        var endpoint = app.MapGet("/{kind}", (HttpContext http, string kind) =>
        {
            calls++;
            var headers = http.Response.Headers;
            headers.Append("Vary", " x-region, X-Inertia ");
            if (kind == "wildcard") headers.Append("Vary", "*");
            if (kind == "unkeyed") headers.Append("Vary", "X-Region, Accept-Language");
            if (kind == "encoding") headers.Append("Vary", "Accept-Encoding");
            if (kind is "late" or "late-encoding") http.Response.OnStarting(() =>
            {
                headers.Append("Vary", kind == "late" ? "X-Format" : "Accept-Encoding");
                return Task.CompletedTask;
            });
            return Render("Prices", new InertiaProps
            {
                ["region"] = http.Request.Headers["X-Region"].ToString(),
                ["language"] = kind == "unkeyed" ? http.Request.Headers.AcceptLanguage.ToString() : "",
            });
        });
        if (compressed) endpoint.CacheCompressedInertiaOutput();
        else endpoint.CacheInertiaOutput();
        app.MapGet("/plain", () => { calls++; return Render("Plain"); });
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");

        async Task<string> Visit(string path, string region, string language = "en")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Region", region);
            request.Headers.Add("Accept-Language", language);
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }

        var eu = await Visit("/keyed", "eu");
        Assert.Contains("\"region\":\"us\"", await Visit("/keyed", "us"));
        Assert.Equal(eu, await Visit("/keyed", "eu"));
        Assert.Equal(2, calls);
        await Visit("/unkeyed", "eu");
        Assert.Contains("\"language\":\"fr\"", await Visit("/unkeyed", "eu", "fr"));
        await Visit("/wildcard", "eu");
        await Visit("/wildcard", "eu");
        Assert.Equal(6, calls);
        await Visit("/late", "eu");
        await Visit("/late", "eu");
        Assert.Equal(8, calls);
        foreach (var path in new[] { "/encoding", "/late-encoding" })
        {
            var before = calls;
            await Visit(path, "eu");
            await Visit(path, "eu");
            Assert.Equal(before + (compressed ? 1 : 2), calls);
        }

        var plain = calls;
        await Visit("/plain", "eu");
        await Visit("/plain", "eu");
        Assert.Equal(plain + 2, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ordinary_cache_preserves_compression_on_delivery(bool gzipFirst)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        builder.Services.AddResponseCompression();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseResponseCompression();
        app.UseOutputCache();
        var calls = 0;
        app.MapGet("/", () => { calls++; return Render("Home"); }).CacheInertiaOutput();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
        foreach (var gzip in new[] { gzipFirst, !gzipFirst })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            if (gzip) request.Headers.Add("Accept-Encoding", "gzip");
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            if (gzip) Assert.Equal("gzip", Assert.Single(response.Content.Headers.ContentEncoding));
            else Assert.Contains("\"component\":\"Home\"", await response.Content.ReadAsStringAsync(ct));
        }
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pages_without_a_cache_control_are_private_unless_the_output_cache_may_store_them(bool inertia)
    {
        var root = Directory.CreateTempSubdirectory("inertia-cache-control-");
        await File.WriteAllTextAsync(Path.Join(root.FullName, "app.html"), "<body>@inertia</body>", TestContext.Current.CancellationToken);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.Use((c, next) =>
        {
            if (c.Request.Query.ContainsKey("user")) c.User = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "a")], "test"));
            return next(c);
        });
        app.UseInertia();
        app.UseOutputCache();
        app.MapGet("/plain", () => Inertia.Render("About"));
        app.MapGet("/personal", () => Render("Account")).CacheInertiaOutput().WithInertiaNoStore();
        app.MapGroup("/sensitive").WithInertiaNoStore().MapGet("/user", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "private, no-transform";
            return Render("User");
        }).CacheCompressedInertiaOutput();
        app.MapGet("/own", (HttpContext c) => { c.Response.Headers.CacheControl = "public, max-age=60"; return Inertia.Render("About"); });
        app.MapGet("/cached", () => Inertia.Render("About")).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        app.MapGet("/language", (HttpContext http) =>
        {
            http.Response.Headers.Vary = "Accept-Language";
            return Render("About");
        }).CacheInertiaOutput();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();

        async Task<(string? CacheControl, bool Hit)> Visit(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (inertia)
            {
                request.Headers.Add(InertiaHeaders.Inertia, "true");
                request.Headers.Add(InertiaHeaders.Version, "1");
            }

            var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            return (response.Headers.CacheControl?.ToString(), response.Headers.Age is not null);
        }

        Assert.Equal("no-cache, private", (await Visit("/plain")).CacheControl);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(("no-store", false), await Visit("/personal"));
            var (control, hit) = await Visit("/sensitive/user");
            Assert.False(hit);
            Assert.Contains("no-store", control, StringComparison.Ordinal);
            Assert.Contains("private", control, StringComparison.Ordinal);
            Assert.Contains("no-transform", control, StringComparison.Ordinal);
        }
        Assert.Equal("public, max-age=60", (await Visit("/own")).CacheControl);
        Assert.Equal((null, false), await Visit("/cached"));
        Assert.Equal((null, true), await Visit("/cached"));
        Assert.Equal(("no-cache, private", false), await Visit("/cached?user=1"));
        Assert.Equal(("no-cache, private", false), await Visit("/language"));
        app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<InertiaOptions>>().Value.DefaultCacheControl = null;
        Assert.Null((await Visit("/plain")).CacheControl);
        Assert.Equal((null, false), await Visit("/language"));
        Assert.Equal((null, false), await Visit("/language"));
        await app.StopAsync(TestContext.Current.CancellationToken);
        root.Delete(recursive: true);
    }

    [Fact]
    public async Task Pages_are_cached_per_visit_kind_and_never_with_flash()
    {
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.MapGet("/about", () => { calls++; return Inertia.Render("About", new InertiaProps { ["n"] = calls }); }).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        app.MapGet("/flashy", (HttpContext c) => { calls++; c.Inertia().Flash("toast", "hi"); return Inertia.Render("About"); }).CacheInertiaOutput();
        app.MapGet("/private", (HttpContext c) => { calls++; c.Response.Headers.CacheControl = "private, max-age=60"; return Inertia.Render("About"); }).CacheInertiaOutput();
        app.MapGet("/nostore", (HttpContext c) => { calls++; c.Response.Headers.CacheControl = "no-store"; return Inertia.Render("About"); }).CacheInertiaOutput();
        app.MapGet("/p/{slug}", (string slug) => { calls++; return Inertia.Render("About", new InertiaProps { ["slug"] = slug }); }).CacheInertiaOutput();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();

        Task<HttpResponseMessage> Visit(string url, string? partial = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, "1");
            if (partial is not null)
            {
                request.Headers.Add(InertiaHeaders.PartialComponent, "About");
                request.Headers.Add(InertiaHeaders.PartialData, partial);
            }

            return client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        await Visit("/about");
        await Visit("/about");
        Assert.Equal(1, calls);
        await Visit("/about", partial: "n");
        Assert.Equal(2, calls);
        await Visit("/about?page=2");
        Assert.Equal(3, calls);

        await Visit("/flashy");
        await Visit("/flashy");
        Assert.Equal(5, calls);

        // Marked per visitor by the handler: never stored.
        await Visit("/private");
        await Visit("/private");
        await Visit("/nostore");
        await Visit("/nostore");
        Assert.Equal(9, calls);

        // page.url echoes the exact path and query: casing and value order are part of the key.
        Assert.Contains("\"url\":\"/p/Foo\"", await (await Visit("/p/Foo")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("\"url\":\"/p/foo\"", await (await Visit("/p/foo")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        await Visit("/p/x?t=1&t=2");
        await Visit("/p/x?t=2&t=1");
        await Visit("/p/x?t=2&t=1");
        Assert.Equal(13, calls);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    // A prefetch of a stateless page renders the visit's bytes: the visit that follows reuses its entry, unless the app opts out.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_visit_reuses_the_entry_its_prefetch_stored(bool share)
    {
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        var endpoint = app.MapGet("/about", () => { calls++; return Inertia.Render("About", new InertiaProps { ["n"] = calls }); });
        if (share) endpoint.CacheInertiaOutput(TimeSpan.FromMinutes(1)); else endpoint.CacheInertiaOutputPerPurpose(TimeSpan.FromMinutes(1));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();
        async Task<byte[]> Visit(bool prefetch)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, "1");
            if (prefetch) request.Headers.Add(InertiaHeaders.Purpose, "prefetch");
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Contains(InertiaHeaders.Purpose, response.Headers.Vary);
            return await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        }

        var prefetched = await Visit(prefetch: true);
        var visited = await Visit(prefetch: false);
        if (share) Assert.Equal(prefetched, visited);
        Assert.Equal(share ? 1 : 2, calls);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    // A stored page carries an ETag: a revalidating browser gets a 304 from the output cache, without the body.
    [Fact]
    public async Task Stored_pages_answer_a_matching_If_None_Match_with_304()
    {
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.MapGet("/about", () => { calls++; return Inertia.Render("About", new InertiaProps { ["n"] = calls }); }).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();
        HttpRequestMessage Visit(string? etag = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/about");
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, "1");
            if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            return request;
        }

        using var first = await client.SendAsync(Visit(), TestContext.Current.CancellationToken);
        var etag = first.Headers.ETag?.ToString();
        Assert.NotNull(etag);
        using var hit = await client.SendAsync(Visit(), TestContext.Current.CancellationToken);
        Assert.Equal(etag, hit.Headers.ETag?.ToString());
        using var revalidated = await client.SendAsync(Visit(etag), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.Empty(await revalidated.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        using var other = await client.SendAsync(Visit("W/\"0000000000000000\""), TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.OK, other.StatusCode);
        Assert.Equal(1, calls);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    // Encrypted history pages hold the visitor's data, whether the flag is set per request or globally.
    [Fact]
    public async Task Pages_are_not_stored_when_history_encryption_is_on_globally()
    {
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => { o.Version = "1"; o.EncryptHistory = true; });
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.MapGet("/about", () => { calls++; return Inertia.Render("About"); }).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();
        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, "1");
            (await client.SendAsync(request, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        Assert.Equal(2, calls);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Metrics_distinguish_lookup_and_storage_policy_vetoes()
    {
        var measurements = new ConcurrentQueue<(string? Stage, string? Reason)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Meter.Name == InertiaDiagnostics.MeterName && instrument.Name == "inertia.output_cache.bypasses")
                meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            string? stage = null;
            string? reason = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "inertia.cache.stage") stage = tag.Value as string;
                if (tag.Key == "inertia.cache.reason") reason = tag.Value as string;
            }

            measurements.Enqueue((stage, reason));
        });
        listener.Start();
        var root = Directory.CreateTempSubdirectory("inertia-cache-metrics-");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "app.html"), "<html><body>@inertia</body></html>", ct);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.WebHost.UseTestServer();
            builder.Services.AddInertia(o => o.CspNonce = _ => "bm9uY2U=");
            builder.Services.AddOutputCache();
            await using var app = builder.Build();
            app.UseInertia();
            app.Use((http, next) =>
            {
                if (http.Request.Path == "/flash") http.Inertia().Flash("toast", "message");
                return next(http);
            });
            app.UseOutputCache();
            app.MapGet("/flash", () => Inertia.Render("About")).CacheInertiaOutput();
            app.MapGet("/nonce", () => Inertia.Render("About")).CacheInertiaOutput();
            app.MapGet("/region", (HttpContext http) =>
            {
                http.Response.Headers.Vary = "X-Region";
                return Render("About");
            }).CacheInertiaOutput();
            await app.StartAsync(ct);
            using var client = app.GetTestClient();
            using var flash = await client.GetAsync("/flash", ct);
            using var nonce = await client.GetAsync("/nonce", ct);
            flash.EnsureSuccessStatusCode();
            nonce.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
            using var region = await client.GetAsync("/region", ct);
            region.EnsureSuccessStatusCode();
            Assert.Contains(("lookup", "pending-state"), measurements);
            Assert.Contains(("store", "csp-nonce"), measurements);
            Assert.Contains(("store", "unkeyed-vary"), measurements);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Html_entries_are_keyed_on_the_server_version_so_the_reload_after_a_deploy_is_fresh()
    {
        var calls = 0;
        var version = "1";
        var root = Directory.CreateTempSubdirectory("inertia-oc-").FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "app.html"), "<html><body>@inertia</body></html>", TestContext.Current.CancellationToken);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.VersionResolver = _ => version);
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.MapGet("/about", () => { calls++; return Inertia.Render("About"); }).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();

        await client.GetAsync("/about", TestContext.Current.CancellationToken);
        await client.GetAsync("/about", TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        version = "2";
        await client.GetAsync("/about", TestContext.Current.CancellationToken);
        Assert.Equal(2, calls);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    // Output caching before authentication, or an authenticated second identity, must not store one user's page for everyone.
    // Recent ASP.NET Core 10 patches also refuse these; the policy must not depend on the runtime patch.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Authenticated_pages_are_never_looked_up_or_stored(bool secondaryIdentity)
    {
        var ct = TestContext.Current.CancellationToken;
        var reasons = new ConcurrentQueue<(string? Stage, string? Reason)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Meter.Name == InertiaDiagnostics.MeterName && instrument.Name == "inertia.output_cache.bypasses")
                meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            string? stage = null;
            string? reason = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "inertia.cache.stage") stage = tag.Value as string;
                if (tag.Key == "inertia.cache.reason") reason = tag.Value as string;
            }

            reasons.Enqueue((stage, reason));
        });
        listener.Start();
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o =>
        {
            o.Version = "1";
            o.Share("user", c => c.User.Identities.FirstOrDefault(i => i.IsAuthenticated)?.Name ?? "guest");
        });
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        // Documented order is after authentication. The mis-ordered pipeline authenticates after the lookup.
        if (secondaryIdentity) Authenticate();
        app.UseOutputCache();
        if (!secondaryIdentity) Authenticate();
        app.MapGet("/dashboard", () => { calls++; return Inertia.Render("Dashboard"); }).CacheInertiaOutput(TimeSpan.FromMinutes(1));
        await app.StartAsync(ct);
        var client = app.GetTestClient();

        async Task<string> Visit(string? user)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/dashboard");
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, "1");
            if (user is not null) request.Headers.Add("X-Test-User", user);
            using var response = await client.SendAsync(request, ct);
            return await response.Content.ReadAsStringAsync(ct);
        }

        Assert.Contains("\"user\":\"alice\"", await Visit("alice"), StringComparison.Ordinal);
        Assert.Contains("\"user\":\"alice\"", await Visit("alice"), StringComparison.Ordinal);
        Assert.Contains("\"user\":\"guest\"", await Visit(null), StringComparison.Ordinal);
        Assert.Equal(3, calls);
        Assert.Contains((secondaryIdentity ? "lookup" : "store", "authenticated"), reasons);
        await app.StopAsync(ct);

        void Authenticate() => app.Use((http, next) =>
        {
            if (http.Request.Headers["X-Test-User"].ToString() is { Length: > 0 } user)
            {
                var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, user)], "Test");
                // A second scheme adds its identity next to the anonymous primary one.
                http.User = secondaryIdentity ? new ClaimsPrincipal([new ClaimsIdentity(), identity]) : new ClaimsPrincipal(identity);
            }

            return next(http);
        });
    }

    // One stored response answers every client: it is whole whatever the first client held, and an old version never makes an entry.
    [Fact]
    public async Task Cached_pages_ignore_held_props_and_old_versions_bypass_the_cache()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => { o.Version = "2"; o.AnswerReloadsFromOldVersions = true; });
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        var calls = 0;
        InertiaResult Page() { calls++; return Render("Prices", new InertiaProps { ["price"] = Prop(() => 5).SkipUnchanged() }); }
        app.MapGet("/cached", Page).CacheInertiaOutput();
        app.MapGet("/plain", Page);
        await app.StartAsync(ct);
        using var client = app.GetTestClient();

        async Task<(string Body, string? Tags)> Reload(string path, string held, string version = "2")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add(InertiaHeaders.Inertia, "true");
            request.Headers.Add(InertiaHeaders.Version, version);
            request.Headers.Add(InertiaHeaders.PartialComponent, "Prices");
            request.Headers.Add(InertiaHeaders.PartialData, "price");
            request.Headers.Add(InertiaHeaders.HeldProps, held);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadAsStringAsync(ct), response.Headers.TryGetValues(InertiaHeaders.PropTags, out var tags) ? tags.Single() : null);
        }

        var tags = (await Reload("/plain", "none")).Tags!;
        Assert.DoesNotContain("price", (await Reload("/plain", tags)).Body, StringComparison.Ordinal);
        calls = 0;
        for (var i = 0; i < 2; i++)
        {
            var (body, cachedTags) = await Reload("/cached", tags);
            Assert.Contains("\"price\":5", body, StringComparison.Ordinal);
            Assert.Null(cachedTags);
        }

        Assert.Equal(1, calls);
        for (var i = 0; i < 2; i++) Assert.Contains("\"version\":\"1\"", (await Reload("/cached", "none", version: "1")).Body, StringComparison.Ordinal);
        Assert.Equal(3, calls);
    }
}
