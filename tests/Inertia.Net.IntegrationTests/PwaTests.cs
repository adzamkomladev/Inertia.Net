using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Inertia.Net.Pwa;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;

namespace Inertia.Net.IntegrationTests;

public sealed class PwaTests
{
    [Theory]
    [InlineData(1024, null)]
    [InlineData(1025, null)]
    [InlineData(2048, 24)]
    [InlineData(32767, null)]
    [InlineData(32768, 32768)]
    [InlineData(32769, 0)]
    [InlineData(32769, null)]
    public async Task Body_reader_bounds_fragmented_input_and_owns_the_result(int bytes, int? declared)
    {
        var request = new DefaultHttpContext().Request;
        var text = new string('x', bytes - 2);
        request.Body = new Fragments(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(text)));
        request.ContentLength = declared;
        var body = await InertiaPwaExtensions.BodyAsync(request, Token);
        Assert.Equal(bytes > 32768 ? null : text, body?.GetString());
        Assert.Equal(bytes, request.Body.Position);
    }

    private sealed class Fragments(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(233, buffer.Length)], cancellationToken);
    }

    [Fact]
    public async Task Body_reader_preserves_cancellation_and_json_errors()
    {
        var request = new DefaultHttpContext().Request;
        request.Body = new MemoryStream(new byte[4096]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InertiaPwaExtensions.BodyAsync(request, new CancellationToken(true)));
        await Assert.ThrowsAsync<JsonException>(() => InertiaPwaExtensions.BodyAsync(request, Token));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication Host(Action<InertiaPwaOptions> setup, Store? store = null, Action<IServiceCollection>? limits = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        if (store != null)
        {
            builder.Services.AddSingleton<IPushSubscriptionStore>(store);
            builder.Services.AddSingleton<IOfflineStore>(store);
            builder.Services.AddSingleton<IOfflineCommandStore>(store);
        }
        builder.Services.AddInertiaPwa(setup);
        limits?.Invoke(builder.Services);
        var app = builder.Build();
        app.UsePathBase("/field");
        app.UseRouting();
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers["User"].ToString() is { Length: > 0 } user)
                http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, user)], "test"));
            await next();
        });
        app.MapInertiaPwa();
        return app;
    }

    [Fact]
    public async Task Manifest_only_respects_mount_without_private_services()
    {
        await using var app = Host(o => o.Name = "Public");
        await app.StartAsync(Token);
        var client = app.GetTestClient();
        using var manifest = await client.GetAsync("/field/manifest.webmanifest", Token);
        Assert.Equal("application/manifest+json", manifest.Content.Headers.ContentType?.MediaType);
        var json = await manifest.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("/field/", json.GetProperty("start_url").GetString());
        Assert.Equal("/field/icons/192.png", json.GetProperty("icons")[0].GetProperty("src").GetString());
        Assert.Null(app.Services.GetService<IInboxPushSender>());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/session", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/subscriptions", Token)).StatusCode);
    }

    [Fact]
    public async Task Public_offline_assets_do_not_require_private_stores_or_push()
    {
        await using var app = Host(o => o.EnableOffline());
        await app.StartAsync(Token);
        var client = app.GetTestClient();
        using var missing = await client.GetAsync("/field/sw.js", Token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(missing.Headers.CacheControl?.NoCache);
        Assert.Null(app.Services.GetService<IInboxPushSender>());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/session", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/views/notes/42", Token)).StatusCode);
    }

    [Fact]
    public void Missing_prerequisites_fail_during_registration()
    {
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInertiaPwa(o => o.EnableBackgroundSync()));
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInertiaPwa(o => o.EnableOffline("test")));
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInertiaPwa(o =>
        {
            o.Partition = _ => "test";
            o.EnablePushNotifications(_ => { });
        }));
    }

    [Fact]
    public async Task Offline_endpoints_require_fresh_session_csrf_schema_and_strong_revision()
    {
        var store = new Store();
        await using var app = Host(o =>
        {
            o.Partition = h => h.User.Identity?.Name;
            o.EnableOffline("notes");
            o.EnableBackgroundSync();
        }, store);
        await app.StartAsync(Token);
        var client = app.GetTestClient();
        const string Path = "/field/pwa/views/notes/42";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path, Token)).StatusCode);
        client.DefaultRequestHeaders.Add("User", "owner");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path, Token)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Pwa-Partition", "owner");
        using var record = await client.GetAsync(Path, Token);
        Assert.True(record.Headers.CacheControl?.NoStore);
        Assert.Equal("\"1\"", record.Headers.ETag?.Tag);
        client.DefaultRequestHeaders.IfNoneMatch.Add(new("\"1\"", isWeak: true));
        using var unchanged = await client.GetAsync(Path, Token);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(record.Headers.ETag, unchanged.Headers.ETag);
        Assert.True(unchanged.Headers.CacheControl?.NoStore);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync(Token));
        client.DefaultRequestHeaders.IfNoneMatch.Clear();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/views/admin/42", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/field/pwa/subscriptions", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync(Path, null, Token)).StatusCode);
        Task<HttpResponseMessage> Put(int schema) => client.PutAsJsonAsync(Path, new { schema, data = new { text = "sample" } }, Token);
        Assert.Equal(419, (int)(await Put(1)).StatusCode);
        await AuthorizeAsync(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(1)).StatusCode);
        var id = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Add("X-Operation-Id", id);
        client.DefaultRequestHeaders.IfMatch.Add(new("\"1\"", true));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(1)).StatusCode);
        client.DefaultRequestHeaders.IfMatch.Clear();
        client.DefaultRequestHeaders.IfMatch.Add(new("\"1\""));
        using var large = await client.PutAsJsonAsync(Path, new { schema = 1, data = new { text = new string('x', 32768) } }, Token);
        Assert.Equal(413, (int)large.StatusCode);
        foreach (var size in new[] { 1024, 32768, 32769 })
        {
            using var content = new StringContent("{}".PadRight(size), System.Text.Encoding.UTF8, "application/json");
            using var result = await client.PutAsync(Path, content, Token);
            Assert.Equal(size > 32768 ? 413 : 422, (int)result.StatusCode);
        }
        using var incomplete = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(Path, incomplete, Token)).StatusCode);
        Assert.Equal(422, (int)(await Put(2)).StatusCode);
        using var ok = await Put(1);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(id, ok.Headers.GetValues("X-Operation-Id").Single());
        Assert.Equal(1, store.Writes);
        client.DefaultRequestHeaders.Add("X-Inertia", "true");
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(1)).StatusCode);
        Assert.Equal(1, store.Writes);
    }

    [Theory]
    [InlineData(true, true, 200)]
    [InlineData(false, true, 204)]
    [InlineData(true, false, 204)]
    public async Task Sync_projection_is_negotiated_and_read_from_the_authorized_store(bool enabled, bool prefer, int expected)
    {
        var store = new Store();
        await using var app = Host(o =>
        {
            o.Partition = h => h.User.Identity?.Name;
            o.EnableOffline("notes");
            o.EnableBackgroundSync();
            o.ReturnSyncSnapshot = enabled;
        }, store);
        await app.StartAsync(Token);
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("User", "owner");
        client.DefaultRequestHeaders.Add("X-Pwa-Partition", "owner");
        await AuthorizeAsync(client);
        var id = Guid.NewGuid().ToString();
        client.DefaultRequestHeaders.Add("X-Operation-Id", id);
        client.DefaultRequestHeaders.IfMatch.Add(new("\"1\""));
        if (prefer) client.DefaultRequestHeaders.Add("Prefer", "return=representation");
        using var result = await client.PutAsJsonAsync("/field/pwa/views/notes/42",
            new { schema = 1, data = new { text = "draft" } }, Token);
        Assert.Equal(expected, (int)result.StatusCode);
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Null(result.Headers.ETag);
        Assert.Equal(id, result.Headers.GetValues("X-Operation-Id").Single());
        if (expected == 204) return;
        var snapshot = await result.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal(1, snapshot.GetProperty("schema").GetInt32());
        Assert.Equal("\"1\"", snapshot.GetProperty("revision").GetString());
        Assert.Equal("42", snapshot.GetProperty("data").GetProperty("text").GetString());
    }

    private static async Task AuthorizeAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/field/pwa/session", Token);
        var session = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        client.DefaultRequestHeaders.Add("Cookie", response.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        client.DefaultRequestHeaders.Add(session.GetProperty("header").GetString()!, session.GetProperty("token").GetString());
    }

    private static PushOptions Keys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(true);
        return new()
        {
            PublicKey = Base64Url.EncodeToString([4, .. point.Q.X!, .. point.Q.Y!]),
            PrivateKey = Base64Url.EncodeToString(point.D!), Subject = "mailto:test@example.invalid"
        };
    }

    private static PushDevice Device() => new("https://fcm.googleapis.com/fcm/send/test", Keys().PublicKey!,
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), "1");

    [Fact]
    public async Task Push_only_enrollment_is_owner_bound_and_late_deletion_does_not_remove_a_replacement()
    {
        var keys = Keys();
        var store = new Store();
        await using var app = Host(o =>
        {
            o.Partition = h => h.User.Identity?.Name;
            o.EnablePushNotifications(p => { p.PublicKey = keys.PublicKey; p.PrivateKey = keys.PrivateKey; p.Subject = keys.Subject; });
        }, store);
        await app.StartAsync(Token);
        var client = app.GetTestClient();
        var path = "/field/pwa/subscriptions/" + Guid.NewGuid();
        var device = Device();
        client.DefaultRequestHeaders.Add("User", "owner");
        client.DefaultRequestHeaders.Add("X-Pwa-Partition", "owner");
        Assert.Equal(419, (int)(await client.PutAsJsonAsync(path, device, Token)).StatusCode);
        await AuthorizeAsync(client);
        Assert.Equal(422, (int)(await client.PutAsJsonAsync(path, device with { Auth = "" }, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(path, device, Token)).StatusCode);
        var first = store.Current!;
        using var lookup = await client.GetAsync(path, Token);
        Assert.Equal($"\"{first.Registration}\"", lookup.Headers.ETag?.Tag);
        var status = await lookup.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.False(status.GetProperty("canRefresh").GetBoolean());
        Assert.False(string.IsNullOrEmpty(status.GetProperty("fingerprint").GetString()));
        client.DefaultRequestHeaders.IfMatch.Add(lookup.Headers.ETag!);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await client.PutAsJsonAsync(path + "/refresh", device with { Enabled = false }, Token)).StatusCode);
        Assert.Equal(first, store.Current);
        client.DefaultRequestHeaders.IfMatch.Clear();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(path, device, Token)).StatusCode);
        Assert.Equal(first, store.Current);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(path, device with { Enabled = false }, Token)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Registration-Id", first.Registration.ToString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path, Token)).StatusCode);
        Assert.False(store.Current!.Device.Enabled);
        var other = app.GetTestClient();
        other.DefaultRequestHeaders.Add("User", "other");
        other.DefaultRequestHeaders.Add("X-Pwa-Partition", "other");
        await AuthorizeAsync(other);
        Assert.Equal(HttpStatusCode.Conflict, (await other.PutAsJsonAsync(path, device, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/field/pwa/subscriptions", Token)).StatusCode);
        Assert.Null(store.Current);
    }

    [Fact]
    public async Task SharedBudget_store_failure_prevents_writes_and_local_limits_bound_repeated_attempts()
    {
        var store = new Store();
        await using var app = Host(o =>
        {
            o.Partition = _ => "owner";
            o.EnableOffline("notes");
            o.EnableBackgroundSync();
            o.MaxSyncWritesPerPartitionPerMinute = 1;
        }, store, services => services.AddInertiaPwaSqliteLimits(_ => throw new IOException("Database offline")));
        await app.StartAsync(Token);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("User", "owner");
        client.DefaultRequestHeaders.Add("X-Pwa-Partition", "owner");
        client.DefaultRequestHeaders.Add("X-Operation-Id", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.IfMatch.Add(new("\"1\""));
        await AuthorizeAsync(client);
        const string View = "/field/pwa/views/notes/42";
        Task<HttpResponseMessage> Put() => client.PutAsJsonAsync(View, new { schema = 1, data = new { } }, Token);
        await Assert.ThrowsAsync<IOException>(Put);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Put()).StatusCode);
        Assert.Equal(0, store.Writes);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(View, Token)).StatusCode);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task Write_limits_are_independent_per_partition_and_do_not_block_reads_or_revocation(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var store = new Store();
        var keys = Keys();
        WebApplication Start() => Host(o =>
        {
            o.Partition = h => h.User.Identity?.Name;
            o.EnableOffline("notes");
            o.EnableBackgroundSync();
            o.MaxSyncWritesPerPartitionPerMinute = 1;
            o.EnablePushNotifications(p =>
            {
                p.PublicKey = keys.PublicKey;
                p.PrivateKey = keys.PrivateKey;
                p.Subject = keys.Subject;
                p.MaxEnrollmentWritesPerPartitionPerMinute = 3;
                p.MaxNewInstallationsPerPartitionPerDay = 1;
            });
        }, store, kind == "local" ? null : backend.Register);
        await using var app = Start();
        await using var replica = kind == "local" ? null : Start();
        await app.StartAsync(Token);
        if (replica != null) await replica.StartAsync(Token);
        async Task<HttpClient> Client(WebApplication host, string owner)
        {
            var client = host.GetTestClient();
            client.DefaultRequestHeaders.Add("User", owner);
            client.DefaultRequestHeaders.Add("X-Pwa-Partition", owner);
            client.DefaultRequestHeaders.Add("X-Operation-Id", Guid.NewGuid().ToString());
            client.DefaultRequestHeaders.IfMatch.Add(new("\"1\""));
            await AuthorizeAsync(client);
            return client;
        }
        using var owner = await Client(app, "owner");
        using var second = await Client(replica ?? app, "owner");
        using var other = await Client(replica ?? app, "other");
        const string View = "/field/pwa/views/notes/42";
        var command = new { schema = 1, data = new { text = "sample" } };
        // Race the last write through two independent HTTP pipelines. Either worker can win.
        var results = await Task.WhenAll(owner.PutAsJsonAsync(View, command, Token), second.PutAsJsonAsync(View, command, Token));
        using var accepted = Assert.Single(results, r => r.StatusCode == HttpStatusCode.NoContent);
        using var blocked = Assert.Single(results, r => r.StatusCode == HttpStatusCode.TooManyRequests);
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, kind == "local" ? 60 : 1, 60);
        Assert.Equal("sync-partition", Assert.Single(blocked.Headers.GetValues("X-Pwa-Limit")));
        Assert.True(blocked.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(View, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.PutAsJsonAsync(View, command, Token)).StatusCode);
        Assert.Equal(2, store.Writes);

        owner.DefaultRequestHeaders.IfMatch.Clear();
        second.DefaultRequestHeaders.IfMatch.Clear();
        other.DefaultRequestHeaders.IfMatch.Clear();
        const string Devices = "/field/pwa/subscriptions";
        var path = Devices + "/" + Guid.NewGuid();
        var device = Device();
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync(path, device, Token)).StatusCode);
        using var extra = await second.PutAsJsonAsync(Devices + "/" + Guid.NewGuid(), Device(), Token);
        Assert.Equal(HttpStatusCode.TooManyRequests, extra.StatusCode);
        Assert.InRange(extra.Headers.RetryAfter!.Delta!.Value.TotalSeconds, kind == "local" ? 86400 : 1, 86400);
        Assert.False(extra.Headers.Contains("X-Pwa-Limit"));
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync(path, device with { Enabled = false }, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await second.PutAsJsonAsync(path, device, Token)).StatusCode);
        Assert.False(store.Current!.Device.Enabled);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(path, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(Devices, Token)).StatusCode);
        Assert.Null(store.Current);
        Assert.Equal(HttpStatusCode.OK, (await other.PutAsJsonAsync(path, device, Token)).StatusCode);
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com.attacker.invalid/a")]
    [InlineData("https://name@fcm.googleapis.com/a")]
    [InlineData("https://127.0.0.1/a")]
    [InlineData("https://fcm.googleapis.com:777/a")]
    [InlineData("http://updates.push.services.mozilla.com/a")]
    public void Provider_validation_rejects_untrusted_endpoints(string url)
    {
        Assert.False(InboxSender.ValidDevice(Device() with { Endpoint = url }, Keys()));
        Assert.False(PushTransport.IsPublic(IPAddress.Loopback));
        Assert.False(PushTransport.IsPublic(IPAddress.Parse("::ffff:10.1.1.1")));
    }

    private static ServiceProvider PushHost(IPushSubscriptionStore store, HttpMessageHandler provider,
        Action<PushOptions>? configure = null, TimeProvider? clock = null, IPushDailyBudget? shared = null,
        Action<IServiceCollection>? limits = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(store);
        limits?.Invoke(services);
        if (clock != null) services.AddSingleton(clock);
        if (shared != null) services.AddScoped<IPushDailyBudget>(_ => shared);
        services.AddInertiaPwa(o =>
        {
            o.Partition = h => h.User.Identity?.Name;
            o.EnablePushNotifications(p =>
            {
                var keys = Keys();
                p.PublicKey = keys.PublicKey;
                p.PrivateKey = keys.PrivateKey;
                p.Subject = keys.Subject;
                configure?.Invoke(p);
            });
        });
        services.AddSingleton(_ => new PushTransport(provider));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task<PushResult> SendAsync(ServiceProvider host, PushBinding binding, Guid id, DateTimeOffset expires)
    {
        await using var job = host.CreateAsyncScope();
        return await job.ServiceProvider.GetRequiredService<IInboxPushSender>().SendAsync(binding, id, 1, expires, Token);
    }

    [Fact]
    public void Invalid_spending_limits_fail_registration()
    {
        Action<PushOptions>[] invalid =
        [
            p => p.MaxAttemptsPerDay = 0,
            p => p.MaxAttemptsPerDelivery = -1,
            p => p.MaxDevicesPerEvent = 0,
            p => p.MaxEventsPerPartitionPerMinute = 0,
            p => p.MaxConcurrentSends = 0,
            p => p.MaxQueuedSends = -1,
            p => p.MaxDeliveryLifetime = TimeSpan.FromMilliseconds(999),
            p => p.MaxDeliveryLifetime = TimeSpan.FromDays(2),
            p => p.MaxEnrollmentWritesPerPartitionPerMinute = 0,
            p => p.MaxNewInstallationsPerPartitionPerDay = 0
        ];
        foreach (var configure in invalid)
            Assert.Throws<ArgumentOutOfRangeException>(() => PushHost(new Store(), new Provider(201), configure));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServiceCollection().AddInertiaPwa(o =>
        {
            o.Partition = _ => "owner";
            o.EnableOffline("notes");
            o.EnableBackgroundSync();
            o.MaxSyncWritesPerPartitionPerMinute = 0;
        }));
    }

    [Fact]
    public async Task Concurrent_jobs_never_overspend_the_last_daily_reservation()
    {
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var provider = new Provider(201);
        var clock = new FakeTimeProvider();
        await using var host = PushHost(new Store { Current = binding }, provider, p => p.MaxAttemptsPerDay = 7, clock);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var jobs = Enumerable.Range(0, 40).Select(async _ =>
        {
            await start.Task;
            return await SendAsync(host, binding, Guid.NewGuid(), clock.GetUtcNow().AddMinutes(3));
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(jobs);
        Assert.Equal(7, results.Count(r => r.Status == 201));
        Assert.Equal(33, results.Count(r => r.Limit == PushLimit.DailyAttempts));
        Assert.Equal(7, provider.Attempts);
    }

    [Fact]
    public async Task A_custom_queue_cannot_retry_a_delivery_more_than_five_times_across_scopes()
    {
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var provider = new Provider(503);
        await using var host = PushHost(store, provider);
        var id = Guid.NewGuid();
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);
        for (var i = 0; i < 5; i++)
            Assert.Equal(503, (await SendAsync(host, binding, id, expires)).Status);
        var blocked = await SendAsync(host, binding, id, expires);
        Assert.Equal(429, blocked.Status);
        Assert.Equal(PushLimit.DeliveryAttempts, blocked.Limit);
        Assert.False(blocked.Transient);
        Assert.Equal(5, provider.Attempts);
    }

    [Fact]
    public async Task Daily_reservations_count_provider_failures_across_partitions_and_reset_at_utc_midnight()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 23, 59, 30, TimeSpan.Zero));
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var provider = new Provider(503);
        await using var host = PushHost(store, provider, p => p.MaxAttemptsPerDay = 2, clock);
        var expires = clock.GetUtcNow().AddMinutes(2);
        var id = Guid.NewGuid();
        Assert.Equal(403, (await SendAsync(host, binding with { Registration = Guid.NewGuid() }, id, expires)).Status);
        Assert.Equal(400, (await SendAsync(host, binding, Guid.Empty, expires)).Status);
        Assert.Equal(408, (await SendAsync(host, binding, id, clock.GetUtcNow())).Status);
        Assert.Equal(503, (await SendAsync(host, binding, id, expires)).Status);
        Assert.Equal(503, (await SendAsync(host, binding, id, expires)).Status);
        store.Current = binding with { Partition = "other", Installation = Guid.NewGuid() };
        var lookups = store.Lookups;
        var blocked = await SendAsync(host, store.Current, Guid.NewGuid(), expires);
        Assert.Equal(429, blocked.Status);
        Assert.Equal(PushLimit.DailyAttempts, blocked.Limit);
        Assert.Equal(TimeSpan.FromSeconds(30), blocked.RetryAfter);
        Assert.True(blocked.Transient);
        Assert.Equal(lookups, store.Lookups);
        Assert.Equal(2, provider.Attempts);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(503, (await SendAsync(host, store.Current, Guid.NewGuid(), expires)).Status);
        Assert.Equal(3, provider.Attempts);
    }

    [Fact]
    public async Task Midnight_does_not_restart_the_event_window_device_count_or_retry_allowance()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 23, 59, 30, TimeSpan.Zero));
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var provider = new Provider(201);
        await using var host = PushHost(store, provider, p =>
        {
            p.MaxAttemptsPerDelivery = 2;
            p.MaxDevicesPerEvent = 2;
            p.MaxEventsPerPartitionPerMinute = 1;
        }, clock);
        var expires = clock.GetUtcNow().AddMinutes(5);
        var id = Guid.NewGuid();
        Assert.Equal(201, (await SendAsync(host, binding, id, expires)).Status);
        clock.Advance(TimeSpan.FromSeconds(30));
        store.Current = binding with { Registration = Guid.NewGuid() };
        Assert.Equal(201, (await SendAsync(host, store.Current, id, expires)).Status);
        Assert.Equal(PushLimit.DeliveryAttempts, (await SendAsync(host, store.Current, id, expires)).Limit);
        store.Current = binding with { Installation = Guid.NewGuid() };
        Assert.Equal(201, (await SendAsync(host, store.Current, id, expires)).Status);
        store.Current = binding with { Installation = Guid.NewGuid() };
        Assert.Equal(PushLimit.DevicesPerEvent, (await SendAsync(host, store.Current, id, expires)).Limit);
        var blocked = await SendAsync(host, store.Current, Guid.NewGuid(), expires);
        Assert.Equal(PushLimit.EventRate, blocked.Limit);
        Assert.Equal(TimeSpan.FromSeconds(30), blocked.RetryAfter);
        store.Current = binding with { Partition = "other" };
        Assert.Equal(201, (await SendAsync(host, store.Current, Guid.NewGuid(), expires)).Status);
        store.Current = binding;
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(201, (await SendAsync(host, binding, Guid.NewGuid(), expires)).Status);
        Assert.Equal(5, provider.Attempts);
    }

    [Fact]
    public async Task A_queue_cannot_extend_the_default_five_minute_lifetime_or_the_original_expiry()
    {
        var clock = new FakeTimeProvider();
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var provider = new Provider(201);
        await using var host = PushHost(new Store { Current = binding }, provider, clock: clock);
        var later = clock.GetUtcNow().AddDays(1);
        var id = Guid.NewGuid();
        Assert.Equal(201, (await SendAsync(host, binding, id, later)).Status);
        Assert.Equal("300", provider.Ttl);
        var shortId = Guid.NewGuid();
        Assert.Equal(201, (await SendAsync(host, binding, shortId, clock.GetUtcNow().AddSeconds(10))).Status);
        Assert.Equal("10", provider.Ttl);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(PushLimit.Expired, (await SendAsync(host, binding, shortId, later)).Limit);
        clock.Advance(TimeSpan.FromSeconds(290));
        var expired = await SendAsync(host, binding, id, later);
        Assert.Equal(408, expired.Status);
        Assert.False(expired.Transient);
        Assert.Equal(2, provider.Attempts);
    }

    [Fact]
    public async Task A_bounded_sender_releases_cancelled_waiters_and_rechecks_queued_bindings()
    {
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var provider = new PausedProvider();
        await using var host = PushHost(store, provider, p =>
        {
            p.MaxAttemptsPerDay = 2;
            p.MaxConcurrentSends = 1;
            p.MaxQueuedSends = 1;
        });
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);
        var first = SendAsync(host, binding, Guid.NewGuid(), expires);
        await provider.Started.Task.WaitAsync(Token);
        await using var scope = host.CreateAsyncScope();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var waiting = scope.ServiceProvider.GetRequiredService<IInboxPushSender>()
            .SendAsync(binding, Guid.NewGuid(), 1, expires, cancel.Token);
        var blocked = await SendAsync(host, binding, Guid.NewGuid(), expires);
        Assert.Equal(PushLimit.QueueCapacity, blocked.Limit);
        Assert.True(blocked.Transient);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var queued = SendAsync(host, binding, Guid.NewGuid(), expires);
        store.Current = null;
        provider.Resume.SetResult();
        Assert.Equal(201, (await first).Status);
        Assert.Equal(403, (await queued).Status);
        store.Current = binding;
        Assert.Equal(201, (await SendAsync(host, binding, Guid.NewGuid(), expires)).Status);
        Assert.Equal(2, provider.Attempts);
    }

    private sealed class PausedProvider : HttpMessageHandler
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Attempts;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Attempts);
            Started.TrySetResult();
            await Resume.Task.WaitAsync(cancellationToken);
            return new(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task Independent_hosts_can_share_a_daily_budget_and_fail_closed_when_it_is_unavailable()
    {
        var clock = new FakeTimeProvider();
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var first = new Provider(503);
        var second = new Provider(201);
        var shared = new SharedBudget();
        await using var a = PushHost(store, first, p => p.MaxAttemptsPerDay = 1, clock, shared);
        await using var b = PushHost(store, second, p => p.MaxAttemptsPerDay = 1, clock, shared);
        Task<PushResult> Send(ServiceProvider host) => SendAsync(host, binding, Guid.NewGuid(), clock.GetUtcNow().AddMinutes(3));

        Assert.Equal(503, (await Send(a)).Status);
        Assert.Equal(PushLimit.DailyAttempts, (await Send(b)).Limit);
        Assert.Equal(0, second.Attempts);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(201, (await Send(b)).Status);
        clock.Advance(TimeSpan.FromDays(1));
        shared.OnReserve = () => throw new IOException();
        await Assert.ThrowsAsync<IOException>(() => Send(a));
        Assert.Equal(1, first.Attempts);
        shared.OnReserve = () => store.Current = null;
        Assert.Equal(403, (await Send(b)).Status);
        Assert.Equal(1, second.Attempts);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task Budget_monitor_reads_do_not_consume_permits_and_policy_excludes_local_capacity(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var store = new Store();
        await using var a = PushHost(store, new Provider(201), p => p.MaxAttemptsPerDay = 2, limits: backend.Register);
        await using var b = PushHost(store, new Provider(201), p => { p.MaxAttemptsPerDay = 2; p.MaxQueuedSends = 0; }, limits: backend.Register);
        await using var c = PushHost(store, new Provider(201), p => p.MaxAttemptsPerDay = 3, limits: backend.Register);
        var writer = a.GetRequiredService<IPwaLimitStoreProbe>();
        var reader = b.GetRequiredService<IPwaLimitStoreProbe>();
        var mark = await writer.MarkAsync(Token);
        Assert.True(await reader.MatchesAsync(mark, Token));
        var replacement = await reader.MarkAsync(Token);
        Assert.False(await writer.MatchesAsync(mark, Token));
        Assert.True(await writer.MatchesAsync(replacement, Token));
        var monitor = b.GetRequiredService<IPwaBudgetMonitor>();
        Assert.Equal(a.GetRequiredService<IPwaBudgetMonitor>().PolicyId, monitor.PolicyId);
        Assert.NotEqual(c.GetRequiredService<IPwaBudgetMonitor>().PolicyId, monitor.PolicyId);
        Assert.Equal(0, (await monitor.ReadAsync(Token))!.Used);
        var budget = a.GetRequiredService<IPushDailyBudget>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.True(await budget.TryReserveAsync(today, 2, Token));
        var state = await monitor.ReadAsync(Token);
        Assert.NotNull(state);
        Assert.Equal(1, state.Used);
        Assert.Equal(2, state.Limit);
        Assert.Equal(state.ObservedAt.UtcDateTime.Date.AddDays(1), state.ResetsAt.UtcDateTime);
        Assert.True(await budget.TryReserveAsync(today, 2, Token));
        Assert.False(await budget.TryReserveAsync(today, 2, Token));
        Assert.Equal(2, (await monitor.ReadAsync(Token))!.Used);
    }

    [Fact]
    public async Task Equal_policies_do_not_imply_the_same_physical_limit_store()
    {
        await using var a = await BudgetBackend.CreateAsync("sqlite");
        await using var b = await BudgetBackend.CreateAsync("sqlite");
        await using var one = PushHost(new Store(), new Provider(201), limits: a.RegisterDefault);
        await using var two = PushHost(new Store(), new Provider(201), limits: b.RegisterDefault);
        Assert.Equal(one.GetRequiredService<IPwaBudgetMonitor>().PolicyId, two.GetRequiredService<IPwaBudgetMonitor>().PolicyId);
        var mark = await one.GetRequiredService<IPwaLimitStoreProbe>().MarkAsync(Token);
        Assert.False(await two.GetRequiredService<IPwaLimitStoreProbe>().MatchesAsync(mark, Token));
    }

    [Fact]
    public async Task Mismatched_policy_stops_startup_before_receiving_requests()
    {
        await using var app = Host(o => o.ExpectedLimitPolicy = "different");
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync(Token));
    }

    [Fact]
    public async Task Store_failures_stop_delivery_and_are_counted_without_partition_labels()
    {
        var metrics = new System.Collections.Concurrent.ConcurrentQueue<(string Name, string[] Labels)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == "Inertia.Net.Pwa" && instrument.Name.StartsWith("inertia.pwa.limits.", StringComparison.Ordinal))
                source.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((i, _, tags, _) =>
            metrics.Enqueue((i.Name, tags.ToArray().Select(p => $"{p.Key}={p.Value}").ToArray())));
        listener.SetMeasurementEventCallback<double>((i, _, tags, _) =>
            metrics.Enqueue((i.Name, tags.ToArray().Select(p => $"{p.Key}={p.Value}").ToArray())));
        listener.Start();
        var binding = new PushBinding("private-account", Guid.NewGuid(), Guid.NewGuid(), Device());
        var provider = new Provider(201);
        await using var host = PushHost(new Store { Current = binding }, provider,
            limits: s => s.AddInertiaPwaSqliteLimits(_ => throw new IOException("Storage unavailable")));
        await Assert.ThrowsAsync<IOException>(() => SendAsync(host, binding, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(2)));
        Assert.Equal(0, provider.Attempts);
        await Assert.ThrowsAsync<IOException>(() => host.GetRequiredService<IPwaBudgetMonitor>().ReadAsync(Token).AsTask());
        foreach (var name in new[] { "decisions", "duration" })
            Assert.Contains(metrics, x => x.Name == "inertia.pwa.limits." + name &&
                x.Labels.SequenceEqual(["provider=sqlite", "operation=delivery", "outcome=error"]));
    }

    [Fact]
    public async Task Local_snapshot_tracks_usage_and_rollover_while_custom_usage_is_unknown()
    {
        var clock = new FakeTimeProvider();
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        await using var host = PushHost(store, new Provider(201), clock: clock);
        var monitor = host.GetRequiredService<IPwaBudgetMonitor>();
        Assert.Equal(0, (await monitor.ReadAsync(Token))!.Used);
        Assert.Equal(201, (await SendAsync(host, binding, Guid.NewGuid(), clock.GetUtcNow().AddMinutes(2))).Status);
        Assert.Equal(1, (await monitor.ReadAsync(Token))!.Used);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, (await monitor.ReadAsync(Token))!.Used);
        await using var custom = PushHost(store, new Provider(201), shared: new SharedBudget());
        Assert.Null(await custom.GetRequiredService<IPwaBudgetMonitor>().ReadAsync(Token));
    }

    private sealed class BudgetBackend(string kind, ConnectionMultiplexer? redis) : IAsyncDisposable
    {
        private readonly string _scope = Guid.NewGuid().ToString("N");
        private readonly string _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        internal static async Task<BudgetBackend> CreateAsync(string kind)
        {
            if (kind is not ("redis" or "cluster")) return new(kind, null);
            var name = kind == "redis" ? "REDIS_URL" : "REDIS_CLUSTER_URL";
            var url = Environment.GetEnvironmentVariable(name);
            Assert.SkipWhen(url == null, name + " is not set");
            // Establish the socket before racing senders, outside the synchronous DI factory.
            return new(kind, await ConnectionMultiplexer.ConnectAsync(url));
        }

        internal void RegisterDefault(IServiceCollection services) =>
            services.AddInertiaPwaSqliteLimits(_ => new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path};Pooling=False"));

        internal void Register(IServiceCollection services)
        {
            if (kind == "sqlite")
                services.AddInertiaPwaSqliteLimits(_ => new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path};Pooling=False"), _scope);
            else if (redis != null)
            {
                services.AddSingleton<IConnectionMultiplexer>(redis);
                services.AddInertiaPwaRedisLimits(_scope);
            }
            else
            {
                var url = Environment.GetEnvironmentVariable("POSTGRES_URL");
                Assert.SkipWhen(url == null, "POSTGRES_URL is not set");
                services.AddInertiaPwaPostgresLimits(_ => new Npgsql.NpgsqlConnection(url), _scope);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (redis != null) await redis.DisposeAsync();
            if (kind == "sqlite") File.Delete(_path);
        }
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task SharedBudget_counts_failed_sends_across_instances_and_restarts(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        ServiceProvider Start(Provider provider) => PushHost(store, provider, p => p.MaxAttemptsPerDay = 3,
            limits: backend.Register);
        Task<PushResult> Send(ServiceProvider host) => SendAsync(host, binding, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(2));
        await using (var a = Start(new Provider(503)))
        await using (var b = Start(new Provider(503)))
        {
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var jobs = Enumerable.Range(0, 12).Select(async i =>
            {
                await start.Task;
                return await Send(i % 2 == 0 ? a : b);
            }).ToArray();
            start.SetResult();
            var results = await Task.WhenAll(jobs);
            Assert.Equal(3, results.Count(r => r.Status == 503));
            Assert.Equal(9, results.Count(r => r.Limit == PushLimit.DailyAttempts));
        }
        var provider = new Provider(201);
        await using var restarted = Start(provider);
        Assert.Equal(PushLimit.DailyAttempts, (await Send(restarted)).Limit);
        Assert.Equal(0, provider.Attempts);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task SharedBudget_retries_fanout_deadline_and_event_rate_survive_restarts(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        ServiceProvider Start(Provider provider) => PushHost(store, provider, p =>
        {
            p.MaxAttemptsPerDay = 4;
            p.MaxAttemptsPerDelivery = 2;
            p.MaxDevicesPerEvent = 2;
            p.MaxEventsPerPartitionPerMinute = 1;
        }, limits: backend.Register);
        var id = Guid.NewGuid();
        var later = DateTimeOffset.UtcNow.AddMinutes(4);
        await using (var first = Start(new Provider(503)))
            Assert.Equal(503, (await SendAsync(first, binding, id, DateTimeOffset.UtcNow.AddSeconds(45))).Status);

        var provider = new Provider(201);
        await using var second = Start(provider);
        store.Current = binding with { Registration = Guid.NewGuid() };
        Assert.Equal(201, (await SendAsync(second, store.Current, id, later)).Status);
        Assert.InRange(int.Parse(provider.Ttl!), 1, 45);
        Assert.Equal(PushLimit.DeliveryAttempts, (await SendAsync(second, store.Current, id, later)).Limit);
        Assert.Equal(PushLimit.EventRate, (await SendAsync(second, store.Current, Guid.NewGuid(), later)).Limit);
        store.Current = binding with { Partition = "other" };
        Assert.Equal(201, (await SendAsync(second, store.Current, id, later)).Status);
        var other = store.Current;
        store.Current = binding with { Installation = Guid.NewGuid() };
        await using var third = Start(new Provider(201));
        Assert.Equal(PushLimit.DevicesPerEvent, (await SendAsync(third, store.Current, id, later)).Limit);
        store.Current = other;
        Assert.Equal(201, (await SendAsync(third, other, id, later)).Status);
        store.Current = binding with { Partition = "new" };
        Assert.Equal(PushLimit.DailyAttempts, (await SendAsync(third, store.Current, Guid.NewGuid(), later)).Limit);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task SharedBudget_rejects_an_exhausted_day_without_more_registry_lookups(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        await using var a = PushHost(store, new Provider(201), p => p.MaxAttemptsPerDay = 1, limits: backend.Register);
        await using var b = PushHost(store, new Provider(201), p => p.MaxAttemptsPerDay = 1, limits: backend.Register);
        Task<PushResult> Send(ServiceProvider host) => SendAsync(host, binding, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(2));

        using (var transaction = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled))
            Assert.Equal(201, (await Send(a)).Status); // An outer rollback cannot refund a provider call.
        Assert.Equal(PushLimit.DailyAttempts, (await Send(b)).Limit);
        var lookups = store.Lookups;
        Assert.Equal(PushLimit.DailyAttempts, (await Send(a)).Limit);
        Assert.Equal(PushLimit.DailyAttempts, (await Send(b)).Limit);
        Assert.Equal(lookups, store.Lookups);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("cluster")]
    public async Task SharedBudget_contended_retries_and_fanout_use_one_event(string kind)
    {
        await using var backend = await BudgetBackend.CreateAsync(kind);
        var id = Guid.NewGuid();
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var first = new Store { Current = binding };
        var second = new Store { Current = binding };
        static void Configure(PushOptions p)
        {
            p.MaxAttemptsPerDelivery = 3;
            p.MaxDevicesPerEvent = 2;
        }
        await using var a = PushHost(first, new Provider(503), Configure, limits: backend.Register);
        await using var b = PushHost(second, new Provider(503), Configure, limits: backend.Register);
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var jobs = Enumerable.Range(0, 12).Select(async i =>
        {
            await start.Task;
            return await SendAsync(i % 2 == 0 ? a : b, binding, id, expires);
        }).ToArray();
        start.SetResult();
        var attempts = await Task.WhenAll(jobs);
        Assert.Equal(3, attempts.Count(r => r.Status == 503));
        Assert.Equal(9, attempts.Count(r => r.Limit == PushLimit.DeliveryAttempts));

        first.Current = binding with { Installation = Guid.NewGuid() };
        second.Current = binding with { Installation = Guid.NewGuid() };
        var devices = await Task.WhenAll(SendAsync(a, first.Current, id, expires), SendAsync(b, second.Current, id, expires));
        Assert.Single(devices, r => r.Status == 503);
        Assert.Single(devices, r => r.Limit == PushLimit.DevicesPerEvent);
    }

    [Fact]
    public async Task SharedBudget_requires_persistent_storage_and_cannot_be_silently_overridden()
    {
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var provider = new Provider(201);
        var store = new Store { Current = binding };
        await using var host = PushHost(store, provider, limits: services =>
            services.AddInertiaPwaSqliteLimits(_ => new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:")));
        Task<PushResult> Send(ServiceProvider source) => SendAsync(source, binding, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(host));
        await using var backend = await BudgetBackend.CreateAsync("sqlite");
        await using var conflicting = PushHost(store, new Provider(201), shared: new SharedBudget(), limits: backend.Register);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(conflicting));
        Assert.Equal(0, provider.Attempts);
    }

    private sealed class SharedBudget : IPushDailyBudget
    {
        private readonly Dictionary<DateOnly, int> _days = [];
        internal Action? OnReserve;

        public ValueTask<bool> TryReserveAsync(DateOnly utcDay, int maxAttempts, CancellationToken cancellationToken)
        {
            OnReserve?.Invoke();
            lock (_days)
            {
                var count = _days.GetValueOrDefault(utcDay);
                if (count >= maxAttempts) return ValueTask.FromResult(false);
                _days[utcDay] = count + 1;
                return ValueTask.FromResult(true);
            }
        }
    }

    [Fact]
    public async Task Inbox_bursts_share_one_unclaimed_alert_but_keep_events_retries_and_delayed_jobs()
    {
        var path = Path.GetTempFileName();
        try
        {
            var owner = DeviceStore.StartSession(path);
            var store = new DeviceStore(new EphemeralDataProtectionProvider(), path);
            var installation = Guid.NewGuid();
            var device = Device();
            var registration = await store.BindAsync(owner, installation, device, Token);
            Assert.NotNull(registration);
            var sender = new Alerts();
            await using var host = new ServiceCollection().AddSingleton<IInboxPushSender>(sender).BuildServiceProvider();
            var worker = new InboxDelivery(host.GetRequiredService<IServiceScopeFactory>(), store);
            using var db = FieldStore.Open(path);
            using var sql = db.CreateCommand();
            long Count(string table)
            {
                sql.CommandText = "SELECT COUNT(*) FROM " + table;
                return (long)sql.ExecuteScalar()!;
            }
            Task<int?> Notify(bool delayed = false) => InboxDelivery.EnqueueAsync(owner, store, delayed, Token, path);
            for (var i = 0; i < 5; i++) Assert.Equal(1, await Notify());
            Assert.Equal(5, Count("inbox"));
            Assert.Equal(1, Count("jobs"));
            await worker.DispatchAsync(path, Token);
            Assert.Equal([5], sender.Counts);
            Assert.Equal(1, await Notify(true));
            Assert.Equal(1, await Notify());
            Assert.Equal(1, await Notify());
            Assert.Equal(3, Count("jobs"));
            await worker.DispatchAsync(path, Token);
            Assert.Equal([5, 8], sender.Counts);
            Assert.Equal(1, await Notify());
            Assert.NotNull(await store.BindAsync(owner, installation, device with { Enabled = false }, Token));
            await worker.DispatchAsync(path, Token);
            Assert.Equal([5, 8], sender.Counts);
            Assert.Equal(9, Count("inbox"));
        }
        finally
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path }.ToString());
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(connection);
            File.Delete(path);
        }
    }

    private sealed class Alerts : IInboxPushSender
    {
        internal readonly List<int> Counts = [];
        public Task<PushResult> SendAsync(PushBinding binding, Guid eventId, int unread, DateTimeOffset expires, CancellationToken cancellationToken)
        {
            Counts.Add(unread);
            return Task.FromResult(new PushResult(Counts.Count == 1 ? 503 : 201, TimeSpan.FromMinutes(1)));
        }
    }

    [Theory]
    [InlineData(201)]
    [InlineData(302)]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(413)]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task Sender_checks_binding_and_returns_one_provider_result(int code)
    {
        var binding = new PushBinding("owner", Guid.NewGuid(), Guid.NewGuid(), Device());
        var store = new Store { Current = binding };
        var handler = new Provider(code);
        await using var host = PushHost(store, handler);
        await using var scope = host.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<IInboxPushSender>();
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);
        Assert.Equal(403, (await sender.SendAsync(binding with { Registration = Guid.NewGuid() }, Guid.NewGuid(), 1, expires, Token)).Status);
        Assert.Equal(408, (await sender.SendAsync(binding, Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddSeconds(-10), Token)).Status);
        var result = await sender.SendAsync(binding, Guid.NewGuid(), 1, expires, Token);
        Assert.Equal(code, result.Status);
        Assert.Equal(1, handler.Attempts);
        Assert.Equal(code is 404 or 410, store.Current == null);
        Assert.Equal(code is 429 or 503, result.Transient);
        if (code == 429) Assert.Equal(TimeSpan.FromSeconds(60), result.RetryAfter);
    }

    private sealed class Provider(int code) : HttpMessageHandler
    {
        internal int Attempts;
        internal string? Ttl;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Attempts);
            Ttl = request.Headers.GetValues("TTL").Single();
            Assert.Equal("vapid", request.Headers.Authorization?.Scheme, ignoreCase: true);
            Assert.Contains("aes128gcm", request.Content!.Headers.ContentEncoding);
            var result = new HttpResponseMessage((HttpStatusCode)code);
            if (code == 429) result.Headers.RetryAfter = new(TimeSpan.FromSeconds(60));
            return Task.FromResult(result);
        }
    }

    private sealed class Store : IOfflineStore, IOfflineCommandStore, IPushSubscriptionStore
    {
        internal PushBinding? Current;
        internal int Writes;
        internal int Lookups;
        public Task<OfflineSnapshot?> ReadAsync(string partition, string view, string key, CancellationToken cancellationToken)
            => Task.FromResult<OfflineSnapshot?>(new(JsonSerializer.SerializeToElement(new { text = key }), "\"1\""));
        public Task<SyncResult> ApplyAsync(OfflineCommand command, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Writes);
            return Task.FromResult(SyncResult.Accepted);
        }
        public Task<Guid?> BindAsync(string partition, Guid installation, PushDevice device, CancellationToken cancellationToken)
        {
            if (Current != null && Current.Partition != partition) return Task.FromResult<Guid?>(null);
            if (Current?.Device != device) Current = new(partition, installation, Guid.NewGuid(), device);
            return Task.FromResult<Guid?>(Current.Registration);
        }
        public Task<PushBinding?> FindAsync(string partition, Guid installation, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Lookups);
            return Task.FromResult(Current?.Partition == partition && Current.Installation == installation ? Current : null);
        }
        public Task RevokeAsync(string partition, Guid? installation, Guid? registration, CancellationToken cancellationToken)
        {
            if (Current?.Partition == partition && (installation == null || registration == Current.Registration)) Current = null;
            return Task.CompletedTask;
        }
    }
}
