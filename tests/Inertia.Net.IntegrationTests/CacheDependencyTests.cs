using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class CacheDependencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_shared_output_store_keeps_deployments_separate_and_supports_rollback(bool compressed)
    {
        var token = TestContext.Current.CancellationToken;
        await using var shared = new ServiceCollection().AddLogging().AddOutputCache().BuildServiceProvider();
        var store = shared.GetRequiredService<IOutputCacheStore>();
        var executions = 0;
        async Task<string> VisitAsync(string? revision, bool? noStoreFirst = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            builder.WebHost.UseTestServer();
            builder.Services.AddInertia(o =>
            {
                o.Version = "same-assets";
                o.Ssr.Cache.RenderRevision = revision;
            });
            builder.Services.AddOutputCache();
            builder.Services.AddSingleton(store);
            builder.Services.AddResponseCompression();
            await using var app = builder.Build();
            app.UseInertia();
            app.UseOutputCache();
            if (compressed) app.UseResponseCompression();
            var endpoint = app.MapGet("/page", () => Inertia.Render("Page", new InertiaProps { ["build"] = ++executions }));
            if (noStoreFirst == true) endpoint.WithInertiaNoStore();
            if (compressed) endpoint.CacheCompressedInertiaOutput(TimeSpan.FromMinutes(10));
            else endpoint.CacheInertiaOutput(TimeSpan.FromMinutes(10));
            if (noStoreFirst == false) endpoint.WithInertiaNoStore();
            await app.StartAsync(token);
            using var client = app.GetTestClient();
            client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
            client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "same-assets");
            using var response = await client.GetAsync("/page", token);
            response.EnsureSuccessStatusCode();
            if (noStoreFirst is not null)
            {
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Contains(InertiaHeaders.Inertia, response.Headers.Vary);
            }
            var body = await response.Content.ReadAsStringAsync(token);
            await app.StopAsync(token);
            return body;
        }

        var original = await VisitAsync(null);
        var updated = await VisitAsync("revision-2");
        Assert.NotEqual(original, updated);
        Assert.Equal(original, await VisitAsync(null));
        Assert.Equal(updated, await VisitAsync("revision-2"));
        Assert.Equal(2, executions);
        // A deployment adding the convention must bypass the warm public entry in either registration order.
        Assert.NotEqual(updated, await VisitAsync("revision-2", true));
        Assert.NotEqual(updated, await VisitAsync("revision-2", false));
        Assert.Equal(updated, await VisitAsync("revision-2"));
        Assert.Equal(4, executions);
    }

    [Fact]
    public async Task Requiring_distributed_prewarm_on_private_memory_fails_startup()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia();
        builder.Services.AddInertiaDistributedPrewarm();
        await using var app = builder.Build();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains(nameof(IInertiaCoordinatedCacheStore), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_output_response_cannot_repopulate_the_group_after_a_commit(bool compressed)
    {
        var token = TestContext.Current.CancellationToken;
        const string tag = "catalog:tenant:7";
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o => o.Ssr.Cache.RenderRevision = "build-1");
        builder.Services.AddOutputCache();
        builder.Services.AddResponseCompression();
        builder.Services.AddInertiaCacheDependency(tag, "/catalog", "/catalog");
        var warmer = new Warmer();
        builder.Services.AddSingleton<IInertiaSsrPrewarmer>(warmer);
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        if (compressed) app.UseResponseCompression();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var endpoint = app.MapGet("/catalog", async () =>
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 1)
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            }
            return Inertia.Render("Catalog", new InertiaProps { ["n"] = n });
        }).WithInertiaCacheDependency(tag);
        if (compressed) endpoint.CacheCompressedInertiaOutput();
        else endpoint.CacheInertiaOutput();
        await app.StartAsync(token);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        var cache = app.Services.GetRequiredService<IInertiaCache>();
        await cache.SetPropAsync("p", 1, TimeSpan.FromMinutes(1), tags: [tag], cancellationToken: token);
        var first = client.GetStringAsync("/catalog", token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        var groups = app.Services.GetRequiredService<IInertiaCacheDependencies>();
        Assert.Empty(await groups.InvalidateAsync(tag, token));
        release.SetResult();
        Assert.Contains("\"n\":1", await first, StringComparison.Ordinal);
        Assert.Null(await app.Services.GetRequiredService<IInertiaCacheStore>().GetAsync(new(InertiaCacheEntryKind.Prop, "p"), token));
        Assert.Contains("\"n\":2", await client.GetStringAsync("/catalog", token), StringComparison.Ordinal);
        await cache.ClearSsrAsync(token);
        Assert.Contains("\"n\":2", await client.GetStringAsync("/catalog", token), StringComparison.Ordinal);
        Assert.Equal(2, calls);
        if (compressed)
        {
            client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip");
            using var gzip = await client.GetAsync("/catalog", token);
            Assert.Contains("gzip", gzip.Content.Headers.ContentEncoding);
            using var cached = await client.GetAsync("/catalog", token);
            Assert.Equal(3, calls);
            Assert.Empty(await groups.InvalidateAsync(tag, token));
            using var refreshed = await client.GetAsync("/catalog", token);
            Assert.Equal(4, calls);
        }
        Assert.Equal(["/catalog"], await warmer.Paths.Task.WaitAsync(TimeSpan.FromSeconds(5), token));
        await app.StopAsync(token);
    }

    private sealed class Warmer : IInertiaSsrPrewarmer
    {
        public readonly TaskCompletionSource<string[]> Paths = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WarmAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
        {
            Paths.TrySetResult([.. paths]);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_failed_source_expiration_reports_the_retryable_step_and_skips_warming()
    {
        var token = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia();
        builder.Services.AddOutputCache();
        builder.Services.AddInertiaCacheDependency("catalog", "/catalog");
        var warmer = new Warmer();
        builder.Services.AddSingleton<IInertiaSsrPrewarmer>(warmer);
        builder.Services.AddSingleton<IInertiaCacheStore>(new UnavailableStore());
        await using var app = builder.Build();
        var groups = app.Services.GetRequiredService<IInertiaCacheDependencies>();
        var failures = await groups.InvalidateAsync("catalog", token);
        Assert.IsType<IOException>(failures["props"]);
        Assert.False(warmer.Paths.Task.IsCompleted);
    }

    private sealed class UnavailableStore : IInertiaCacheStore
    {
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken) => throw new IOException("offline");
        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
