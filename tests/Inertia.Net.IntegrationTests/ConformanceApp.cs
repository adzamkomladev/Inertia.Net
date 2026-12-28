using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net.IntegrationTests;

/// <summary>
/// A framework host (Minimal API, MVC, FastEndpoints) that implements the route contract documented on
/// <see cref="ProtocolConformanceTests{THost}"/>.
/// </summary>
public interface IConformanceHost
{
    /// <summary>Adds the framework's services (e.g. <c>AddValidation()</c>, <c>AddControllers()</c>).</summary>
    static abstract void ConfigureServices(IServiceCollection services);

    /// <summary>Maps the route contract. Called after <c>UseInertia()</c>.</summary>
    static abstract void MapRoutes(WebApplication app);

    /// <summary>True when the host needs <c>app.UseSession()</c> before <c>UseInertia()</c> (it registers the session services itself).</summary>
    static virtual bool UsesSession => false;

    /// <summary>False for hosts whose state store is not the <c>.Inertia.State</c> cookie (the suite then skips the cookie-specific assertions).</summary>
    static virtual bool StateInCookie => true;
}

/// <summary>Counts handler invocations, so tests can prove a handler did not run.</summary>
/// <summary>A page record that names its component, rendered by every host at <c>/typed/{id:int}</c> (named <c>typed.show</c>).</summary>
public sealed record TypedHostPage(int Id) : IInertiaPage
{
    public static string Component => "Typed/Show";
}

/// <summary>The body of <c>POST /typed</c> (named <c>typed.store</c>) on every host.</summary>
public sealed record TypedData(int Total);

public sealed class TypedStoreInput
{
    public int Id { get; set; }

    public string? Title { get; set; }
}

/// <summary>Signs in the demo user for the cookie authentication tests (<c>POST /sign-in?role=...</c>).</summary>
public static class AuthRoutes
{
    public static Task SignInAsync(HttpContext context)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "ada") };
        if (context.Request.Query["role"].ToString() is { Length: > 0 } role)
        {
            claims.Add(new(ClaimTypes.Role, role));
        }

        return context.SignInAsync("Cookies", new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")));
    }
}

public sealed class ConformanceCounters
{
    private int _page;
    private int _submissions;

    public int Page => Volatile.Read(ref _page);
    public int Submissions => Volatile.Read(ref _submissions);

    public void HitPage() => Interlocked.Increment(ref _page);
    public void Submit() => Interlocked.Increment(ref _submissions);
}

/// <summary>Variations of the test app.</summary>
public sealed record ConformanceSetup
{
    public Action<InertiaOptions>? Inertia { get; init; }

    public bool UseSession { get; init; }

    public string? PathBase { get; init; }

    public string EnvironmentName { get; init; } = Environments.Production;

    /// <summary>Calls <c>UseInertiaErrorPages()</c> before <c>UseInertia()</c> (register them with <see cref="Services"/>).</summary>
    public bool UseErrorPages { get; init; }

    /// <summary>Middleware added right after <c>UseInertia()</c>.</summary>
    public Action<WebApplication>? Middleware { get; init; }

    /// <summary>Runs after the host's services, e.g. to replace the SSR HTTP handler.</summary>
    public Action<IServiceCollection>? Services { get; init; }
}

/// <summary>A started TestServer app for one <see cref="IConformanceHost"/>.</summary>
public sealed class ConformanceApp : IAsyncDisposable
{
    private static readonly string ContentRoot = CreateContentRoot();

    private ConformanceApp(WebApplication app)
    {
        App = app;
        Server = app.GetTestServer();
        Counters = app.Services.GetRequiredService<ConformanceCounters>();
    }

    public WebApplication App { get; }

    public TestServer Server { get; }

    public ConformanceCounters Counters { get; }

    public static async Task<ConformanceApp> StartAsync<THost>(ConformanceSetup? setup = null)
        where THost : IConformanceHost
    {
        setup ??= new ConformanceSetup();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = ContentRoot, EnvironmentName = setup.EnvironmentName });
        builder.WebHost.UseTestServer();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton<ConformanceCounters>();
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddInertia(o =>
        {
            o.Pagination.DefaultPerPage = 10;
            setup.Inertia?.Invoke(o);
        });
        if (setup.UseSession)
        {
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession();
            builder.Services.Configure<InertiaOptions>(o => o.State.UseSession());
        }

        THost.ConfigureServices(builder.Services);
        setup.Services?.Invoke(builder.Services);
        var app = builder.Build();
        if (setup.PathBase is { } pathBase)
        {
            app.UsePathBase(pathBase);
        }

        if (setup.UseSession || THost.UsesSession)
        {
            app.UseSession();
        }

        if (setup.UseErrorPages)
        {
            app.UseInertiaErrorPages();
        }

        app.UseInertia();
        setup.Middleware?.Invoke(app);
        if (app.Services.GetService<IAuthenticationSchemeProvider>() is not null)
        {
            // After the error pages, so a 403 from authorization renders the error component (WebApplication would add them first).
            app.UseAuthentication();
            app.UseAuthorization();
        }

        app.MapGet("/background", () => TypedResults.Ok(12)).WithoutInertiaState();
        app.MapGet("/background/redirect", (HttpContext http) =>
        {
            http.Inertia().Flash("success", "Replacement");
            return Results.Redirect("/page");
        }).WithoutInertiaState();
        THost.MapRoutes(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new ConformanceApp(app);
    }

    /// <summary>A client that keeps cookies (one browser) and does not follow redirects.</summary>
    public HttpClient CreateClient() =>
        new(new CookieContainerHandler { InnerHandler = Server.CreateHandler() }) { BaseAddress = Server.BaseAddress };

    public async ValueTask DisposeAsync()
    {
        await App.StopAsync();
        await App.DisposeAsync();
    }

    private static string CreateContentRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "inertia-conformance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "app.html"), "<!DOCTYPE html><html><head>@inertiaHead</head><body>@inertia</body></html>");
        return root;
    }
}

/// <summary>Request helpers mimicking the Inertia client.</summary>
public static class InertiaClientExtensions
{
    public static Task<HttpResponseMessage> InertiaAsync(this HttpClient client, HttpMethod method, string url, object? json = null, Action<HttpRequestMessage>? configure = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(InertiaHeaders.Inertia, "true");
        request.Headers.Add("Accept", "text/html, application/xhtml+xml");
        if (json is not null)
        {
            request.Content = JsonContent.Create(json);
        }

        configure?.Invoke(request);
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static Task<HttpResponseMessage> InertiaGetAsync(this HttpClient client, string url, Action<HttpRequestMessage>? configure = null) =>
        client.InertiaAsync(HttpMethod.Get, url, configure: configure);

    public static async Task<JsonObject> PageAsync(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (!body.StartsWith('{'))
        {
            const string open = "type=\"application/json\">";
            var start = body.IndexOf(open, StringComparison.Ordinal) + open.Length;
            body = body[start..body.IndexOf("</script>", start, StringComparison.Ordinal)];
        }

        return JsonNode.Parse(body)!.AsObject();
    }

    public static string? Header(this HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values) ? string.Join(", ", values) : null;

    public static void WithHeader(this HttpRequestMessage request, string name, string value) => request.Headers.TryAddWithoutValidation(name, value);
}

/// <summary>Stands in for the SSR server behind the <c>Inertia.Net.Ssr</c> HTTP client: renders a fixed body, or refuses connections.</summary>
public sealed class FakeSsrServer : HttpMessageHandler
{
    public const string Body = "<div data-server-rendered=\"true\" id=\"app\">ssr</div>";

    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public bool Down { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (Down)
        {
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
        }

        var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["head"] = Array.Empty<string>(), ["body"] = Body });
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }
}

/// <summary>The <c>/live</c> page of the route contract, shared by every host.</summary>
public static class LivePage
{
    public static readonly LiveEvent OrderUpdated = new("OrderUpdated", LiveChannel.Private("orders.1"));

    public static readonly LiveEvent StatsChanged = new("StatsChanged", LiveChannel.Public("stats"));

    /// <summary>The shared live prop (<c>bell</c>), shared by the handler before it renders.</summary>
    public static InertiaProp Bell() => Prop(() => 3).Live(new LiveEvent("Notified", LiveChannel.Private("users.1")));

    /// <summary>The page props; <c>socket</c> echoes <see cref="InertiaRequest.SocketId"/>.</summary>
    public static InertiaProps Props(string? socketId) => new()
    {
        ["order"] = Prop(() => "order").Live(OrderUpdated),
        ["stats"] = Defer(() => "stats").Live(StatsChanged),
        ["history"] = Optional(() => "history").Live(OrderUpdated),
        ["feed"] = Prop(() => "feed").Live(StatsChanged).Throttle(TimeSpan.FromMilliseconds(500)),
        ["flaky"] = Prop<string>(() => throw new InvalidOperationException("down")).Rescue().Live(OrderUpdated),
        ["socket"] = socketId,
    };
}

/// <summary>Pagination fixtures shared by every conformance host.</summary>
public static class PagedPage
{
    private static readonly int[] Items = Enumerable.Range(1, 25).ToArray();

    public static async Task<InertiaProps> OffsetAsync(PageRequest request, bool scroll, CancellationToken ct)
    {
        var page = await Pagination.PaginateAsync(request,
            (skip, take, _) => Task.FromResult<IReadOnlyList<int>>(Items.Skip(skip).Take(take).ToArray()),
            _ => Task.FromResult(25L), ct: ct);
        return new InertiaProps { ["posts"] = scroll ? Scroll(page) : page, ["other"] = "unchanged" };
    }

    public static async Task<InertiaProps> CursorAsync(CursorRequest request, CancellationToken ct)
    {
        var page = await Pagination.PaginateAsync<int, int>(request, i => i, (cursor, take, _) =>
        {
            IEnumerable<int> rows = Items;
            if (cursor is { Direction: CursorDirection.After } after)
            {
                rows = rows.Where(i => i > after.Value);
            }
            else if (cursor is { Direction: CursorDirection.Before } before)
            {
                rows = rows.Where(i => i < before.Value).Reverse();
            }

            return Task.FromResult<IReadOnlyList<int>>(rows.Take(take).ToArray());
        }, ct: ct);
        return new InertiaProps { ["posts"] = Scroll(page), ["other"] = "unchanged" };
    }
}
