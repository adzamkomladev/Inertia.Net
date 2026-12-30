using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.IntegrationTests;

public sealed class SsrOutputCacheTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Only_complete_public_renders_are_stored(bool behind, bool compressed)
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Join(root.FullName, "app.html"), "<html>@inertia</html>", ct);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            var store = new Store();
            using var renderer = new Renderer(behind);
            var time = new FakeTimeProvider();
            builder.Services.AddSingleton<TimeProvider>(time);
            builder.Services.AddInertia(o =>
            {
                o.Version = "1";
                o.Ssr.Mode = SsrMode.Preferred;
                o.Ssr.Cache.Duration = TimeSpan.FromMinutes(1);
                o.Ssr.Cache.StaleFor = TimeSpan.FromMinutes(5);
                o.Ssr.Cache.RenderBehind = behind;
            });
            builder.Services.AddSingleton<IInertiaCacheStore>(store);
            builder.Services.AddHttpClient(InertiaSsr.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer);
            builder.Services.AddOutputCache();
            if (compressed) builder.Services.AddResponseCompression();
            await using var app = builder.Build();
            app.UseInertia();
            app.UseOutputCache();
            if (compressed) app.UseWhen(http => http.Request.Path == "/", branch => branch.UseResponseCompression());
            var calls = 0;
            var spaCalls = 0;
            var requiredCalls = 0;
            app.MapGet("/spa", () =>
            {
                Interlocked.Increment(ref spaCalls);
                return Render("Home").WithoutSsr();
            }).CacheInertiaOutput();
            app.MapGet("/required", () =>
            {
                Interlocked.Increment(ref requiredCalls);
                return Render("Home").WithSsr(SsrMode.Required);
            }).CacheInertiaOutput();
            var home = app.MapGet("/", () =>
            {
                Interlocked.Increment(ref calls);
                return Render("Home");
            });
            if (compressed) home.CacheCompressedInertiaOutput(TimeSpan.FromHours(1));
            else home.CacheInertiaOutput(TimeSpan.FromHours(1));
            await app.StartAsync(ct);
            using var client = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                UseCookies = false,
                AutomaticDecompression = compressed ? DecompressionMethods.GZip : DecompressionMethods.None,
            })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };
            Task<string> Visit() => client.GetStringAsync("/", ct);
            Assert.DoesNotContain("rendered", await Visit());
            if (behind)
            {
                try
                {
                    await renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    Assert.DoesNotContain("rendered", await Visit());
                }
                finally
                {
                    renderer.Release.TrySetResult();
                }

                await store.Written.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }

            var html = await Visit();
            Assert.Contains("rendered", html);
            Assert.Equal(behind ? 3 : 2, calls);
            Assert.Equal(behind ? 1 : 2, renderer.Calls);
            client.DefaultRequestHeaders.Add("X-Inertia-Prewarm", "1");
            Assert.Equal(html, await Visit());
            Assert.Equal(behind ? 3 : 2, calls);

            // A real internal warmup must reach the endpoint even with a complete public entry.
            await app.Services.GetRequiredService<IInertiaCache>().ClearSsrAsync(ct);
            await app.Services.GetRequiredService<IInertiaSsrPrewarmer>().WarmAsync(["/"], ct);
            Assert.Equal(behind ? 2 : 3, renderer.Calls);
            Assert.Equal(html, await Visit());
            Assert.Equal(behind ? 4 : 3, calls);

            // With no public entry, internal visits must not create one either.
            var warmer = app.Services.GetRequiredService<IInertiaSsrPrewarmer>();
            await warmer.WarmAsync(["/?other=1"], ct);
            time.Advance(TimeSpan.FromMinutes(2));
            var before = calls;
            Assert.Contains("rendered", await client.GetStringAsync("/?other=1", ct));
            Assert.Contains("rendered", await client.GetStringAsync("/?other=1", ct));
            Assert.Equal(before + 2, calls);

            var required = await client.GetStringAsync("/required", ct);
            Assert.Contains("rendered", required);
            Assert.Equal(required, await client.GetStringAsync("/required", ct));
            Assert.Equal(1, requiredCalls);

            var spa = await client.GetStringAsync("/spa", ct);
            Assert.DoesNotContain("rendered", spa);
            Assert.Equal(spa, await client.GetStringAsync("/spa", ct));
            Assert.Equal(1, spaCalls);
            client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
            client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
            var json = await client.GetStringAsync("/spa", ct);
            Assert.Contains("\"component\":\"Home\"", json);
            Assert.Equal(json, await client.GetStringAsync("/spa", ct));
            Assert.Equal(2, spaCalls);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task Sensitive_html_is_rendered_each_time_even_with_explicit_caching()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Join(root.FullName, "app.html"), "<html>@inertia</html>", ct);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.WebHost.UseTestServer();
            var store = new Store();
            using var renderer = new Renderer(false) { Calls = 1 };
            builder.Services.AddInertia(o =>
            {
                o.Version = "1";
                o.Ssr.Mode = SsrMode.Required;
                o.Ssr.Cache.Duration = TimeSpan.FromMinutes(1);
                o.FetchDeferredPropsEarly = true;
                o.AllowEarlyFetch = (_, _) => throw new InvalidOperationException("Early requests must be disabled.");
            });
            builder.Services.AddSingleton<IInertiaCacheStore>(store);
            builder.Services.AddHttpClient(InertiaSsr.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => renderer);
            await using var app = builder.Build();
            app.UseInertia();
            app.MapGet("/", () => Render("Account", new InertiaProps { ["later"] = Defer(() => 1) })
                .WithSsrCache(TimeSpan.FromMinutes(1))).WithMetadata(new InertiaSensitiveAttribute());
            await app.StartAsync(ct);
            using var client = app.GetTestClient();
            Assert.Contains("rendered 2", await client.GetStringAsync("/", ct));
            Assert.Contains("rendered 3", await client.GetStringAsync("/", ct));
            Assert.False(store.Written.Task.IsCompleted);
        }
        finally
        {
            root.Delete(true);
        }
    }

    private sealed class Renderer(bool behind) : HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref Calls);
            if (call == 1)
            {
                if (!behind) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                Started.SetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"head":[],"body":"<div>rendered {{call}}</div>"}"""),
            };
        }
    }

    private sealed class Store : IInertiaCacheStore
    {
        private readonly ConcurrentDictionary<InertiaCacheKey, byte[]> _values = new();
        public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) =>
            new(_values.GetValueOrDefault(key));

        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            _values[key] = value;
            Written.TrySetResult();
            return default;
        }

        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            _values.Clear();
            return default;
        }
    }
}
