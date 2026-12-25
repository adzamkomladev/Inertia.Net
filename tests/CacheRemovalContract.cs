using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

/// <summary>
/// A removal of one cached prop must not reject the fill of another that is under way, on any store, while a removal of the prop itself
/// still does. <c>app(shareRecovery)</c> builds an app on a fresh key space.
/// </summary>
internal static class CacheRemovalContract
{
    public static async Task VerifyAsync(Func<bool, ServiceProvider> app, CancellationToken token)
    {
        await UnrelatedRemovalAsync(app, related: false, token);
        await UnrelatedRemovalAsync(app, related: true, token);
        await SharedRecoveryAsync(app, token);
    }

    private static async Task UnrelatedRemovalAsync(Func<bool, ServiceProvider> build, bool related, CancellationToken token)
    {
        await using var app = build(false);
        var loads = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProps Props() => new()
        {
            ["stats"] = Inertia.Prop(async () =>
            {
                var call = Interlocked.Increment(ref loads);
                if (call == 1)
                {
                    entered.TrySetResult();
                    await release.Task;
                }
                return call;
            }).Cache("removal-stats", TimeSpan.FromMinutes(5)),
        };

        var first = RenderAsync(app, Props());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        var cache = app.GetRequiredService<IInertiaCache>();
        await cache.RemovePropAsync(related ? "removal-stats" : "removal-other", token);
        await cache.RemovePropAsync("removal-another", token);
        release.SetResult();
        Assert.Equal(1, (int?)(await first)["props"]!["stats"]);
        await app.GetRequiredService<DeferredStores>().WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10), token); // the page does not wait for its write
        var stored = await app.GetRequiredService<IInertiaCacheStore>().GetAsync(new(InertiaCacheEntryKind.Prop, "removal-stats"), token);
        // A value loaded before a removal of its own key is never stored after it.
        Assert.Equal(related, stored is null);
        Assert.Equal(related ? 2 : 1, (int?)(await RenderAsync(app, Props()))["props"]!["stats"]);
        Assert.Equal(related ? 2 : 1, loads);
    }

    // Two unrelated removals during the shared fill used to fail its waiters with "produced no value".
    private static async Task SharedRecoveryAsync(Func<bool, ServiceProvider> build, CancellationToken token)
    {
        await using var app = build(true);
        var factory = app.GetRequiredService<IMeterFactory>();
        long waiters = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter.Scope, factory) && instrument.Name == "inertia.cache.waiters") l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref waiters, value));
        listener.Start();

        var loads = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        InertiaProps Props() => new()
        {
            ["stats"] = Inertia.Prop(async () =>
            {
                var call = Interlocked.Increment(ref loads);
                if (call == 1)
                {
                    entered.TrySetResult();
                    await release.Task;
                }
                return call;
            }).Cache("removal-shared", TimeSpan.FromMinutes(5)),
        };

        var owner = RenderAsync(app, Props());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        var others = Enumerable.Range(0, 3).Select(_ => RenderAsync(app, Props())).ToArray();
        var until = DateTime.UtcNow.AddSeconds(10);
        while (Interlocked.Read(ref waiters) != 3 && DateTime.UtcNow < until) await Task.Delay(10, token);
        Assert.Equal(3, Interlocked.Read(ref waiters));
        var cache = app.GetRequiredService<IInertiaCache>();
        await cache.RemovePropAsync("removal-unrelated-1", token);
        await cache.RemovePropAsync("removal-unrelated-2", token);
        release.SetResult();
        Assert.Equal(1, (int?)(await owner)["props"]!["stats"]);
        foreach (var other in others) Assert.Equal(1, (int?)(await other)["props"]!["stats"]);
        Assert.Equal(1, loads);
    }

    private static async Task<JsonObject> RenderAsync(IServiceProvider app, InertiaProps props)
    {
        await using var scope = app.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = "GET";
        context.Request.Path = "/";
        context.Request.Headers[InertiaHeaders.Inertia] = "true";
        context.Response.Body = new MemoryStream();
        await Inertia.Render("Test", props).ExecuteAsync(context);
        return JsonNode.Parse(Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()))!.AsObject();
    }
}
