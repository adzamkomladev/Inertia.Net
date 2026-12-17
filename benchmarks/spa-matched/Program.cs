using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using Inertia.Net.HostingProbe;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

if (args is ["load", .. var options])
{
    await Bench.LoadUrlAsync(options);
    return;
}

var scenario = Environment.GetEnvironmentVariable("CASE")!;
var size = int.Parse(Environment.GetEnvironmentVariable("SIZE")!, CultureInfo.InvariantCulture);
var ef = scenario.StartsWith("ef-", StringComparison.Ordinal);
var lazy = scenario.EndsWith("-lazy", StringComparison.Ordinal);
var text = scenario.StartsWith("text", StringComparison.Ordinal) ? new string('x', size * 1024) : "";
var keys = new InertiaProps(size);
for (var i = 0; i < size; i++) keys["key" + i] = i;
var sql = new Commands();
long visits = 0, lists = 0, loaders = 0, failures = 0;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.SetMinimumLevel(LogLevel.Error);
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeJsonContext.Default));
builder.Services.AddInertia(o =>
{
    o.Version = "1";
    if (ef || scenario.StartsWith("rows-", StringComparison.Ordinal)) o.Share("appName", "Probe");
    if (ef) o.Share("auth", ctx => new Auth(ctx.User.Identity!.Name!));
#if SEGMENTATION
    o.SegmentLargeStrings = scenario == "text-segmented";
#endif
});
if (ef)
{
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
    builder.Services.AddAuthorization();
    builder.Services.AddDbContext<TodoDb>(o => o.UseSqlite(TodoStore.ConnectionString).AddInterceptors(sql));
}

var app = builder.Build();
app.UseInertia();
var outcomes = SsrOutcomes.Listen();
app.MapGet("/metrics", () => new
{
    pid = Environment.ProcessId, runtime = Environment.Version.ToString(), serverGc = System.Runtime.GCSettings.IsServerGC,
    allocated = GC.GetTotalAllocatedBytes(true), pause = GC.GetTotalPauseDuration().TotalMilliseconds,
    gen2 = GC.CollectionCount(2), ssr = outcomes.Values.Sum(), visits, lists, loaders, failures,
    listSql = sql.Lists, countSql = sql.Counts,
});
app.Use(async (http, next) =>
{
    if (http.Request.Path == "/todos")
    {
        Interlocked.Increment(ref visits);
        http.Response.OnStarting(() =>
        {
            if (http.Response.StatusCode != 200) Interlocked.Increment(ref failures);
            return Task.CompletedTask;
        });
    }

    await next(http);
});

if (ef)
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<TodoDb>();
        db.Database.EnsureCreated();
        db.Todos.AddRange(TodoStore.Seed());
        db.SaveChanges();
    }

    app.UseAuthentication();
    app.UseAuthorization();
    app.MapGet("/login", async (HttpContext http) =>
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Name, "ada@example.com")],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(new ClaimsPrincipal(identity));
        http.Response.StatusCode = 204;
    });
    app.MapGet("/todos", async (ClaimsPrincipal user, TodoDb db, CancellationToken token) =>
    {
        var id = int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
        var query = db.Todos.AsNoTracking().Where(t => t.UserId == id);
        Task<Todo[]> List(CancellationToken ct)
        {
            Interlocked.Increment(ref lists);
            return query.OrderBy(t => t.Id).ToArrayAsync(ct);
        }

        return Render("Todos/Index", new InertiaProps
        {
            ["todos"] = lazy ? Prop<Todo[]>(List) : await List(token),
            ["stats"] = Defer(ct =>
            {
                Interlocked.Increment(ref loaders);
                return query.CountAsync(ct);
            }),
        });
    }).RequireAuthorization();
}
else
{
    TodoRow[] Rows()
    {
        Interlocked.Increment(ref lists);
        return Data.Todos(size);
    }

    int Load()
    {
        Interlocked.Increment(ref loaders);
        return 25;
    }

    app.MapGet("/todos", (HttpContext http) =>
    {
        if (scenario == "validation") http.Inertia().WithErrors(new Dictionary<string, string> { ["email"] = "required" });
        var props = scenario switch
        {
            "keys" => keys,
            "nested" => new InertiaProps { ["data"] = keys },
            "text" or "text-segmented" => new InertiaProps { ["text"] = text },
            "deferred" => new InertiaProps { ["stats"] = Defer(Load, "sidebar"), ["other"] = Defer(Load) },
            "once" => new InertiaProps { ["plans"] = Once(Load) },
            "validation" => new InertiaProps { ["stats"] = Prop(Load), ["other"] = Prop(Load) },
            "live" => new InertiaProps { ["stats"] = Prop(Load).Live(new LiveEvent("Changed", LiveChannel.Public("todos"))), ["other"] = Prop(Load) },
            _ => new InertiaProps
            {
                ["auth"] = new Auth("ada@example.com"),
                ["todos"] = lazy ? Prop(Rows) : Rows(),
                ["pagination"] = new PageInfo(1, size, 1000),
                ["filters"] = new Filters("all", ""),
            },
        };
        return Render("Todos/Index", props);
    });
}

app.Run();

internal sealed class Commands : DbCommandInterceptor
{
    public long Lists, Counts;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref Counts);
        else Interlocked.Increment(ref Lists);
        return ValueTask.FromResult(result);
    }
}
