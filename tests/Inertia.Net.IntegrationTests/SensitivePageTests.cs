using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class SensitivePageTests
{
    [Fact]
    public async Task Authenticated_sensitive_visits_do_not_share_warmed_pages_or_deferred_props()
    {
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(scheme).AddCookie(o =>
        {
            o.Events.OnRedirectToLogin = ctx =>
            {
                ctx.Response.StatusCode = 401;
                return Task.CompletedTask;
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddInertia(o => o.Version = "1");
        builder.Services.AddOutputCache();
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseInertia();
        app.UseAuthorization();
        app.UseOutputCache();
        app.MapPost("/login/{name}", (HttpContext http, string name) =>
            http.SignInAsync(scheme, new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], scheme))));
        app.MapPost("/logout", (HttpContext http) => http.SignOutAsync(scheme));
        app.MapGet("/account", (HttpContext http) =>
        {
            var name = http.User.Identity!.Name!;
            return Render("Account", new InertiaProps
            {
                ["who"] = Prop(() => name).Cache("shared", TimeSpan.FromMinutes(1)),
                ["later"] = Defer(() => name).Cache("deferred", TimeSpan.FromMinutes(1)),
            }).WithoutSsr();
        }).RequireAuthorization().WithInertiaSensitive().CacheInertiaOutput();
        await app.StartAsync(ct);

        async Task<HttpClient> LoginAsync(string name)
        {
            var client = app.GetTestClient();
            using var response = await client.PostAsync("/login/" + name, null, ct);
            response.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Add("Cookie", response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
            client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
            client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
            return client;
        }

        using var alice = await LoginAsync("Alice");
        using var bob = await LoginAsync("Bob");
        foreach (var prop in new[] { "who", "later", "who" })
        {
            foreach (var (client, expected) in new[] { (alice, "Alice"), (bob, "Bob") })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/account");
                if (prop == "later")
                {
                    request.Headers.Add(InertiaHeaders.PartialComponent, "Account");
                    request.Headers.Add(InertiaHeaders.PartialData, prop);
                }
                using var response = await client.SendAsync(request, ct);
                response.EnsureSuccessStatusCode();
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Null(response.Headers.ETag);
                var page = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
                Assert.Equal(expected, (string?)page["props"]![prop]);
            }
        }

        using var logout = await alice.PostAsync("/logout", null, ct);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), value => value.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        alice.DefaultRequestHeaders.Remove("Cookie");
        using var denied = await alice.GetAsync("/account", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var stillSignedIn = await bob.GetAsync("/account", ct);
        Assert.Equal("Bob", (string?)JsonNode.Parse(await stillSignedIn.Content.ReadAsStringAsync(ct))!["props"]!["who"]);
    }

    [Fact]
    public async Task Private_visits_do_not_reuse_values_or_leave_diagnostics()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddInertia(o =>
        {
            o.Version = "1";
            o.State.RememberPreviousUrl = true;
        });
        builder.Services.AddOutputCache();
        builder.Services.AddInertiaDevTools(o => { o.Enabled = true; o.Authorize = _ => true; });
        await using var app = builder.Build();
        app.UseInertia();
        app.UseOutputCache();
        var group = app.MapGroup("/private").WithInertiaSensitive();
        var calls = 0;
        static InertiaPropCache Key() => throw new InvalidOperationException("Sensitive pages must bypass key resolution.");
        group.MapGet("/page", (HttpContext http) =>
        {
            calls++;
            var user = http.Request.Headers["Visitor"].ToString();
            http.Inertia().EncryptHistory(false);
            return Render("Account", new InertiaProps
            {
                ["who"] = Prop(() => user).Cache("user", TimeSpan.FromMinutes(1)).Once(),
                ["rows"] = Prop(() => new[] { user }).SendChangedRows(),
                ["parent"] = Prop(() => new InertiaProps { ["child"] = user }).Cache(Key),
                ["parent.extra"] = 1,
                ["nested"] = new InertiaProps { ["p"] = Prop(() => Task.FromResult(user)).Parallel().Cache(Key) },
                ["inner"] = Prop(() => Once(() => user).Cache(Key)),
                ["later"] = Defer(() => user).Cache(Key).SendWhenCached(),
            });
        }).CacheInertiaOutput();
        group.MapGet("/redirect", () => Results.Redirect("/other"));
        app.MapGet("/public", () => Render("Public"));
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(InertiaHeaders.Inertia, "true");
        client.DefaultRequestHeaders.Add(InertiaHeaders.Version, "1");
        foreach (var user in new[] { "Alice", "Bob", "Carol" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/private/page");
            request.Headers.Add("Visitor", user);
            if (user == "Carol")
            {
                request.Headers.Add(InertiaHeaders.HeldProps, "none");
                request.Headers.Add(InertiaHeaders.ExceptOnceProps, "who,inner");
                request.Headers.Add(InertiaHeaders.PartialComponent, "Account");
                request.Headers.Add(InertiaHeaders.PartialData, "who,rows,later");
            }

            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.False(response.Headers.Contains(InertiaHeaders.PropTags));
            Assert.False(response.Headers.Contains("Set-Cookie"));
            var page = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
            Assert.True((bool)page["encryptHistory"]!);
            Assert.Null(page["onceProps"]);
            var props = page["props"]!;
            Assert.Equal(user, (string?)props["who"]);
            Assert.Equal(user, (string?)props["rows"]![0]);
            if (user == "Carol")
            {
                Assert.Equal(user, (string?)props["later"]);
                Assert.Null(props["nested"]);
                continue;
            }

            Assert.Null(props["later"]);
            Assert.Equal(user, (string?)props["nested"]!["p"]);
            Assert.Equal(user, (string?)props["parent"]!["child"]);
            Assert.Equal(user, (string?)props["inner"]);
        }

        using var redirect = await client.GetAsync("/private/redirect", ct);
        Assert.True(redirect.Headers.CacheControl?.NoStore);
        var warm = await app.GetTestServer().SendAsync(http =>
        {
            http.Request.Path = "/private/page";
            http.Request.Method = "GET";
            http.Features.Set(InertiaPrewarmFeature.Instance);
        }, ct);
        Assert.Equal((int)HttpStatusCode.NotFound, warm.Response.StatusCode);
        Assert.Equal(3, calls);
        var recorder = app.Services.GetRequiredService<DevToolsRecorder>();
        Assert.Equal(0, recorder.Count);

        using var control = await client.GetAsync("/public", ct);
        control.EnsureSuccessStatusCode();
        Assert.True(control.Headers.Contains("Set-Cookie"));
        Assert.Equal(1, recorder.Count);
    }
}
