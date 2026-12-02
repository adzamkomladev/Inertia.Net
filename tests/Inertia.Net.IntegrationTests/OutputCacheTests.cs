using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

/// <summary><c>CacheInertiaOutput()</c>: whole-response caching keyed on the Inertia headers, never for per-visitor state.</summary>
public sealed class OutputCacheTests
{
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
}
