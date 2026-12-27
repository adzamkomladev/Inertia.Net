using System.Net;
using Inertia.Net.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

/// <summary>A conformance host with <c>UseInertiaAntiforgery()</c> in front of its routes.</summary>
public sealed class AntiforgeryProtected<THost> : IConformanceHost
    where THost : IConformanceHost
{
    public static void ConfigureServices(IServiceCollection services)
    {
        THost.ConfigureServices(services);
        services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
    }

    public static void MapRoutes(WebApplication app)
    {
        app.UseInertiaAntiforgery();
        THost.MapRoutes(app);
    }

    public static bool UsesSession => THost.UsesSession;
}

/// <summary><c>UseInertiaAntiforgery()</c> protects the mutations of every framework host.</summary>
public abstract class InertiaAntiforgeryConformanceTests<THost>
    where THost : IConformanceHost
{
    private static Task<ConformanceApp> StartAsync() => ConformanceApp.StartAsync<AntiforgeryProtected<THost>>();

    [Theory]
    [InlineData("POST")]
    [InlineData("QUERY")]
    public async Task A_mutation_without_a_token_is_rejected_before_the_handler(string method)
    {
        await using var app = await StartAsync();
        var response = await app.CreateClient().InertiaAsync(new HttpMethod(method), "/form", new { name = "Ann" });
        Assert.Equal(419, (int)response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal(0, app.Counters.Submissions);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    [InlineData("QUERY")]
    public async Task A_mutation_with_the_cookie_token_runs(string method)
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        var token = await InertiaAntiforgeryTests.TokenAsync(client);
        var response = await client.InertiaAsync(new HttpMethod(method), "/form", new { name = "Ann" }, r => r.WithXsrfToken(token));
        Assert.Contains((int)response.StatusCode, new[] { 302, 303 });
        Assert.EndsWith("/page", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, app.Counters.Submissions);
    }

    [Fact]
    public async Task Validation_still_redirects_back_with_errors()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        var token = await InertiaAntiforgeryTests.TokenAsync(client);
        var response = await client.InertiaAsync(HttpMethod.Post, "/form", new { name = "" }, r =>
        {
            r.WithXsrfToken(token);
            r.Headers.Referrer = new Uri("http://localhost/page");
        });
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        Assert.NotNull(page["props"]!["errors"]!["name"]);
    }
}

public sealed class MinimalApiAntiforgeryConformanceTests : InertiaAntiforgeryConformanceTests<MinimalApiHost>;

public sealed class MvcAntiforgeryConformanceTests : InertiaAntiforgeryConformanceTests<MvcHost>;

// FastEndpoints keeps its configuration in statics: run with the other FastEndpoints apps, never concurrently.
[Collection("FastEndpoints")]
public sealed class FastEndpointsAntiforgeryConformanceTests : InertiaAntiforgeryConformanceTests<FastEndpointsHost>;

/// <summary><c>UseInertiaAntiforgery()</c> options and its interplay with form binding and cookie consent.</summary>
public sealed class InertiaAntiforgeryTests
{
    private sealed class CacheHost : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services)
        {
            services.AddAuthentication("Cookies").AddCookie();
            services.AddAuthorization();
            services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
            services.AddOutputCache();
        }

        public static void MapRoutes(WebApplication app)
        {
            app.UseInertiaAntiforgery(o => o.CookieRefresh = XsrfCookieRefresh.Lazy);
            app.UseOutputCache();
            app.MapGet("/page", (ConformanceCounters counters, HttpContext http) =>
            {
                counters.HitPage();
                return Render("Home", new InertiaProps { ["signedIn"] = http.User.Identity?.IsAuthenticated });
            }).CacheInertiaOutput();
            app.MapPost("/enter", async (HttpContext http) =>
            {
                await AuthRoutes.SignInAsync(http);
                return Results.Redirect("/page");
            });
            app.MapPost("/leave", async (HttpContext http) =>
            {
                await http.SignOutAsync("Cookies");
                http.Inertia().ClearHistory();
                return Results.Redirect("/page");
            });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cached_pages_issue_tokens_for_the_current_identity_through_login_and_logout(bool inertia)
    {
        await using var app = await ConformanceApp.StartAsync<CacheHost>();
        Task<HttpResponseMessage> Page(HttpClient client) => inertia ? client.InertiaGetAsync("/page")
            : client.GetAsync("/page", TestContext.Current.CancellationToken);
        using var first = app.CreateClient();
        first.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        _ = await TokenAsync(first);
        using var prime = await Page(first);
        var calls = app.Counters.Page;
        using var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        using var hit = await Page(browser);
        var anonymous = hit.GetXsrfToken();
        Assert.Equal(calls, app.Counters.Page);
        using var login = await browser.InertiaAsync(HttpMethod.Post, "/enter", configure: r => r.WithXsrfToken(anonymous));
        Assert.Equal(HttpStatusCode.Found, login.StatusCode);
        using var dashboard = await Page(browser);
        var token = dashboard.GetXsrfToken();
        Assert.NotEqual(anonymous, token);
        Assert.True((bool?)(await dashboard.PageAsync())["props"]!["signedIn"]);
        Assert.Equal(calls + 1, app.Counters.Page);
        using var rejected = await browser.InertiaAsync(HttpMethod.Post, "/leave", configure: r => r.WithXsrfToken(anonymous));
        Assert.Equal(419, (int)rejected.StatusCode);
        using var logout = await browser.InertiaAsync(HttpMethod.Post, "/leave", configure: r => r.WithXsrfToken(token));
        Assert.Equal(HttpStatusCode.Found, logout.StatusCode);
        using var home = await Page(browser);
        Assert.NotEqual(token, home.GetXsrfToken());
        Assert.True((bool?)(await home.PageAsync())["clearHistory"]);
        using var next = await Page(browser);
        Assert.Null((await next.PageAsync())["clearHistory"]);
        Assert.Equal(calls + 2, app.Counters.Page);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Https_cookies_and_redirect_state_work_across_replicas(bool proxy)
    {
        var keys = new EphemeralDataProtectionProvider();
        var setup = new ConformanceSetup
        {
            Inertia = o =>
            {
                o.State.CookieSecurePolicy = CookieSecurePolicy.Always;
                o.State.RememberPreviousUrl = true;
                o.State.PreviousUrlPathOnly = true;
            },
            Services = services =>
            {
                services.AddSingleton<IDataProtectionProvider>(keys);
                services.AddAntiforgery(o => o.Cookie.SecurePolicy = CookieSecurePolicy.Always);
                services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
                    "Cookies", o => o.Cookie.SecurePolicy = CookieSecurePolicy.Always);
            },
            Middleware = app =>
            {
                if (!proxy) return;
                // Simulate the HTTP hop from a trusted local TLS terminator.
                app.Use((http, next) =>
                {
                    http.Request.Scheme = "http";
                    http.Connection.RemoteIpAddress = IPAddress.Loopback;
                    http.Request.Headers["X-Forwarded-Proto"] = "https";
                    return next(http);
                });
                app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto });
            },
        };
        await using var a = await ConformanceApp.StartAsync<CacheHost>(setup);
        await using var b = await ConformanceApp.StartAsync<CacheHost>(setup);
        var jar = new CookieContainer();
        var origin = new Uri("https://localhost");
        HttpClient Client(ConformanceApp host) => new(new CookieContainerHandler(jar) { InnerHandler = host.Server.CreateHandler() })
        {
            BaseAddress = origin,
        };
        using var one = Client(a);
        using var two = Client(b);
        using var page = await one.InertiaGetAsync("/page?private=ignored");
        Assert.Equal("/page", Uri.UnescapeDataString(jar.GetCookies(origin)[".Inertia.Previous"]!.Value));
        using var login = await two.InertiaAsync(HttpMethod.Post, "/enter", configure: r => r.WithXsrfToken(page.GetXsrfToken()));
        Assert.Equal(HttpStatusCode.Found, login.StatusCode);
        using var signedIn = await one.InertiaGetAsync("/page");
        Assert.True((bool?)(await signedIn.PageAsync())["props"]!["signedIn"]);
        Assert.NotNull(jar.GetCookies(origin)[".AspNetCore.Cookies"]);
        using var logout = await two.InertiaAsync(HttpMethod.Post, "/leave", configure: r => r.WithXsrfToken(signedIn.GetXsrfToken()));
        Assert.Equal(HttpStatusCode.Found, logout.StatusCode);
        Assert.Null(jar.GetCookies(origin)[".AspNetCore.Cookies"]);
        Assert.NotNull(jar.GetCookies(origin)[".Inertia.State"]);
        foreach (Cookie cookie in jar.GetCookies(origin))
        {
            Assert.True(cookie.Secure);
            Assert.Equal(cookie.Name != "XSRF-TOKEN", cookie.HttpOnly);
        }
        using var home = await one.InertiaGetAsync("/page");
        Assert.True((bool?)(await home.PageAsync())["clearHistory"]);
        Assert.Null(jar.GetCookies(origin)[".Inertia.State"]);
    }

    internal static async Task<string> TokenAsync(HttpClient client)
    {
        using var response = await client.InertiaGetAsync("/page");
        return response.GetXsrfToken();
    }

    [Fact]
    public async Task Form_binding_endpoints_work_without_use_antiforgery()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        var token = await TokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/form-body") { Content = new FormUrlEncodedContent([new("name", "Ann")]) };
        request.WithXsrfToken(token);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Ann", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        // A plain HTML form post without the token (classic cross-site CSRF) is rejected too.
        using var forgedRequest = new HttpRequestMessage(HttpMethod.Post, "/form-body") { Content = new FormUrlEncodedContent([new("name", "Eve")]) };
        using var forged = await app.CreateClient().SendAsync(forgedRequest, TestContext.Current.CancellationToken);
        Assert.Equal(419, (int)forged.StatusCode);
    }

    [Fact]
    public async Task Endpoints_can_opt_out_and_safe_methods_are_never_validated()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.InertiaAsync(HttpMethod.Post, "/webhook")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.InertiaGetAsync("/page")).StatusCode);
    }

    [Fact]
    public async Task Should_validate_and_on_rejected_are_configurable()
    {
        await using var app = await ConformanceApp.StartAsync<CustomHost>();
        var client = app.CreateClient();

        // Exempted by the predicate.
        Assert.Equal(HttpStatusCode.OK, (await client.InertiaAsync(HttpMethod.Post, "/api/ping")).StatusCode);

        // Rejected with a redirect back and a flash message the next page renders.
        var rejected = await client.InertiaAsync(HttpMethod.Put, "/save", configure: r => r.Headers.Referrer = new Uri("http://localhost/page"));
        Assert.Equal(HttpStatusCode.SeeOther, rejected.StatusCode);
        Assert.Equal("http://localhost/page", rejected.Headers.Location!.ToString());
        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        Assert.Equal("The page expired, please try again.", (string?)page["flash"]!["error"]);
    }

    [Fact]
    public async Task The_cookie_follows_the_secure_policy()
    {
        await using var app = await ConformanceApp.StartAsync<CustomHost>();
        var response = await app.CreateClient().InertiaGetAsync("/page");
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("CSRF=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase); // plain http, policy Always
    }

    [Fact]
    public async Task The_cookie_is_essential_under_a_consent_policy()
    {
        await using var app = await ConformanceApp.StartAsync<ConsentHost>();
        var response = await app.CreateClient().InertiaGetAsync("/page");
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) => services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

        public static void MapRoutes(WebApplication app)
        {
            app.UseInertiaAntiforgery();
            app.MapGet("/page", () => Render("Page"));
            app.MapPost("/form-body", ([FromForm] string name) => Results.Text(name));
            app.MapPost("/webhook", () => Results.Text("ok")).DisableAntiforgery();
        }
    }

    public sealed class CustomHost : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) => services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

        public static void MapRoutes(WebApplication app)
        {
            app.UseInertiaAntiforgery(o =>
            {
                o.CookieName = "CSRF";
                o.SecurePolicy = CookieSecurePolicy.Always;
                o.ShouldValidate = context => !context.Request.Path.StartsWithSegments("/api");
                o.OnRejected = (_, _) => Back().WithFlash("error", "The page expired, please try again.");
            });
            app.MapGet("/page", () => Render("Page"));
            app.MapPost("/api/ping", () => Results.Text("pong"));
            app.MapPut("/save", () => Results.Text("saved"));
        }
    }

    public sealed class ConsentHost : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services)
        {
            services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
            services.Configure<CookiePolicyOptions>(o => o.CheckConsentNeeded = _ => true);
        }

        public static void MapRoutes(WebApplication app)
        {
            app.UseCookiePolicy();
            app.UseInertiaAntiforgery();
            app.MapGet("/page", () => Render("Page"));
        }
    }
}

/// <summary><see cref="XsrfCookieRefresh.Lazy"/>: a page load that holds a valid token keeps it.</summary>
public sealed class LazyXsrfCookieTests
{
    private static bool SetsToken(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));

    private static bool NoStore(HttpResponseMessage response) => response.Headers.CacheControl?.NoStore == true;

    [Fact]
    public async Task A_valid_token_is_kept_and_the_page_stays_cacheable()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        var token = await InertiaAntiforgeryTests.TokenAsync(client);

        var again = await client.InertiaGetAsync("/page");
        Assert.False(SetsToken(again));
        Assert.False(NoStore(again));
        // A browser navigation sends no X-XSRF-TOKEN header; the cookie is still checked.
        using var navigation = new HttpRequestMessage(HttpMethod.Get, "/page");
        navigation.Headers.Add("Accept", "text/html");
        var full = await client.SendAsync(navigation, TestContext.Current.CancellationToken);
        Assert.Contains("data-page", await full.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False(SetsToken(full));

        var saved = await client.InertiaAsync(HttpMethod.Post, "/save", configure: r => r.WithXsrfToken(token));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task A_token_for_another_user_is_replaced()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        var anonymous = await InertiaAntiforgeryTests.TokenAsync(client);

        // Signed in now: the anonymous token no longer validates, so the page load issues a new one.
        var signedIn = await client.InertiaGetAsync("/page", r => r.WithHeader("X-Test-User", "ann"));
        Assert.True(SetsToken(signedIn));
        var token = signedIn.GetXsrfToken();

        var stale = await client.InertiaAsync(HttpMethod.Post, "/save", configure: r => { r.WithHeader("X-Test-User", "ann"); r.WithXsrfToken(anonymous); });
        Assert.Equal(419, (int)stale.StatusCode);
        var fresh = await client.InertiaAsync(HttpMethod.Post, "/save", configure: r => { r.WithHeader("X-Test-User", "ann"); r.WithXsrfToken(token); });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task A_remembered_valid_pair_is_not_reused_for_another_user()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        await InertiaAntiforgeryTests.TokenAsync(client);
        // Validated once and remembered; the second load is answered from the memo.
        Assert.False(SetsToken(await client.InertiaGetAsync("/page")));
        Assert.False(SetsToken(await client.InertiaGetAsync("/page")));

        var ann = await client.InertiaGetAsync("/page", r => r.WithHeader("X-Test-User", "ann"));
        Assert.True(SetsToken(ann));
        Assert.False(SetsToken(await client.InertiaGetAsync("/page", r => r.WithHeader("X-Test-User", "ann"))));
        Assert.False(SetsToken(await client.InertiaGetAsync("/page", r => r.WithHeader("X-Test-User", "ann"))));

        // Ann's remembered pair says nothing about Bob.
        Assert.True(SetsToken(await client.InertiaGetAsync("/page", r => r.WithHeader("X-Test-User", "bob"))));
    }

    [Fact]
    public async Task A_request_to_an_endpoint_that_binds_no_form_gets_no_items()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var response = await app.CreateClient().GetStringAsync("/items", TestContext.Current.CancellationToken);
        Assert.Equal("none", response);
    }

    [Fact]
    public async Task Always_reissues_on_every_page_load()
    {
        await using var app = await ConformanceApp.StartAsync<InertiaAntiforgeryTests.Host>();
        var client = app.CreateClient();
        await InertiaAntiforgeryTests.TokenAsync(client);
        var again = await client.InertiaGetAsync("/page");
        Assert.True(SetsToken(again));
        Assert.True(NoStore(again));
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) => services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

        public static void MapRoutes(WebApplication app)
        {
            // Stands in for authentication: the token is bound to this user.
            app.Use((context, next) =>
            {
                if (context.Request.Headers["X-Test-User"].ToString() is { Length: > 0 } user)
                {
                    context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new(System.Security.Claims.ClaimTypes.Name, user)], "Test"));
                }

                return next(context);
            });
            app.UseInertiaAntiforgery(o => o.CookieRefresh = XsrfCookieRefresh.Lazy);
            app.MapGet("/page", () => Render("Page"));
            app.MapPost("/save", () => Results.Text("saved"));
            app.MapGet("/items", (HttpContext context) => Results.Text(context.Items.Count == 0 ? "none" : "some"));
        }
    }
}
