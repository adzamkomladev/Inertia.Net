using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class CompressedOutputCacheTests
{
    [Fact]
    public async Task One_dependency_commit_invalidates_lazy_data_and_all_encoded_representations()
    {
        var ct = TestContext.Current.CancellationToken;
        const string tag = "catalog:7";
        var recipe = new InertiaPropCache(InertiaPropCache.ScopedKey("catalog", "7", "fr"), TimeSpan.FromMinutes(5), tags: [tag]);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddInertiaLocalCache();
        builder.Services.AddInertiaCacheDependency(tag);
        builder.Services.AddOutputCache();
        builder.Services.AddResponseCompression();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.UseResponseCompression();
        var loads = 0;
        var keys = 0;
        app.MapGet("/catalog", () => Render("Catalog", new InertiaProps
        {
            ["price"] = Prop(() => 20 + ++loads).Cache(() => { keys++; return recipe; }),
        })).CacheCompressedInertiaOutput().WithInertiaCacheDependency(tag);
        await app.StartAsync(ct);
        await app.Services.GetRequiredService<IInertiaCache>().SetPropAsync(recipe, 10, ct);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");

        async Task Check(int price)
        {
            using var plain = await client.GetAsync("/catalog", ct);
            var json = await plain.Content.ReadAsStringAsync(ct);
            Assert.Contains($"\"price\":{price}", json);
            using var request = new HttpRequestMessage(HttpMethod.Get, "/catalog");
            request.Headers.Add("Accept-Encoding", "gzip");
            using var zipped = await client.SendAsync(request, ct);
            Assert.Equal("gzip", Assert.Single(zipped.Content.Headers.ContentEncoding));
            using var gzip = new GZipStream(await zipped.Content.ReadAsStreamAsync(ct), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            Assert.Equal(json, await reader.ReadToEndAsync(ct));
        }

        await Check(10);
        await Check(10);
        Assert.Equal(0, loads);
        Assert.Equal(2, keys);
        Assert.Empty(await app.Services.GetRequiredService<IInertiaCacheDependencies>().InvalidateAsync(tag, ct));
        await Check(21);
        await Check(21);
        Assert.Equal(1, loads);
        Assert.Equal(4, keys);
    }

    [Fact]
    public async Task Private_responses_and_unkeyed_application_variants_are_never_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        builder.Services.AddResponseCompression();
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        app.UseResponseCompression();
        var calls = 0;
        app.MapGet("/{kind}", (HttpContext http, string kind) =>
        {
            calls++;
            switch (kind)
            {
                case "private": http.Response.Headers.CacheControl = "private"; break;
                case "nostore": http.Response.Headers.CacheControl = "no-store"; break;
                case "vary": http.Response.Headers.Vary = "X-Region"; break;
                case "cookie": http.Response.Cookies.Append("k", "v", new CookieOptions { Secure = true, HttpOnly = true }); break;
                case "flash": http.Inertia().Flash("toast", "ok"); break;
                case "encrypted": http.Inertia().EncryptHistory(); break;
            }
            return Render("Home");
        }).CacheCompressedInertiaOutput(varyByPurpose: true);
        app.MapGet("/ordinary", () => { calls++; return Render("Ordinary"); }).CacheInertiaOutput();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip");
        using var encoded = await client.GetAsync("/ordinary", ct);
        Assert.Equal("gzip", Assert.Single(encoded.Content.Headers.ContentEncoding));
        client.DefaultRequestHeaders.Remove("Accept-Encoding");
        Assert.Contains("\"component\":\"Ordinary\"", await client.GetStringAsync("/ordinary", ct));
        Assert.Equal(2, calls);
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip");
        foreach (var kind in new[] { "private", "nostore", "vary", "cookie", "flash", "encrypted" })
        {
            var before = calls;
            using var first = await client.GetAsync("/" + kind, ct);
            using var repeat = await client.GetAsync("/" + kind, ct);
            Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
            Assert.Equal(before + 2, calls);
        }

        var publicStart = calls;
        client.DefaultRequestHeaders.Add("Purpose", "prefetch");
        using var prefetch = await client.GetAsync("/public", ct);
        client.DefaultRequestHeaders.Remove("Purpose");
        using var visit = await client.GetAsync("/public", ct);
        using var hit = await client.GetAsync("/public", ct);
        Assert.Equal(publicStart + 2, calls);
        client.DefaultRequestHeaders.Add(InertiaHeaders.ExceptOnceProps, "feed");
        using var once = await client.GetAsync("/public", ct);
        client.DefaultRequestHeaders.Add(InertiaHeaders.PartialComponent, "Home");
        client.DefaultRequestHeaders.Add(InertiaHeaders.PartialData, "count");
        using var partial = await client.GetAsync("/public", ct);
        using var query = await client.GetAsync("/public?x=a&x=b", ct);
        using var reversed = await client.GetAsync("/public?x=b&x=a", ct);
        client.DefaultRequestHeaders.Host = "another.example";
        using var host = await client.GetAsync("/public", ct);
        Assert.Equal(publicStart + 7, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Negotiated_variants_share_only_matching_public_bytes(bool json)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Join(root.FullName, "app.html"), "<html>@inertia</html>", ct);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.WebHost.UseTestServer();
            var version = "1";
            builder.Services.AddInertia(o => o.VersionResolver = _ => version);
            builder.Services.AddOutputCache();
            builder.Services.AddResponseCompression(o =>
            {
                o.Providers.Add<GzipCompressionProvider>();
                o.Providers.Add<BrotliCompressionProvider>();
#if NET11_0_OR_GREATER
                o.Providers.Add<ZstandardCompressionProvider>();
#endif
            });
            await using var app = builder.Build();
            app.UseInertia();
            app.Use(async (http, next) =>
            {
                if (http.Request.Headers.ContainsKey("X-Test-Identity"))
                {
                    http.User.AddIdentity(new System.Security.Claims.ClaimsIdentity("secondary"));
                }
                await next(http);
            });
            app.UseOutputCache();
            app.UseResponseCompression();
            var calls = 0;
            app.MapMethods("/", ["GET", "HEAD"], () =>
            {
                calls++;
                return Render("Home", new InertiaProps { ["text"] = new string('a', 5000) });
            }).CacheCompressedInertiaOutput(tags: ["home"]);
            await app.StartAsync(ct);
            using var client = app.GetTestClient();
            if (json)
            {
                client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
                client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
            }

            async Task<HttpResponseMessage> Get(string? accept, string? etag = null, string? header = null, string? value = null, HttpMethod? method = null)
            {
                using var request = new HttpRequestMessage(method ?? HttpMethod.Get, "/");
                if (accept is not null) request.Headers.Add("Accept-Encoding", accept);
                if (etag is not null) request.Headers.Add("If-None-Match", etag);
                if (header is not null) request.Headers.Add(header, value);
                var response = await client.SendAsync(request, ct);
                Assert.Contains("Accept-Encoding", response.Headers.Vary);
                Assert.Contains(InertiaHeaders.Inertia, response.Headers.Vary);
                return response;
            }

            using var first = await Get(null);
            var original = await first.Content.ReadAsByteArrayAsync(ct);
            Assert.True(original.Length > 5000);
            foreach (var accept in new[] { "gzip;q=0", "unknown", "identity", "identity;q=1, br;q=0.2" })
            {
                using var identity = await Get(accept);
                Assert.Empty(identity.Content.Headers.ContentEncoding);
                Assert.Equal(original, await identity.Content.ReadAsByteArrayAsync(ct));
            }
            Assert.Equal(1, calls);
            var variants = new[] { "gzip", "br",
#if NET11_0_OR_GREATER
                "zstd",
#endif
            };
            foreach (var encoding in variants)
            {
                var before = calls;
                using var fill = await Get(encoding, header: "Purpose", value: "prefetch");
                var etag = fill.Headers.ETag!.ToString();
                Assert.NotEqual(first.Headers.ETag!.ToString(), etag);
                using var hit = await Get(encoding == "gzip" ? "*" : encoding + ", gzip;q=0.1");
                Assert.Equal(encoding, Assert.Single(hit.Content.Headers.ContentEncoding));
                Assert.Equal(etag, hit.Headers.ETag!.ToString());
                var bytes = await hit.Content.ReadAsByteArrayAsync(ct);
                Assert.Equal(await fill.Content.ReadAsByteArrayAsync(ct), bytes);
                Assert.True(bytes.Length < original.Length);
                using var stream = new MemoryStream(bytes);
                using Stream decoded = encoding switch
                {
                    "gzip" => new GZipStream(stream, CompressionMode.Decompress),
#if NET11_0_OR_GREATER
                    "zstd" => new ZstandardStream(stream, CompressionMode.Decompress),
#endif
                    _ => new BrotliStream(stream, CompressionMode.Decompress),
                };
                using var plain = new MemoryStream();
                await decoded.CopyToAsync(plain, ct);
                Assert.Equal(original, plain.ToArray());
                using var revalidated = await Get(encoding, etag);
                Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
                Assert.Empty(await revalidated.Content.ReadAsByteArrayAsync(ct));
                using var mixed = await Get(null, etag);
                Assert.Equal(HttpStatusCode.OK, mixed.StatusCode);
                Assert.Equal(before + 1, calls);
            }

            using var authenticated = await Get(null, header: "X-Test-Identity", value: "secondary");
            Assert.NotEqual(first.Headers.ETag, authenticated.Headers.ETag);
            var count = calls;
            Assert.Equal(variants.Length + 2, count);
            using var ranged = await Get("gzip", header: "Range", value: "bytes=0-8");
            using var cookie = await Get("gzip", header: "Cookie", value: "session=1");
            using var head = await Get(null, method: HttpMethod.Head);
            Assert.Equal(count + 3, calls);
            await app.Services.GetRequiredService<IOutputCacheStore>().EvictByTagAsync("home", ct);
            using var after = await Get("gzip");
            using var afterIdentity = await Get(null);
            Assert.Equal(count + 5, calls);
            if (!json)
            {
                version = "2";
                using var deployed = await Get("gzip", after.Headers.ETag!.ToString());
                Assert.Equal(HttpStatusCode.OK, deployed.StatusCode);
                Assert.NotEqual(after.Headers.ETag, deployed.Headers.ETag);
                Assert.Equal(count + 6, calls);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData("https", false, false)]
    [InlineData("http", true, false)]
    [InlineData("http", false, true)]
    public async Task Compression_rules_and_wrong_order_never_replay_encoded_bytes_as_identity(string scheme, bool excludeJson, bool reversed)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        builder.Services.AddResponseCompression(o =>
        {
            if (excludeJson) o.ExcludedMimeTypes = ["application/json"];
        });
        await using var app = builder.Build();
        app.UseInertia();
        if (reversed) app.UseResponseCompression();
        app.UseOutputCache();
        if (!reversed) app.UseResponseCompression();
        var calls = 0;
        app.MapGet("/", () => { calls++; return Render("Home"); }).CacheCompressedInertiaOutput();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri($"{scheme}://localhost");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip");
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.GetAsync("/", ct);
            Assert.Equal(reversed, response.Content.Headers.ContentEncoding.Contains("gzip"));
        }
        client.DefaultRequestHeaders.Remove("Accept-Encoding");
        Assert.Contains("\"component\":\"Home\"", await client.GetStringAsync("/", ct));
        Assert.Equal(reversed ? 3 : 1, calls);
    }
}
