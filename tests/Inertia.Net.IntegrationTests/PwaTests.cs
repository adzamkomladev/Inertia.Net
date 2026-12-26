using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Inertia.Net.Pwa;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class PwaTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WebApplication Host(Action<InertiaPwaOptions> setup, Store? store = null)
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
        Assert.Equal(422, (int)(await Put(2)).StatusCode);
        using var ok = await Put(1);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(id, ok.Headers.GetValues("X-Operation-Id").Single());
        Assert.Equal(1, store.Writes);
        client.DefaultRequestHeaders.Add("X-Inertia", "true");
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(1)).StatusCode);
        Assert.Equal(1, store.Writes);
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
        using var transport = new PushTransport(handler);
        var sender = new InboxSender(Keys(), store, transport);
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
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
        public Task<OfflineSnapshot?> ReadAsync(string partition, string view, string key, CancellationToken cancellationToken)
            => Task.FromResult<OfflineSnapshot?>(new(JsonSerializer.SerializeToElement(new { text = key }), "\"1\""));
        public Task<SyncResult> ApplyAsync(OfflineCommand command, CancellationToken cancellationToken)
        {
            Writes++;
            return Task.FromResult(SyncResult.Accepted);
        }
        public Task<Guid?> BindAsync(string partition, Guid installation, PushDevice device, CancellationToken cancellationToken)
        {
            if (Current != null && Current.Partition != partition) return Task.FromResult<Guid?>(null);
            if (Current?.Device != device) Current = new(partition, installation, Guid.NewGuid(), device);
            return Task.FromResult<Guid?>(Current.Registration);
        }
        public Task<PushBinding?> FindAsync(string partition, Guid installation, CancellationToken cancellationToken)
            => Task.FromResult(Current?.Partition == partition && Current.Installation == installation ? Current : null);
        public Task RevokeAsync(string partition, Guid? installation, Guid? registration, CancellationToken cancellationToken)
        {
            if (Current?.Partition == partition && (installation == null || registration == Current.Registration)) Current = null;
            return Task.CompletedTask;
        }
    }
}
