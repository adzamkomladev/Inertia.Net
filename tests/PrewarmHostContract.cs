using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

// Two independently started hosts use the actual shared store, not a mock coordinator.
internal static class PrewarmHostContract
{
    public static async Task VerifyAsync(IInertiaCacheStore first, IInertiaCacheStore second, CancellationToken token,
        StorePartition? partition = null)
    {
        var root = Directory.CreateTempSubdirectory();
        const string path = "/home?currency=EUR";
        var endpointCalls = 0;
        var renders = 0;
        try
        {
            await File.WriteAllTextAsync(Path.Join(root.FullName, "app.html"), "<html>@inertia</html>", token);
            if (partition is not null)
            {
                await VerifyTakeoverAsync();
                return;
            }
            await using var a = Create(first);
            await a.StartAsync(token);
            var stored = await ConfirmedAsync(a, token);
            Assert.Equal("stored", stored.LastResult);
            Assert.NotNull(stored.NextAttempt);
            await using var b = Create(second);
            await b.StartAsync(token);
            var peer = await ConfirmedAsync(b, token);
            Assert.Equal("fresh", peer.LastResult);
            Assert.Equal(stored.NextAttempt.Value.ToUnixTimeMilliseconds(), peer.NextAttempt!.Value.ToUnixTimeMilliseconds());
            Assert.Equal(1, endpointCalls);
            Assert.Equal(1, renders);

            using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(b.Urls.Single()) };
            client.DefaultRequestHeaders.Host = "public.example";
            Assert.Contains("render-1", await client.GetStringAsync(path, token));
            Assert.Equal(1, renders);
            await a.StopAsync(token);

            // A successful clear on the surviving host retires the old deadline as well as the bytes.
            await b.Services.GetRequiredService<IInertiaCache>().ClearSsrAsync(token);
            var renewed = await ConfirmedAsync(b, token);
            Assert.Equal("stored", renewed.LastResult);
            Assert.Equal(2, renders);
            Assert.Contains("render-2", await client.GetStringAsync(path, token));
            Assert.Equal(2, renders);

            // Same origin, page JSON and asset version, but a different renderer deployment.
            await using var candidate = Create(first, "deployment-b");
            await candidate.StartAsync(token);
            Assert.Equal("stored", (await ConfirmedAsync(candidate, token)).LastResult);
            using var next = new HttpClient(new SocketsHttpHandler { UseProxy = false })
            {
                BaseAddress = new Uri(candidate.Urls.Single()),
            };
            next.DefaultRequestHeaders.Host = "public.example";
            Assert.Contains("render-3", await next.GetStringAsync(path, token));
            await candidate.StopAsync(token);
            Assert.Contains("render-2", await client.GetStringAsync(path, token));
            Assert.Equal(3, renders);
            await b.StopAsync(token);

            // A worker from the original deployment resumes after rollback to its own revision.
            // The key is identical, so revision isolation alone cannot protect the restored bytes.
            await first.RemoveByTagAsync(InertiaCacheTags.Ssr, token);
            await VerifyTakeoverAsync();

            // Disable the new policies, then restore them one at a time on the same public route.
            foreach (var policy in new[] { Policy.Off, Policy.Automatic, Policy.AfterClear, Policy.Distributed })
            {
                await using var host = Create(first, policy: policy);
                await host.StartAsync(token);
                if (policy != Policy.Off)
                    Assert.Equal("fresh", (await ConfirmedAsync(host, token)).LastResult);
                using var visit = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(host.Urls.Single()) };
                visit.DefaultRequestHeaders.Host = "public.example";
                Assert.Contains("render-5", await visit.GetStringAsync(path, token));
                Assert.Equal(5, renders);
                await host.StopAsync(token);
            }
        }
        finally
        {
            root.Delete(true);
        }

        async Task VerifyTakeoverAsync()
        {
            var winner = renders + 2;
            var calls = endpointCalls;
            var suspended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var old = Create(first, beforeReply: ct =>
            {
                suspended.TrySetResult();
                return resume.Task.WaitAsync(ct);
            }, leaseDuration: partition is null ? null : TimeSpan.FromSeconds(2));
            await old.StartAsync(token);
            await suspended.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            if (partition is null)
                await second.RemoveByTagAsync(InertiaCacheTags.Ssr, token);
            else
                // No clear or release: only expiry can admit the other host.
                await partition.DisconnectAsync(first, token);
            await using var rollback = Create(second);
            await rollback.StartAsync(token);
            var restored = await ConfirmedAsync(rollback, token);
            Assert.Equal("stored", restored.LastResult);
            Assert.Equal(winner, renders);
            if (partition is not null) await partition.ReconnectAsync(first, token);
            var diagnostics = old.Services.GetRequiredService<IInertiaSsrPrewarmDiagnostics>();
            Assert.Equal("pending", Assert.Single(diagnostics.GetStatus()).LastResult);
            resume.SetResult();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (Assert.Single(diagnostics.GetStatus()).LastResult == "pending")
                await Task.Delay(10, timeout.Token);
            Assert.Equal("unconfirmed", Assert.Single(diagnostics.GetStatus()).LastResult);
            await old.StopAsync(token);

            await using var reader = Create(first);
            await reader.StartAsync(token);
            var observed = await ConfirmedAsync(reader, token);
            Assert.Equal("fresh", observed.LastResult);
            Assert.Equal(restored.NextAttempt!.Value.ToUnixTimeMilliseconds(), observed.NextAttempt!.Value.ToUnixTimeMilliseconds());
            using var check = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(reader.Urls.Single()) };
            check.DefaultRequestHeaders.Host = "public.example";
            Assert.Contains($"render-{winner}", await check.GetStringAsync(path, token));
            Assert.Equal(winner, renders);
            Assert.Equal(calls + 3, endpointCalls);
            await reader.StopAsync(token);
            await rollback.StopAsync(token);
        }

        WebApplication Create(IInertiaCacheStore store, string revision = "deployment-a",
            Func<CancellationToken, Task>? beforeReply = null, Policy policy = Policy.Distributed, TimeSpan? leaseDuration = null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Services.AddSingleton(store);
            builder.Services.AddInertia(o =>
            {
                o.Version = "1";
                o.Ssr.Mode = SsrMode.Required;
                if (partition is not null) o.Ssr.Timeout = TimeSpan.FromSeconds(30);
                var cache = o.Ssr.Cache;
                cache.Duration = TimeSpan.FromMinutes(5);
                cache.PrewarmOrigin = new Uri("http://public.example");
                cache.RenderRevision = revision;
                if (policy == Policy.Off) return;
                cache.PrewarmPaths.Add(path);
                cache.AutoPrewarm = true;
                cache.RewarmAfterClear = policy is Policy.AfterClear or Policy.Distributed;
                cache.RefreshAhead = TimeSpan.FromMinutes(1);
            });
            if (policy == Policy.Distributed) builder.Services.AddInertiaDistributedPrewarm(leaseDuration);
            builder.Services.AddHttpClient(InertiaSsr.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new Renderer(() => Interlocked.Increment(ref renders), beforeReply));
            var app = builder.Build();
            app.UseInertia();
            app.MapGet("/home", () =>
            {
                Interlocked.Increment(ref endpointCalls);
                return Inertia.Render("Home");
            });
            return app;
        }
    }

    private enum Policy { Off, Automatic, AfterClear, Distributed }

    private static async Task<SsrPrewarmStatus> ConfirmedAsync(WebApplication app, CancellationToken token)
    {
        var diagnostics = app.Services.GetRequiredService<IInertiaSsrPrewarmDiagnostics>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            var status = Assert.Single(diagnostics.GetStatus());
            if (status.Confirmed) return status;
            Assert.True(status.LastResult is "pending" or "fresh" or "cleared" or "stored" or "contention", status.LastResult);
            await Task.Delay(20, timeout.Token);
        }
    }

    private sealed class Renderer(Func<int> next, Func<CancellationToken, Task>? beforeReply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var number = next();
            if (beforeReply is not null) await beforeReply(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"head":[],"body":"<div>render-{{number}}</div>"}"""),
            };
        }
    }
}
