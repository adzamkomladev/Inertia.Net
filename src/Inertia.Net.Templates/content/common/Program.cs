#if (withPwa)
using Inertia.Net.Pwa;
#endif
using System.ComponentModel.DataAnnotations;
#if (withAuth)
using System.Security.Claims;
#endif
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
#if (withAuth || live == "sse")
using System.Threading.RateLimiting;
#endif
#if (withAuth)
using InertiaStarter;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
#else
using InertiaStarter;
#endif

var builder = WebApplication.CreateBuilder(args);
var mode = builder.Configuration["Security:CspMode"]?.ToLowerInvariant();
if (mode is not (null or "off" or "report" or "enforce"))
    throw new InvalidOperationException("Security:CspMode must be off, report or enforce.");
if (mode is not null && builder.Configuration["Security:ReportOnlyCsp"] is not null)
    throw new InvalidOperationException("Replace Security:ReportOnlyCsp with Security:CspMode before changing the policy.");
mode ??= builder.Configuration.GetValue<bool>("Security:ReportOnlyCsp") ? "report" : "off";
var useCsp = !builder.Environment.IsDevelopment() && mode != "off";
var cspHeader = mode == "enforce" ? "Content-Security-Policy" : "Content-Security-Policy-Report-Only";
var nonceKey = new object();
string DocumentNonce(HttpContext http)
{
    if (http.Items[nonceKey] is string existing) return existing;
    var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    http.Items[nonceKey] = nonce;
    return nonce;
}

Uri? reportUri = null;
if (useCsp && builder.Configuration["Security:CspReportUrl"] is { } destination &&
    (!Uri.TryCreate(destination, UriKind.Absolute, out reportUri) || reportUri.Scheme != Uri.UriSchemeHttps ||
     reportUri.UserInfo.Length != 0 || reportUri.Query.Length != 0 || reportUri.Fragment.Length != 0))
    throw new InvalidOperationException("Security:CspReportUrl must be an HTTPS URL without credentials, query or fragment.");
var readOnly = builder.Configuration.GetValue<bool>("Demo:ReadOnly");

// Props are serialized through the app's source-generated JSON context.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default));
builder.Services.AddValidation();
// CSRF: the Inertia client sends the XSRF-TOKEN cookie back as X-XSRF-TOKEN; UseInertiaAntiforgery() issues and validates it.
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);
builder.Services.AddResponseCompression();
builder.Services.AddSingleton<TodoStore>();
#if (withAuth)
// The demo account signs in only in Development: a published app starts with it switched off.
builder.Services.AddSingleton(new UserStore(demoEnabled: builder.Environment.IsDevelopment()));
// Cookie sign-in. UseInertiaRedirects(): an Inertia visit to a protected page is redirected to /login like a browser request
// (303 after a POST, PUT or DELETE), not answered with 401.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/login";
        o.UseInertiaRedirects();
#if (push)
        o.ExpireTimeSpan = DeviceStore.Lifetime;
        o.SlidingExpiration = false;
        o.Events.OnValidatePrincipal = context =>
        {
            if (context.Principal?.FindFirstValue("installation-session") is not { } owner || !DeviceStore.Active(owner))
                context.RejectPrincipal();
            return Task.CompletedTask;
        };
#endif
    });
builder.Services.AddAuthorization();
// At most 5 sign-in attempts a minute per client. Precognition requests (checking a field as you type) get their own allowance of 30 a
// minute, so typing doesn't use up sign-in attempts and validation can't be called without limit.
// Behind a reverse proxy every client has the proxy's address: configure forwarded headers first (README, "Deploying behind a proxy").
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy("login", http =>
    {
        var client = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        // The metadata check keeps the Precognition header from skipping the limit on an endpoint whose handler runs for it.
        return http.GetEndpoint()?.Metadata.GetMetadata<InertiaPrecognitionMetadata>() is not null && InertiaPrecognition.IsPrecognitive(http.Request)
            ? RateLimitPartition.GetSlidingWindowLimiter("validation:" + client,
                _ => new SlidingWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6 })
            : RateLimitPartition.GetFixedWindowLimiter("login:" + client,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) });
    });
    o.OnRejected = InertiaRateLimiting.OnRejected(); // back to the form, with flash.error
});
#endif
#if (live == "sse")
// Limit long-lived streams both per instance and per user (or trusted client address).
builder.Services.AddRateLimiter(o =>
{
    var streams = builder.Configuration.GetValue("Live:MaxStreams", 512);
    var perClient = builder.Configuration.GetValue("Live:MaxStreamsPerClient", 16);
    if (streams <= 0 || perClient <= 0) throw new InvalidOperationException("Live stream limits must be positive.");
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        http.Request.Path.StartsWithSegments("/inertia-live")
            ? RateLimitPartition.GetConcurrencyLimiter("streams", _ => new ConcurrencyLimiterOptions { PermitLimit = streams })
            : RateLimitPartition.GetNoLimiter("pages"));
    o.AddPolicy("streams", http =>
    {
        var client = http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } user
            ? "user:" + user : "address:" + http.Connection.RemoteIpAddress;
        return RateLimitPartition.GetConcurrencyLimiter(client, _ => new ConcurrencyLimiterOptions { PermitLimit = perClient });
    });
});
#endif
#if (anySsr)
if (builder.Configuration.GetValue<bool>("Security:RequireProductionSsr")) builder.Services.RequireProductionInertiaSsr();
#endif
builder.Services.AddInertia(o =>
{
    o.Share("appName", "InertiaStarter");
    if (useCsp) o.CspNonce = DocumentNonce;
    o.State.PreviousUrlPathOnly = true;
    o.SegmentLargeStrings = true;
    o.PageSizeBudgetBytes = 512 * 1024; // report oversized pages through inertia.page.over_budget
    o.Props.CacheMaxBytes = 16 * 1024 * 1024;
    o.Props.CacheMaxEntries = 10_000;
    o.Props.CacheAccountForOverhead = true;
#if (withAuth)
    // The signed-in user on every page (page.props.auth.user), typed in the generated SharedProps.
    o.Share("auth", http => new Auth(http.User.Identity?.IsAuthenticated == true
        ? new AuthUser(http.User.FindFirstValue(ClaimTypes.Name)!, http.User.FindFirstValue(ClaimTypes.Email)!)
        : null));
#endif
#if (framework == "react")
    o.Vite.PageModule = component => $"ClientApp/pages/{component}.tsx";
#elif (framework == "vue")
    o.Vite.PageModule = component => $"ClientApp/pages/{component}.vue";
#else
    o.Vite.PageModule = component => $"ClientApp/pages/{component}.svelte";
#endif
    o.AnswerReloadsFromOldVersions = true; // tabs opened before a deploy keep receiving live, polled and deferred props
    o.Vite.PreloadPageImports = true;
    o.Vite.Prefetch = VitePrefetch.Waterfall; // fetch the other pages' chunks once a page has loaded
    o.Vite.StartDevServer = true; // Development only: dotnet watch also runs the package's dev script (Vite) and stops it with the app
    // Development only: rendering a component without a page file fails fast, and ClientApp/types/inertia.d.ts (from these
    // C# types) and ClientApp/types/routes.ts (from the named endpoints below) are rewritten when the app starts.
    o.Pages.Directory = "ClientApp/pages";
    o.TypeScript.OutputPath = "ClientApp/types/inertia.d.ts";
    o.TypeScript.RoutesOutputPath = "ClientApp/types/routes.ts";
    o.TypeScript.AddGeneratedPages().FlashData<Flash>(); // every IInertiaPage record, listed at compile time
#if (nodeSsr)
    // Server-side rendering. While Vite runs in Development it renders the pages; otherwise the app starts `node ssr/ssr.js` (the
    // build script writes it) and supervises it. Without either, or when a render fails, the page renders on the client.
    o.Ssr.BundlePath = "ssr/ssr.js";
    var executable = builder.Configuration["Ssr:NodeExecutable"];
    o.Ssr.StrictConfiguration = executable is not null;
    o.Ssr.UseNodeProcess(node =>
    {
        node.InheritEnvironment = false;
        if (executable is not null) node.Executable = executable;
    });
#elseif (embeddedSsr)
    // Vite renders in Development. In production the embedded engine loads ssr/embedded.js.
    // Preferred mode renders on the client when no server render is available.
#if (quickJsSsr)
    o.Ssr.UseQuickJs();
#else
    o.Ssr.UseV8();
#endif
#endif
#if (anySsr)
    o.Ssr.ReduceLogDetails = !builder.Environment.IsDevelopment();
#if (!withAuth)
    o.Ssr.Cache.Duration = TimeSpan.FromMinutes(1);
    o.Ssr.Cache.MaxEntries = 4096;
    o.Ssr.Cache.AccountForOverhead = true;
#endif
#endif
});
#if (live == "sse")
// Live props over Server-Sent Events, for one app instance. Several instances need a backplane (Inertia.Net README, "Live props").
builder.Services.AddInertiaLive().AddSse(o =>
{
    o.MaxStreamLifetime = TimeSpan.FromMinutes(15);
    o.MaxQueuedEvents = builder.Configuration.GetValue("Live:MaxQueuedEvents", 256);
    o.MaxQueuedBytes = builder.Configuration.GetValue("Live:MaxQueuedBytes", 4L * 1024 * 1024);
    o.ReplayBufferBytes = builder.Configuration.GetValue("Live:ReplayBufferBytes", 4L * 1024 * 1024);
});
#elseif (live == "signalr")
// Live props over SignalR. Several instances need a backplane (Inertia.Net README, "Live props").
builder.Services.AddInertiaLive().AddSignalR(o =>
{
    o.MaxConnectionLifetime = TimeSpan.FromMinutes(15);
    o.MaxConnections = builder.Configuration.GetValue("Live:MaxConnections", 512);
    o.MaxConnectionsPerClient = builder.Configuration.GetValue("Live:MaxConnectionsPerClient", 16);
    o.MaxQueuedEvents = builder.Configuration.GetValue("Live:MaxQueuedEvents", 256);
    o.MaxQueuedBytes = builder.Configuration.GetValue("Live:MaxQueuedBytes", 4L * 1024 * 1024);
});
#endif
// Render the Error page for production navigation errors; Development keeps its diagnostics.
#if (withPwa)
#if (push)
builder.Services.AddSingleton<IPushSubscriptionStore, DeviceStore>();
builder.Services.AddInertiaPwaSqliteLimits(_ => DeviceStore.CreateConnection());
#endif
builder.Services.AddInertiaPwa(o =>
{
    o.Name = "InertiaStarter";
#if (pwa == "offline")
    o.EnableOffline();
#endif
#if (push)
    o.ExpectedLimitPolicy = builder.Configuration["Push:ExpectedLimitPolicy"];
    o.Partition = http => http.User.FindFirstValue("installation-session");
    var push = builder.Configuration.GetSection("Push");
    if (push["PublicKey"] != null) o.EnablePushNotifications(p =>
    {
        p.Subject = push["Subject"];
        p.PublicKey = push["PublicKey"];
        p.PrivateKey = push["PrivateKey"];
    });
#endif
});
#endif
builder.Services.AddInertiaErrorPages(o => o.IncludeSharedProps = false);
builder.Services.AddInertiaDevTools(); // the Inertia DevTools browser extension, in Development only

// Behind a proxy that terminates TLS, forward the client address and scheme (Inertia.Net README, "Deploying behind a proxy"):
// uncomment this and app.UseForwardedHeaders() below.
// builder.Services.Configure<ForwardedHeadersOptions>(o =>
// {
//     o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
//         | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
//     // o.KnownProxies / o.KnownIPNetworks: list your proxy, or headers from anyone else are ignored
// });

var app = builder.Build();

// app.UseForwardedHeaders(); // first, before anything that reads the scheme or the client address
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
    // Set headers as the response starts so error pages keep them too.
    app.Use((context, next) =>
    {
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpResponse)state).Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            return Task.CompletedTask;
        }, context.Response);
        return next(context);
    });
}

app.UseResponseCompression();
app.UseStaticFiles(new StaticFileOptions
{
    // Vite puts a content hash in every file name under build/assets, so browsers can keep them for good.
    OnPrepareResponse = c =>
    {
#if (withWorker)
        if (c.Context.Request.Path == "/sw.js") c.Context.Response.Headers.CacheControl = "no-cache";
#endif
        if (c.Context.Request.Path.StartsWithSegments("/build/assets"))
        {
            c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    },
});
if (useCsp)
{
    var endpoint = reportUri is null ? null : $"csp=\"{reportUri.AbsoluteUri}\"";
    var reportTo = endpoint is null ? "" : "; report-to csp";
    Task ApplyPolicy(object state)
    {
        var http = (HttpContext)state;
        if (http.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
        {
            var headers = http.Response.Headers;
            headers.CacheControl = "no-store";
            if (endpoint is not null) headers["Reporting-Endpoints"] = endpoint;
            headers[cspHeader] = $"script-src 'nonce-{DocumentNonce(http)}' 'strict-dynamic'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'{reportTo}";
        }
        return Task.CompletedTask;
    }
    Func<object, Task> apply = ApplyPolicy;
    app.Use((http, next) =>
    {
        http.Response.OnStarting(apply, http);
        return next(http);
    });
}
#if (withPwa)
app.MapInertiaPwa();
app.UseWhen(c => !c.IsInertiaPwaRequest(), pages =>
{
    pages.UseInertiaErrorPages();
    pages.UseInertia();
});
#if (withAuth)
app.UseAuthentication();
app.UseAuthorization();
#endif
#if (withAuth || live == "sse")
app.UseRateLimiter();
#endif
app.UseWhen(c => !c.IsInertiaPwaRequest(), pages => pages.UseInertiaAntiforgery());
#else
app.UseInertiaErrorPages(); // before UseInertia(): also handles unmatched routes and unhandled exceptions
app.UseInertia();
#if (withAuth)
app.UseAuthentication(); // after UseInertiaErrorPages(): a 403 renders the Error page
app.UseAuthorization();
#endif
#if (withAuth || live == "sse")
app.UseRateLimiter();
#endif
app.UseInertiaAntiforgery(); // after authentication, as the token is tied to the signed-in user
#endif
app.MapInertiaDevTools();
#if (live == "sse")
app.MapInertiaLiveSse().RequireRateLimiting("streams"); // the event stream at /inertia-live
#elseif (live == "signalr")
app.MapInertiaLiveHub(); // the hub at /inertia-live
#endif

// All these pages receive the shared props, including the signed-in user when authentication is enabled.
var pages = app.MapGroup("");
#if (withAuth)
pages.WithInertiaSensitive();
#endif
pages.MapInertia("/", HomePage.Component, new HomePage("Welcome to InertiaStarter, an Inertia.js app on ASP.NET Core.")).WithName("home");

// A named endpoint gets a typed function in ClientApp/types/routes.ts: routes.todos.index() is { url: '/todos', method: 'get' }.
pages.MapGet("/todos", (TodoStore todos) => Render(new TodosPage(
    readOnly,
#if (liveProps)
    readOnly ? Prop(todos.All) : Live(todos.All, AppEvents.TodosChanged), // reloaded in every open tab when another tab publishes TodosChanged
#else
    Prop(todos.All), // skip the list when the client requests only the deferred stats
#endif
    Defer(async ct =>
    {
        await Task.Delay(300, ct); // something slow: the page renders first, and the client loads this right after
        return todos.Stats();
    })))).WithName("todos.index");

// The demo list is public. Read-only deployments retain named routes and block handlers and live publishes.
var mutations = pages.MapGroup("");
if (readOnly) mutations.AddEndpointFilter(static (_, _) => ValueTask.FromResult<object?>(Results.StatusCode(403)));

// Invalid input never reaches the handler: the client gets a redirect back with the errors.
mutations.MapPost("/todos", IResult (HttpContext http, TodoStore todos, NewTodo input) =>
{
    if (!todos.TryAdd(input.Title!))
    {
        return Back("/todos").WithErrors(new Dictionary<string, string> { ["title"] = "The demo list is full. Delete a todo before adding another." });
    }

    http.Inertia().Flash("success", "Todo added");
    return Results.Redirect("/todos");
#if (liveProps)
}).WithInertiaValidation().WithName("todos.store").AddEndpointFilter(AppEvents.PublishTodosChanged);
#else
}).WithInertiaValidation().WithName("todos.store");
#endif

mutations.MapPatch("/todos/{id:int}/toggle", (TodoStore todos, int id) =>
{
    todos.Toggle(id);
    return Back("/todos");
#if (liveProps)
}).WithName("todos.toggle").AddEndpointFilter(AppEvents.PublishTodosChanged);
#else
}).WithName("todos.toggle");
#endif

mutations.MapDelete("/todos/{id:int}", (TodoStore todos, int id) =>
{
    todos.Remove(id);
    return Back("/todos").WithFlash("success", "Todo deleted");
#if (liveProps)
}).WithName("todos.destroy").AddEndpointFilter(AppEvents.PublishTodosChanged);
#else
}).WithName("todos.destroy");
#endif

#if (withAuth)
// The cookie handler sends signed-out visitors here with ?ReturnUrl=/the/page; the form posts it back.
pages.MapGet("/login", (string? returnUrl, UserStore users) => Render(new LoginPage(returnUrl, users.DemoEnabled))).WithName("login");

// WithInertiaPrecognition(): the form checks each field as you leave it, with the same validation as the submit.
pages.MapPost("/login", async (HttpContext http, UserStore users, LoginInput input) =>
{
    if (users.Find(input.Email!, input.Password!) is not { } user)
    {
        return Back("/login").WithErrors(new Dictionary<string, string> { ["email"] = "These credentials do not match our records." });
    }

    var identity = new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, UserStore.DemoId), new Claim(ClaimTypes.Name, user.Name), new Claim(ClaimTypes.Email, user.Email)], CookieAuthenticationDefaults.AuthenticationScheme);
#if (push)
    if (http.User.FindFirstValue("installation-session") is { } previous)
        DeviceStore.EndSession(previous);
    identity.AddClaim(new Claim("installation-session", DeviceStore.StartSession()));
#endif
    await http.SignInAsync(new ClaimsPrincipal(identity));

    // Only a path on this site: an absolute or protocol-relative URL here would be an open redirect.
    return Results.LocalRedirect(RedirectHttpResult.IsLocalUrl(input.ReturnUrl) ? input.ReturnUrl! : "/dashboard");
}).WithInertiaPrecognition().RequireRateLimiting("login").WithName("login.store");

pages.MapPost("/logout", async (HttpContext http) =>
{
#if (push)
    if (http.User.FindFirstValue("installation-session") is { } partition)
        DeviceStore.EndSession(partition);
#endif
    await http.SignOutAsync();
    http.Inertia().ClearHistory();
#if (liveProps)
    // Disconnect all tabs for this user. Private channels must check current membership on reconnect.
    if (http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId)
    {
        try
        {
            await http.RequestServices.GetRequiredService<IInertiaLive>().DisconnectAsync(userId);
        }
        catch (Exception)
        {
            app.Logger.LogWarning("Live disconnect failed after sign-out.");
        }
    }
#endif
    return Results.Redirect("/");
}).WithName("logout");

pages.MapGet("/dashboard", (HttpContext http) => Render(new DashboardPage(http.User.FindFirstValue(ClaimTypes.Name)!)))
    .RequireAuthorization().WithName("dashboard");

#endif
app.Run();

namespace InertiaStarter
{
    // A page record names its client component once: Render(new HomePage(...)) and o.TypeScript.Page<HomePage>() both use it.
    public sealed record HomePage(string Message) : IInertiaPage
    {
        public static string Component => "Home";
    }

    public sealed record Todo(int Id, string Title, bool Done);

    public sealed record TodoStats(int Total, int Done);

    /// <summary>The Todos/Index props. The attributes give both loaders result types in the generated TypeScript.</summary>
    public sealed record TodosPage(
        bool ReadOnly,
        [property: InertiaPropType(typeof(List<Todo>))] InertiaProp Todos,
        [property: InertiaPropType(typeof(TodoStats))] InertiaProp Stats) : IInertiaPage
    {
        public static string Component => "Todos/Index";
    }

#if (liveProps)
    public static class AppEvents
    {
        /// <summary>Published when the todo list changes. The Todos page's live <c>todos</c> prop listens for it.</summary>
        public static LiveEvent TodosChanged { get; } = new("TodosChanged", LiveChannel.Public("todos"));

        /// <summary>An endpoint filter that publishes <see cref="TodosChanged"/> after the handler, except to the tab that sent the request.</summary>
        public static async ValueTask<object?> PublishTodosChanged(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var result = await next(context);
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<IInertiaLive>()
                .PublishAsync(TodosChanged, exceptSocketId: http.InertiaRequest().SocketId, cancellationToken: http.RequestAborted);
            return result;
        }
    }
#endif

    /// <summary>The flash data the pages read (<c>page.flash</c>).</summary>
#if (withAuth)
    public sealed record Flash(string? Success, string? Error);
#else
    public sealed record Flash(string? Success);
#endif

    // Must be public: the AddValidation() source generator skips internal types.
    public sealed class NewTodo
    {
        [Required, StringLength(100)]
        public string? Title { get; set; }
    }

    /// <summary>In-memory demo list shared by every request, with room for 100 todos. Swap it for a database.</summary>
    public sealed class TodoStore
    {
        private const int Capacity = 100;
        private readonly Lock _lock = new();
        private readonly List<Todo> _todos = [new(1, "Read the Inertia.Net README", false), new(2, "Build something", false)];
        private int _nextId = 3;

        public List<Todo> All()
        {
            lock (_lock)
            {
                return [.. _todos];
            }
        }

        public TodoStats Stats()
        {
            lock (_lock)
            {
                return new TodoStats(_todos.Count, _todos.Count(t => t.Done));
            }
        }

        public bool TryAdd(string title)
        {
            lock (_lock)
            {
                if (_todos.Count >= Capacity) return false;
                _todos.Add(new Todo(_nextId++, title, false));
                return true;
            }
        }

        public void Toggle(int id)
        {
            lock (_lock)
            {
                var index = _todos.FindIndex(t => t.Id == id);
                if (index >= 0)
                {
                    _todos[index] = _todos[index] with { Done = !_todos[index].Done };
                }
            }
        }

        public void Remove(int id)
        {
            lock (_lock)
            {
                _todos.RemoveAll(t => t.Id == id);
            }
        }
    }

#if (withAuth)
    /// <summary>The login page. <c>DemoAccount</c> is true when the demo user can sign in (Development only).</summary>
    public sealed record LoginPage(string? ReturnUrl, bool DemoAccount) : IInertiaPage
    {
        public static string Component => "Auth/Login";
    }

    public sealed record DashboardPage(string Name) : IInertiaPage
    {
        public static string Component => "Dashboard";
    }

    /// <summary>The shared <c>auth</c> prop: the signed-in user, or null.</summary>
    public sealed record Auth(AuthUser? User);

    public sealed record AuthUser(string Name, string Email);

    public sealed class LoginInput
    {
        [Required, EmailAddress]
        public string? Email { get; set; }

        [Required]
        public string? Password { get; set; }

        /// <summary>Where to go after signing in: the page that sent the visitor to the login page.</summary>
        public string? ReturnUrl { get; set; }
    }

    /// <summary>
    /// One demo user (demo@example.com / password), accepted only when <c>demoEnabled</c> is true (Development). Swap it for
    /// ASP.NET Core Identity or your user database.
    /// </summary>
    public sealed class UserStore(bool demoEnabled)
    {
        // Replace this single demo account with the stable, tenant-scoped ID from your user store.
        public const string DemoId = "demo:1";
        private static readonly PasswordHasher<AuthUser> Hasher = new();
        private static readonly AuthUser Demo = new("Demo User", "demo@example.com");
        private readonly string _hash = Hasher.HashPassword(Demo, "password");

        public bool DemoEnabled => demoEnabled;

        public AuthUser? Find(string email, string password) =>
            demoEnabled
            && string.Equals(email, Demo.Email, StringComparison.OrdinalIgnoreCase)
            && Hasher.VerifyHashedPassword(Demo, _hash, password) != PasswordVerificationResult.Failed
                ? Demo
                : null;
    }

#endif
    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(HomePage))]
    [JsonSerializable(typeof(TodosPage))]
    [JsonSerializable(typeof(TodoStats))]
    [JsonSerializable(typeof(List<Todo>))]
    [JsonSerializable(typeof(Flash))]
    [JsonSerializable(typeof(NewTodo))]
#if (withAuth)
    [JsonSerializable(typeof(LoginPage))]
    [JsonSerializable(typeof(DashboardPage))]
    [JsonSerializable(typeof(Auth))]
    [JsonSerializable(typeof(LoginInput))]
#endif
    internal sealed partial class AppJsonContext : JsonSerializerContext;
}
