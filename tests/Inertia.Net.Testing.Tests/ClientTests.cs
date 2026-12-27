using Microsoft.AspNetCore.Http;

namespace Inertia.Net.Testing.Tests;

public class ClientTests
{
    [Fact]
    public async Task Strict_reload_combines_reset_and_only_and_keeps_except_separate()
    {
        await using var server = await FakeServer.StartAsync();
        var page = await (await server.Client.InertiaGetAsync("/users?page=2")).GetInertiaPageAsync();
        var result = await page.AssertReloadAsync(server.Client, only: ["stats", "title"], reset: ["users"], except: ["title"]);
        var headers = server.Requests[^1].Headers;
        Assert.Equal("v1", headers["X-Inertia-Version"]);
        Assert.Equal("stats,title,users", headers["X-Inertia-Partial-Data"]);
        Assert.Equal("users", headers["X-Inertia-Reset"]);
        Assert.Equal("title", headers["X-Inertia-Partial-Except"]);
        Assert.True(result.HasProp("stats"));
        Assert.True(result.HasProp("users"));
        Assert.False(result.HasProp("title"));
    }

    [Theory]
    [InlineData(200, "true", "Login", "/users", "v1", "component")]
    [InlineData(200, "true", "Users", "/login", "v1", "url")]
    [InlineData(200, "true", "Users", "/users", "v2", "version")]
    [InlineData(200, "false", "Users", "/users", "v1", "X-Inertia")]
    [InlineData(302, "true", "Users", "/users", "v1", "302")]
    [InlineData(409, "true", "Users", "/users", "v1", "409")]
    public async Task Strict_reload_rejects_a_different_page_with_the_same_props(int status, string header, string component,
        string url, string version, string reason)
    {
        await using var server = await FakeServer.StartAsync(http =>
        {
            http.Response.StatusCode = status;
            http.Response.Headers["X-Inertia"] = header;
            return http.Response.WriteAsync($$"""{"component":"{{component}}","props":{"stats":1},"url":"{{url}}","version":"{{version}}"}""");
        });
        using var original = ParsingTests.JsonResponse("""{"component":"Users","props":{"stats":1},"url":"/users","version":"v1"}""");
        var page = await original.GetInertiaPageAsync();
        var error = await Assert.ThrowsAsync<InertiaAssertionException>(() => page.AssertReloadAsync(server.Client, ["stats"]));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_reload_sends_fresh_content()
    {
        await using var server = await FakeServer.StartAsync();
        var page = await (await server.Client.InertiaGetAsync("/users")).GetInertiaPageAsync();
        var created = 0;
        for (var i = 0; i < 2; i++)
            await page.ReloadQueryAsync(server.Client, () => new StringContent((++created).ToString(System.Globalization.CultureInfo.InvariantCulture)), "users");
        Assert.Equal(2, created);
        Assert.All(server.Requests.Skip(1), r => Assert.Equal("QUERY", r.Method));
    }

    [Fact]
    public async Task Held_reload_preserves_wire_and_restores_changes()
    {
        await using var server = await FakeServer.StartAsync(async http =>
        {
            http.Response.Headers["X-Inertia"] = "true";
            http.Response.Headers["X-Inertia-Prop-Tags"] = "rows=bbbbbbbbbbbbbbbb:aaaaaaaaaaaaaaaa";
            await http.Response.WriteAsync("""{"component":"List","url":"/users","props":{"rows":{"from":[0,1,-1,1],"rows":[2]}}}""");
        });
        using var response = ParsingTests.JsonResponse("""{"component":"List","url":"/users","props":{"rows":[1]}}""");
        response.Headers.Add("X-Inertia-Prop-Tags", "rows=aaaaaaaaaaaaaaaa");
        var first = await response.GetInertiaPageAsync();
        var (wire, restored) = await first.ReloadHeldAsync(server.Client, "rows");
        Assert.Equal("rows=aaaaaaaaaaaaaaaa", server.Requests.Single().Headers["X-Inertia-Held-Props"]);
        Assert.True(wire.HasProp("rows.from"));
        Assert.Equal("[1,2]", restored.Prop("rows")!.ToJsonString());
        Assert.Equal(wire.PageJsonBytes, restored.PageJsonBytes);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => restored.ReloadHeldAsync(server.Client, "rows"));
    }

    [Fact]
    public async Task InertiaGetAsync_sends_inertia_headers()
    {
        await using var s = await FakeServer.StartAsync();
        using var r = await s.Client.InertiaGetAsync("/users", "v7", req => req.Headers.Add("X-Custom", "1"));
        var h = Assert.Single(s.Requests).Headers;
        Assert.Equal("true", h["X-Inertia"]);
        Assert.Equal("v7", h["X-Inertia-Version"]);
        Assert.Equal("XMLHttpRequest", h["X-Requested-With"]);
        Assert.Equal("1", h["X-Custom"]);
        Assert.Equal("true", r.Headers.GetValues("X-Inertia").Single());
    }

    [Fact]
    public async Task InertiaGetAsync_omits_version_when_null()
    {
        await using var s = await FakeServer.StartAsync();
        using var r = await s.Client.InertiaGetAsync("/users");
        Assert.DoesNotContain("X-Inertia-Version", s.Requests[0].Headers.Keys);
    }

    [Fact]
    public async Task InertiaRequestAsync_sends_method_and_content()
    {
        await using var s = await FakeServer.StartAsync();
        using var r = await s.Client.InertiaRequestAsync(HttpMethod.Post, "/users", new StringContent("{}"), "v1");
        Assert.Equal("POST", s.Requests[0].Method);
        Assert.Equal("true", s.Requests[0].Headers["X-Inertia"]);
    }

    [Fact]
    public async Task ReloadOnly_sends_partial_headers_and_returns_filtered_page()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users?page=2", "v1")).GetInertiaPageAsync();
        var reloaded = await page.ReloadOnlyAsync(s.Client, "title", "users");

        var h = s.Requests[^1].Headers;
        Assert.Equal("/users?page=2", s.Requests[^1].PathAndQuery);
        Assert.Equal("true", h["X-Inertia"]);
        Assert.Equal("Users/Index", h["X-Inertia-Partial-Component"]);
        Assert.Equal("title,users", h["X-Inertia-Partial-Data"]);
        Assert.Equal("v1", h["X-Inertia-Version"]);
        Assert.Equal("XMLHttpRequest", h["X-Requested-With"]);
        Assert.NotNull(reloaded.Prop("title"));
        Assert.False(reloaded.HasProp("evil"));
        Assert.Empty(reloaded.DeferredProps);
    }

    [Fact]
    public async Task ReloadOnly_fails_when_requested_key_is_absent()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users", "v1")).GetInertiaPageAsync();
        var e = await Assert.ThrowsAsync<InertiaAssertionException>(() => page.ReloadOnlyAsync(s.Client, "nope"));
        Assert.Equal("Property [nope] does not exist.", e.Message);
    }

    [Fact]
    public async Task ReloadExcept_sends_except_header_and_asserts_missing()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users", "v1")).GetInertiaPageAsync();
        var reloaded = await page.ReloadExceptAsync(s.Client, "users", "evil");

        var h = s.Requests[^1].Headers;
        Assert.Equal("Users/Index", h["X-Inertia-Partial-Component"]);
        Assert.Equal("users,evil", h["X-Inertia-Partial-Except"]);
        Assert.DoesNotContain("X-Inertia-Partial-Data", h.Keys);
        Assert.True(reloaded.HasProp("title"));
        Assert.False(reloaded.HasProp("users"));
    }

    [Fact]
    public async Task ReloadExcept_fails_when_server_still_returns_the_key()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/stubborn", "v1")).GetInertiaPageAsync();
        var e = await Assert.ThrowsAsync<InertiaAssertionException>(() => page.ReloadExceptAsync(s.Client, "users"));
        Assert.Equal("Property [users] was found while it was expected to be missing.", e.Message);
    }

    [Fact]
    public async Task LoadDeferredProps_loads_all_groups_by_default()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users", "v1")).GetInertiaPageAsync();
        Assert.False(page.HasProp("stats"));

        var loaded = await page.LoadDeferredPropsAsync(s.Client);
        var h = s.Requests[^1].Headers;
        Assert.Equal("plans,stats", string.Join(',', h["X-Inertia-Partial-Data"].Split(',').Order()));
        Assert.Equal("Users/Index", h["X-Inertia-Partial-Component"]);
        Assert.Equal("v1", h["X-Inertia-Version"]);
        Assert.Equal(2, (int)loaded.Prop("stats.total")!);
        Assert.Equal("pro", (string)loaded.Prop("plans.1")!);
    }

    [Fact]
    public async Task LoadDeferredProps_loads_only_requested_groups()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users", "v1")).GetInertiaPageAsync();
        var loaded = await page.LoadDeferredPropsAsync(s.Client, "sidebar");
        Assert.Equal("stats", s.Requests[^1].Headers["X-Inertia-Partial-Data"]);
        Assert.True(loaded.HasProp("stats"));
        Assert.False(loaded.HasProp("plans"));
    }

    [Fact]
    public async Task LoadDeferredProps_fails_without_matching_groups()
    {
        await using var s = await FakeServer.StartAsync();
        var page = await (await s.Client.InertiaGetAsync("/users", "v1")).GetInertiaPageAsync();
        var e = await Assert.ThrowsAsync<InertiaAssertionException>(() => page.LoadDeferredPropsAsync(s.Client, "nope"));
        Assert.Equal("No deferred props to load in groups [nope].", e.Message);
    }

    [Fact]
    public async Task Works_from_html_page()
    {
        await using var s = await FakeServer.StartAsync();
        using var r = await s.Client.GetAsync("/users");
        var page = await r.AssertInertiaAsync(p => p.Component("Users/Index").HasDeferred("stats"));
        var loaded = await page.LoadDeferredPropsAsync(s.Client, "sidebar");
        Assert.True(loaded.HasProp("stats"));
    }
}
