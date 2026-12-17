using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.IntegrationTests;

public sealed class SsrAutoPrewarmTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Path = "/price?b=1&a=2";
    private static readonly Uri Origin = new("https://public.example:8443");

    [Fact]
    public async Task Renews_unchanged_then_changed_pages_without_traffic_using_actual_override_and_origin()
    {
        await using var host = new Host();
        await host.StartAsync([Path, Path]);
        var first = host.Clock.GetUtcNow();
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(first.AddSeconds(8), host.Status.NextAttempt);
        Assert.Equal(("https", "public.example:8443", Path, 0), Assert.Single(host.Requests));
        host.Clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(first.AddSeconds(16), host.Status.NextAttempt);
        Assert.Single(host.Store.Values);
        host.Price++;
        host.Clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(2, host.Store.Values.Count);
        Assert.Equal(3, host.Renderer.Calls);
        Assert.Equal(3, host.Scopes.Count);
        Assert.Contains("render-3", await host.VisitAsync(Path));
        Assert.Contains("render-4", await host.VisitAsync(Path, "https://other.example"));
        var due = host.Status.NextAttempt;
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.Services.GetRequiredService<IInertiaSsrPrewarmer>().WarmAsync([Path, "/price?page=3"], Token);
        Assert.Equal(5, host.Renderer.Calls);
        Assert.Equal(due, host.Status.NextAttempt);
        Assert.Equal(Path, host.Status.Path);
    }

    [Fact]
    public async Task A_shared_hit_sets_the_real_deadline_and_zero_lead_ignores_jitter()
    {
        await using var first = new Host();
        await first.StartAsync([Path]);
        Assert.Equal("stored", await first.CompletedAsync());
        await using var second = new Host(first.Store);
        second.Clock.Advance(TimeSpan.FromSeconds(4));
        await second.StartAsync([Path], c =>
        {
            c.RefreshAhead = TimeSpan.Zero;
            c.RefreshJitter = TimeSpan.MaxValue;
        });
        Assert.Equal("fresh", await second.CompletedAsync());
        Assert.Equal(first.Clock.GetUtcNow().AddSeconds(10), second.Status.NextAttempt);
        Assert.Equal(0, second.Renderer.Calls);
        second.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal("stored", await second.CompletedAsync());
        Assert.Equal(1, second.Renderer.Calls);
    }

    [Fact]
    public async Task Failed_clear_does_nothing_and_two_successful_clears_during_render_get_one_new_pass()
    {
        await using var host = new Host();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Renderer.Block = gate.Task;
        await host.StartAsync([Path], c =>
        {
            c.AutoPrewarm = false;
            c.RewarmAfterClear = true;
        });
        await host.Renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        var cache = host.Services.GetRequiredService<IInertiaCache>();
        await cache.ClearSsrAsync(Token);
        await cache.ClearSsrAsync(Token);
        gate.SetResult();
        Assert.Equal("cleared", await host.CompletedAsync());
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(1, host.Store.Writes);
        Assert.Contains("render-2", await host.VisitAsync(Path));
        Assert.Null(host.Status.NextAttempt);
        host.Store.FailClear = true;
        await Assert.ThrowsAsync<IOException>(() => cache.ClearSsrAsync(Token).AsTask());
        Assert.True(host.Status.Confirmed);
        Assert.Null(host.Status.NextAttempt);
        Assert.Equal(2, host.Renderer.Calls);
    }

    [Fact]
    public async Task Refusal_outage_and_renderer_failure_preserve_the_old_hard_deadline_then_recover()
    {
        await using var host = new Host();
        await host.StartAsync([Path]);
        Assert.Equal("stored", await host.CompletedAsync());
        var original = Assert.Single(host.Store.Values).Value;
        host.Store.Refuse = true;
        host.Advance();
        Assert.Equal("unconfirmed", await host.CompletedAsync());
        Assert.Equal(HealthStatus.Degraded, await host.HealthAsync());
        Assert.True(host.Status.Confirmed);
        Assert.InRange(host.Status.NextAttempt!.Value - host.Clock.GetUtcNow(), TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(1));
        host.Store.Unavailable = true;
        host.Advance();
        Assert.Equal("failed", await host.CompletedAsync());
        host.Store.Unavailable = false;
        host.Renderer.Fail = true;
        host.Advance();
        Assert.Equal("shell", await host.CompletedAsync());
        Assert.Same(original, Assert.Single(host.Store.Values).Value);
        Assert.True(CacheEntry.TryReadRender(original, host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), out var hit));
        Assert.True(hit.IsStale);
        host.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("shell", await host.CompletedAsync());
        Assert.False(CacheEntry.TryReadRender(original, host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), out _));
        host.Store.Refuse = false;
        host.Store.Values.Clear();
        host.Renderer.Fail = false;
        host.Advance();
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(HealthStatus.Healthy, await host.HealthAsync());
        Assert.Contains("retry", host.Events);
    }

    [Fact]
    public async Task A_stale_visitor_uses_the_previous_render_during_renewal_and_a_renderer_timeout_does_not_replace_it()
    {
        await using var host = new Host();
        await host.StartAsync([Path], c => c.RefreshAhead = TimeSpan.Zero);
        Assert.Equal("stored", await host.CompletedAsync());
        var old = Assert.Single(host.Store.Values).Value;
        host.Renderer.Block = new TaskCompletionSource().Task;
        host.Advance();
        await host.Renderer.BothStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Contains("render-1", await host.VisitAsync(Path));
        Assert.Equal(2, host.Renderer.Calls);
        host.Clock.Advance(InertiaRefreshQueue.RefreshTimeout);
        Assert.Equal("timeout", await host.CompletedAsync());
        Assert.Same(old, Assert.Single(host.Store.Values).Value);
        host.Renderer.Block = null;
        host.Advance();
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Contains("render-3", await host.VisitAsync(Path));
    }

    [Fact]
    public async Task Byte_pressure_drops_the_visit_before_renderer_dispatch()
    {
        await using var host = new Host();
        await host.StartAsync([Path], c => c.RefreshMaxPendingBytes = 1);
        Assert.Equal("dropped", await host.CompletedAsync());
        Assert.False(host.Status.Confirmed);
        Assert.NotNull(host.Status.NextAttempt);
        Assert.Equal(0, host.Renderer.Calls);
    }

    [Fact]
    public async Task A_contended_lease_does_not_invoke_the_endpoint_and_a_peer_deadline_reschedules_it()
    {
        await using var host = new Host();
        var peer = new Peer(host.Clock);
        await host.StartAsync([Path], coordinator: peer);
        Assert.Equal("contention", await host.CompletedAsync());
        host.Advance();
        Assert.Equal("fresh", await host.CompletedAsync());
        Assert.Equal(host.Clock.GetUtcNow().AddSeconds(5), host.Status.NextAttempt);
        Assert.True(host.Status.Confirmed);
        host.Advance();
        Assert.Equal("contention", await host.CompletedAsync());
        Assert.Equal("fresh", host.Status.LastResult);
        Assert.Equal(HealthStatus.Healthy, await host.HealthAsync());
        Assert.Empty(host.Requests);
        Assert.Equal(0, host.Renderer.Calls);
    }

    [Fact]
    public async Task An_endpoint_ignoring_cancellation_releases_its_scheduler_slot_at_the_deadline()
    {
        await using var host = new Host();
        try
        {
            await host.StartAsync(["/stuck", Path], c => c.PrewarmConcurrency = 1);
            await host.TimedOut.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            host.Clock.Advance(InertiaRefreshQueue.RefreshTimeout);
            Assert.Equal("timeout", await host.CompletedAsync());
            Assert.Equal("stored", await host.CompletedAsync());
        }
        finally { host.Release.TrySetResult(); }
    }

    [Fact]
    public async Task Skips_are_distinct_and_a_timed_out_endpoint_does_not_block_other_targets()
    {
        await using var host = new Host();
        await host.StartAsync(["/redirect", "/disabled", "/plain", "/timeout", Path]);
        await host.TimedOut.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        var results = new List<string>();
        for (var i = 0; i < 4; i++) results.Add(await host.CompletedAsync());
        Assert.Equal(["disabled", "non-ssr", "redirect", "stored"], results.Order());
        Assert.Equal(HealthStatus.Unhealthy, await host.HealthAsync());
        host.Clock.Advance(InertiaRefreshQueue.RefreshTimeout);
        var pair = new[] { await host.CompletedAsync(), await host.CompletedAsync() };
        Assert.Contains("timeout", pair);
        Assert.Contains("stored", pair);
        Assert.Equal(2, host.Renderer.Calls);
    }

    [Fact]
    public async Task Same_path_on_two_mounts_uses_their_own_origins_and_one_host_limit()
    {
        await using var host = new Host();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Renderer.Block = release.Task;
        await host.StartAsync([Path], c => c.PrewarmConcurrency = 1, named: true);
        await host.Renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Single(host.Requests);
        release.SetResult();
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(2, host.Store.Values.Count);
        var targets = host.Diagnostics.GetStatus();
        Assert.Equal(2, targets.Count);
        Assert.Equal("named.example", Assert.Single(targets, t => t.Mount == "named").Origin.Host);
        Assert.Equal(Origin, Assert.Single(targets, t => t.Mount == "").Origin);
        host.Clock.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal("stored", await host.CompletedAsync());
        Assert.Equal(4, host.Renderer.Calls);
    }

    [Fact]
    public async Task Hundreds_of_targets_share_a_host_limit_and_shutdown_cancels_active_visits()
    {
        await using var host = new Host();
        host.Renderer.Block = new TaskCompletionSource().Task;
        await host.StartAsync(Enumerable.Range(0, 300).Select(i => "/price?id=" + i).ToArray());
        await host.Renderer.BothStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal(2, host.Requests.Count);
        Assert.Equal(2, host.Active);
        Assert.Equal(300, host.Diagnostics.GetStatus().Count);
        await host.App.StopAsync(Token);
        Assert.Equal(2, host.Renderer.Calls);
        Assert.Equal(0, host.Store.Writes);
        Assert.Equal("cancelled", await host.CompletedAsync());
        Assert.Equal("cancelled", await host.CompletedAsync());
        Assert.Equal(0, host.Active);
        Assert.Equal(2, host.Durations.Count);
        Assert.Equal(2, host.Lags.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_scheduler_for_disabled_or_empty_configuration(bool disabled)
    {
        await using var host = new Host();
        await host.StartAsync(disabled ? [Path] : [], disabled: disabled);
        host.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Empty(host.Diagnostics.GetStatus());
        Assert.Empty(host.Events);
        Assert.Empty(host.Requests);
    }

    [Fact]
    public void Seeded_lead_jitter_and_retries_are_bounded()
    {
        var cache = new SsrCacheOptions { RefreshAhead = TimeSpan.FromSeconds(30), RefreshJitter = TimeSpan.FromSeconds(5) };
        var now = DateTimeOffset.UnixEpoch;
        var random = new Random(231);
        var deadlines = Enumerable.Range(0, 200).Select(_ => SsrPrewarmScheduler.Deadline(now, 600000, TimeSpan.FromMinutes(10), cache, random)).ToArray();
        Assert.All(deadlines, due => Assert.InRange(due, now.AddSeconds(565), now.AddSeconds(570)));
        Assert.True(deadlines.Max() - deadlines.Min() > TimeSpan.FromSeconds(4));
        Assert.Equal(now.AddSeconds(1), SsrPrewarmScheduler.Deadline(now, 2000, TimeSpan.FromSeconds(2), cache, random));
        Assert.InRange(SsrPrewarmScheduler.RetryDelay(1000, random), TimeSpan.FromSeconds(48), TimeSpan.FromSeconds(60));
        var options = new InertiaOptions();
        options.Ssr.Cache.RefreshAhead = options.Ssr.Cache.RefreshJitter = TimeSpan.FromSeconds(-1);
        options.Ssr.Cache.PrewarmConcurrency = 0;
        options.Ssr.Cache.PrewarmOrigin = new Uri("https://user:secret@public.example/path");
        Assert.Equal(4, new InertiaOptionsValidator().Validate("", options).Failures!.Count());
    }

    private sealed class Host(Store? store = null) : IAsyncDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
        private readonly MeterListener _listener = new();
        private readonly Channel<string> _results = Channel.CreateUnbounded<string>();
        internal readonly ConcurrentQueue<string> Events = new();
        internal readonly ConcurrentQueue<double> Durations = new();
        internal readonly ConcurrentQueue<double> Lags = new();
        internal long Active;
        internal readonly ConcurrentQueue<(string, string, string, int)> Requests = new();
        internal readonly ConcurrentDictionary<Guid, bool> Scopes = new();
        internal readonly TaskCompletionSource TimedOut = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Store Store = store ?? new();
        internal readonly Renderer Renderer = new();
        internal readonly FakeTimeProvider Clock = new();
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Price = 1;
        internal WebApplication App { get; private set; } = null!;
        internal IServiceProvider Services => App.Services;
        internal IInertiaSsrPrewarmDiagnostics Diagnostics => Services.GetRequiredService<IInertiaSsrPrewarmDiagnostics>();
        internal SsrPrewarmStatus Status => Assert.Single(Diagnostics.GetStatus());
        internal void Advance() => Clock.Advance(Status.NextAttempt!.Value - Clock.GetUtcNow());

        internal async Task<HealthStatus> HealthAsync() => (await Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(Token)).Status;

        internal Task<string> CompletedAsync() => _results.Reader.ReadAsync(Token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token);

        internal async Task<string> VisitAsync(string path, string? origin = null)
        {
            using var client = App.GetTestClient();
            client.DefaultRequestHeaders.Add("X-Inertia-Prewarm", "1");
            return await client.GetStringAsync(new Uri(origin is null ? Origin : new Uri(origin), path), Token);
        }

        internal async Task StartAsync(string[] paths, Action<SsrCacheOptions>? configure = null, bool disabled = false,
            ISsrPrewarmCoordinator? coordinator = null, bool named = false)
        {
            await File.WriteAllTextAsync(System.IO.Path.Join(_root.FullName, "app.html"), "<html>@inertia</html>", Token);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = _root.FullName });
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<TimeProvider>(Clock);
            if (coordinator is not null) builder.Services.AddSingleton(coordinator);
            builder.Services.AddScoped(_ => new Scope());
            builder.Services.AddInertia(o =>
            {
                o.Version = "1";
                o.Ssr.Mode = disabled ? SsrMode.Disabled : SsrMode.Preferred;
                o.Ssr.Timeout = TimeSpan.FromMinutes(1);
                var c = o.Ssr.Cache;
                c.AutoPrewarm = true;
                c.PrewarmOrigin = Origin;
                c.Duration = TimeSpan.FromHours(1);
                c.RefreshAhead = TimeSpan.FromSeconds(2);
                foreach (var path in paths) c.PrewarmPaths.Add(path);
                configure?.Invoke(c);
            });
            builder.Services.AddHealthChecks().AddCheck<InertiaSsrPrewarmHealthCheck>("warm");
            if (named)
            {
                builder.Services.AddInertia("named", o =>
                {
                    o.Version = "1";
                    o.Ssr.Mode = SsrMode.Preferred;
                    o.Ssr.Timeout = TimeSpan.FromMinutes(1);
                    o.Ssr.Cache.AutoPrewarm = true;
                    o.Ssr.Cache.PrewarmPaths.Add(Path);
                    o.Ssr.Cache.PrewarmOrigin = new Uri("https://named.example");
                    o.Ssr.Cache.RefreshAhead = TimeSpan.FromSeconds(2);
                });
            }
            builder.Services.AddSingleton<IInertiaCacheStore>(Store);
            builder.Services.AddHttpClient(InertiaSsr.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Renderer);
            App = builder.Build();
            var factory = Services.GetRequiredService<IMeterFactory>();
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, factory) && instrument.Name.StartsWith("inertia.ssr.prewarm.", StringComparison.Ordinal))
                    listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
            {
                if (instrument.Name == "inertia.ssr.prewarm.duration") Durations.Enqueue(value);
                if (instrument.Name == "inertia.ssr.prewarm.lag") Lags.Enqueue(value);
            });
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                if (instrument.Name == "inertia.ssr.prewarm.active")
                {
                    Interlocked.Add(ref Active, value);
                    return;
                }
                var result = (string)tags[0].Value!;
                Events.Enqueue(result);
                if (result is not ("attempt" or "retry")) _results.Writer.TryWrite(result);
            });
            _listener.Start();
            InertiaResult PricePage(HttpContext http, Scope scope)
            {
                var request = http.Request;
                Requests.Enqueue((request.Scheme, request.Host.Value!, request.Path + request.QueryString, request.Cookies.Count));
                Scopes.TryAdd(scope.Id, true);
                return Render("Price", new InertiaProps { ["price"] = Price }).WithSsrCache(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
            }
            if (named)
            {
                App.MapWhen(http => http.Request.Host.Host == "named.example", branch =>
                {
                    branch.UseInertia("named");
                    branch.Run(http => PricePage(http, http.RequestServices.GetRequiredService<Scope>()).ExecuteAsync(http));
                });
            }
            App.UseInertia();
            App.MapGet("/price", PricePage);
            App.MapGet("/redirect", () => Results.Redirect("/price"));
            App.MapGet("/disabled", () => Render("Disabled").WithSsrCache(TimeSpan.Zero));
            App.MapGet("/plain", () => "plain");
            App.MapGet("/stuck", async () =>
            {
                TimedOut.TrySetResult();
                await Release.Task;
            });
            App.MapGet("/timeout", async (CancellationToken cancellationToken) =>
            {
                TimedOut.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            });
            await App.StartAsync(Token);
        }

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            _listener.Dispose();
            Renderer.Dispose();
            _root.Delete(true);
        }
    }

    internal sealed class Scope
    {
        internal Guid Id { get; } = Guid.NewGuid();
    }

    private sealed class Peer(TimeProvider clock) : ISsrPrewarmCoordinator, ISsrPrewarmLease
    {
        private int _calls;
        public DateTimeOffset? NextAttempt => clock.GetUtcNow().AddSeconds(5);
        public ValueTask<ISsrPrewarmLease?> AcquireAsync(string mount, Uri origin, string path, CancellationToken token) =>
            new(++_calls % 2 == 1 ? null : this);
        public ValueTask<bool> PublishAsync(InertiaCacheKey key, byte[] entry, TimeSpan expiration, CancellationToken token) => throw new NotSupportedException();
        public ValueTask CompleteAsync(DateTimeOffset nextAttempt, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => default;
    }

    private sealed class Renderer : HttpMessageHandler
    {
        internal int Calls;
        internal bool Fail;
        internal Task? Block;
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource BothStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            if (count == 2) BothStarted.TrySetResult();
            if (Block is { } block) await block.WaitAsync(cancellationToken);
            return new HttpResponseMessage(Fail ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"head":[],"body":"render-{{count}}"}"""),
            };
        }
    }

    private sealed class Store : IInertiaCacheStore
    {
        internal readonly ConcurrentDictionary<InertiaCacheKey, byte[]> Values = new();
        internal bool Unavailable, Refuse, FailClear;
        internal int Writes;
        public ValueTask<byte[]?> GetAsync(InertiaCacheKey key, CancellationToken cancellationToken) =>
            Unavailable ? throw new IOException() : new(Values.GetValueOrDefault(key));
        public ValueTask SetAsync(InertiaCacheKey key, byte[] value, InertiaCacheEntryOptions options, CancellationToken cancellationToken)
        {
            if (!Refuse)
            {
                Values[key] = value;
                Interlocked.Increment(ref Writes);
            }
            return default;
        }
        public ValueTask RemoveAsync(InertiaCacheKey key, CancellationToken cancellationToken)
        {
            Values.TryRemove(key, out _);
            return default;
        }
        public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken)
        {
            if (FailClear) throw new IOException();
            Values.Clear();
            return default;
        }
    }
}
