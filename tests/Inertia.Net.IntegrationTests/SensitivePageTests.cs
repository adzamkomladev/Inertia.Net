using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class SensitivePageTests
{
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
