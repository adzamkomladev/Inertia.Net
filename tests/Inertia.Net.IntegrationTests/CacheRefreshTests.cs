using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.IntegrationTests;

/// <summary>Stale-while-revalidate through the real request pipeline: the refresh runs after the response with an independently owned service scope.</summary>
public sealed class CacheRefreshTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stale_prop_is_refreshed_after_its_response_with_an_independent_service_scope(bool outputCache)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        var time = new FakeTimeProvider();
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddInertia();
        builder.Services.AddOutputCache();
        builder.Services.AddSingleton<Loads>();
        builder.Services.AddScoped<RequestDb>();
        await using var app = builder.Build();
        app.UseInertia();
        if (outputCache) app.UseOutputCache();
        app.MapGet("/stats", (IServiceScopeFactory scopes) => Render("Stats", new InertiaProps
        {
            ["n"] = Prop(async ct =>
            {
                await using var scope = scopes.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<RequestDb>().LoadAsync(ct);
            }).Cache("stats", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromMinutes(5)),
        })).CacheInertiaOutput();
        await app.StartAsync(TestContext.Current.CancellationToken);
        var client = app.GetTestClient();
        var loads = app.Services.GetRequiredService<Loads>();

        async Task<int?> GetAsync(string url = "/stats")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url) { Headers = { { InertiaHeaders.Inertia, "true" } } };
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            var page = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
            return (int?)page["props"]!["n"];
        }

        // Populate only the inner prop for /stats; the first output candidate at that URL is stale.
        Assert.Equal(1, await GetAsync("/stats?seed=1"));
        time.Advance(TimeSpan.FromMinutes(2));

        // The refresh's loader waits on the gate, so this response arriving at all shows the loader runs after it.
        Assert.Equal(1, await GetAsync());
        Assert.Equal(1, await GetAsync());
        loads.Gate.SetResult();
        await loads.Refreshed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // The refresh stores the value once its loader has returned; until then requests still get the stale one. One of them may read it
        // just before the store and claim a refresh just after, which then finds the value fresh and does not run the loader again.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        int? n;
        while ((n = await GetAsync()) == 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, n);
        Assert.Equal(2, loads.Count);
    }

    private sealed class Loads
    {
        public int Count;

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Refreshed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RequestDb(Loads loads) : IDisposable
    {
        private bool _disposed;

        public async Task<int> LoadAsync(CancellationToken cancellationToken)
        {
            var n = Interlocked.Increment(ref loads.Count);
            if (n > 1)
            {
                await loads.Gate.Task.WaitAsync(cancellationToken);
            }

            ObjectDisposedException.ThrowIf(_disposed, this);
            if (n > 1)
            {
                loads.Refreshed.TrySetResult();
            }

            return n;
        }

        public void Dispose() => _disposed = true;
    }
}
