// Hosting cost of Inertia.Net next to a plain Minimal API that serves the same data: process RSS, requests per second and latency.
// `serve` runs one server (PROBE_MODE=plain, inertia, or todo: a small todo app with cookie sign-in and SQLite); `bench` drives published JIT and Native AOT builds of it from a separate
// process over raw keep-alive sockets. eng/hosting-probe.sh publishes both builds and pins server and client to separate CPUs.
// `load <url>` drives one URL of any server and prints a JSON line (benchmarks/frameworks/run.sh).
// PROBE_MODE=ssr serves the React pages in ClientApp. The managed Node.js and Bun probe also accepts external and embedded
// renderers for the matched SSR comparison. /__metrics reports GC counters and SSR outcomes. PROBE_PROP_METRICS=1 also listens to every
// Inertia.Net instrument (as AddMeter(InertiaDiagnostics.MeterName) or dotnet-counters do), with callbacks that do nothing.
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Inertia.Net.HostingProbe;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

if (args is ["bench", var jitDll, var aotBinary, var output, .. var rest])
{
    await Bench.RunAsync(jitDll, aotBinary, output, rest);
    return;
}

if (args is ["load", .. var loadOptions])
{
    await Bench.LoadUrlAsync(loadOptions);
    return;
}

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
if (Environment.GetEnvironmentVariable("PROBE_LOG") != "1") builder.Logging.ClearProviders();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeJsonContext.Default));
var mode = Environment.GetEnvironmentVariable("PROBE_MODE");
var todo = mode == "todo";
var ssrPages = mode == "ssr";
var commonBundle = Environment.GetEnvironmentVariable("PROBE_SSR_COMMON_BUNDLE") == "1";
var inertia = mode == "inertia" || todo || ssrPages;
using var propMetrics = inertia && Environment.GetEnvironmentVariable("PROBE_PROP_METRICS") == "1" ? AllMetrics.Listen() : null;
if (inertia)
{
    builder.Services.AddInertia(o =>
    {
        o.Version = "1";
        o.Share("appName", "Probe");
        if (todo)
        {
            o.Share("auth", ctx => new Auth(ctx.User.Identity?.Name ?? ""));
        }
        else if (ssrPages)
        {
            o.RootView = "ssr.html";
            var runtime = Environment.GetEnvironmentVariable("PROBE_SSR") ?? "off";
            var port = int.Parse(Environment.GetEnvironmentVariable("PROBE_SSR_PORT") ?? "13714", System.Globalization.CultureInfo.InvariantCulture);
            var workers = int.TryParse(Environment.GetEnvironmentVariable("PROBE_SSR_WORKERS"), out var configuredWorkers) && configuredWorkers > 0
                ? configuredWorkers
                : 1;
            if (workers > 64) throw new InvalidOperationException("PROBE_SSR_WORKERS must be between 1 and 64.");
            var preferred = Environment.GetEnvironmentVariable("PROBE_SSR_PREFERRED") == "1";
            o.Ssr.Mode = runtime == "off" ? SsrMode.Disabled : preferred ? SsrMode.Preferred : SsrMode.Required;
            o.Ssr.WorkerWarmupPath = Environment.GetEnvironmentVariable("PROBE_SSR_WORKER_WARMUP_PATH");
            o.Ssr.Cache.RenderBehind = Environment.GetEnvironmentVariable("PROBE_SSR_RENDER_BEHIND") == "1";
            o.Ssr.Concurrency.MaxActive = int.TryParse(Environment.GetEnvironmentVariable("PROBE_SSR_MAX_ACTIVE"), out var maxActive) ? maxActive : workers;
            if (Environment.GetEnvironmentVariable("PROBE_SSR_ADAPTIVE") == "1")
            {
                if (runtime is not ("quickjs" or "v8")) throw new InvalidOperationException("Adaptive sizing requires an embedded renderer.");
                o.Ssr.ExperimentalAdaptivePool = new SsrAdaptivePoolOptions
                {
                    MaxWorkers = workers,
                    IdleTimeout = TimeSpan.FromSeconds(5),
                    Cooldown = TimeSpan.FromSeconds(1),
                };
            }
            switch (runtime)
            {
                case "off":
                    break;
                case "node":
                case "bun":
                    o.Ssr.UseNodeProcess(n =>
                    {
                        n.Executable = runtime;
                        n.BasePort = port;
                        n.Instances = workers;
                        if (commonBundle) n.BundlePath = "ssr-embedded.mjs";
                    });
                    break;
                case "external":
                    for (var i = 0; i < workers; i++)
                    {
                        o.Ssr.Urls.Add($"http://127.0.0.1:{port + i}");
                    }

                    break;
#if HOSTING_PROBE_EMBEDDED_SSR
                case "quickjs":
                    o.Ssr.UseQuickJs(q => q.Workers = workers);
                    break;
                case "v8":
                    o.Ssr.UseV8(v => v.Workers = workers);
                    break;
#endif
                default:
                    throw new InvalidOperationException($"Unknown PROBE_SSR renderer '{runtime}'.");
            }

            var cache = Environment.GetEnvironmentVariable("PROBE_SSR_CACHE");
            if (cache is "1" or "prewarm") o.Ssr.Cache.Duration = TimeSpan.FromHours(1);
            if (cache == "prewarm")
            {
                if (Environment.GetEnvironmentVariable("PROBE_SSR_PREWARM_PATH") is { } path)
                {
                    o.Ssr.Cache.PrewarmPaths.Add(path);
                }
                else
                {
                    o.Ssr.Cache.PrewarmPaths.Add("/");
                    o.Ssr.Cache.PrewarmPaths.Add("/todos");
                }
            }

            // Saturation runs queue more than one render per embedded worker; a longer timeout measures throughput instead
            // of the default fast fallback. Sequential latency runs never queue, so this does not change their behavior.
            if (int.TryParse(Environment.GetEnvironmentVariable("PROBE_SSR_QUEUE_TIMEOUT_MS"), out var queueTimeoutMs))
            {
                o.Ssr.Concurrency.QueueTimeout = TimeSpan.FromMilliseconds(queueTimeoutMs);
            }
        }
        else
        {
            o.Share("auth", new Auth("ada@example.com"));
        }
    });
}

if (todo)
{
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => o.UseInertiaRedirects());
    builder.Services.AddAuthorization();
    TodoStore.Add(builder.Services);
}

var app = builder.Build();
app.MapGet("/healthz", () => "ok");
if (todo)
{
    app.UseInertia();
    app.UseAuthentication();
    app.UseAuthorization();
    // Signs in user 1 without a form, so the load client can pick up the auth cookie with one request.
    app.MapGet("/probe-login", async (HttpContext http) =>
    {
        var user = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Name, "ada@example.com")], CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(new ClaimsPrincipal(user));
        http.Response.StatusCode = StatusCodes.Status204NoContent;
    });
    // ClaimsPrincipal as well as HttpContext: a lambda taking only HttpContext and returning a Task binds to the RequestDelegate
    // overload, which discards the returned result.
    app.MapGet("/todos", async (ClaimsPrincipal user, HttpContext http) =>
        Render("Todos/Index", new InertiaProps { ["todos"] = await TodoStore.ForUserAsync(http.RequestServices, int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, System.Globalization.CultureInfo.InvariantCulture)) }))
        .RequireAuthorization();
}
else if (ssrPages)
{
    app.UseInertia();
    var outcomes = SsrOutcomes.Listen();
    var prewarmCompleted = 0;
    if (Environment.GetEnvironmentVariable("PROBE_SSR_CACHE") == "prewarm")
    {
        app.Use((http, next) =>
        {
            if (http.Request.Headers["X-Inertia-Prewarm"] == "1")
            {
                http.Response.OnCompleted(() =>
                {
                    Interlocked.Increment(ref prewarmCompleted);
                    return Task.CompletedTask;
                });
            }

            return next(http);
        });
    }

    app.MapGet("/__metrics", () => new ProbeMetrics(GC.GetTotalAllocatedBytes(), GC.GetTotalPauseDuration().TotalMilliseconds,
        GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), new Dictionary<string, long>(outcomes),
        Volatile.Read(ref prewarmCompleted)));
    app.MapGet("/", () => Render("Home", new InertiaProps { ["features"] = Data.Features() }));
    app.MapGet("/todos", (int? perPage) =>
    {
        var count = Math.Clamp(perPage ?? 25, 1, commonBundle ? 1000 : 100);
        return Render("Todos/Index", new InertiaProps
        {
            ["auth"] = new Auth("ada@example.com"),
            ["todos"] = Data.Todos(count),
            ["pagination"] = new PageInfo(1, count, 1000),
            ["filters"] = new Filters("all", ""),
        });
    });
}
else if (inertia)
{
    app.UseInertia();
    // One route answers both: the first visit gets HTML, an Inertia visit (X-Inertia: true) gets the page JSON.
    app.MapGet("/users", () => Render("Users/Index", new InertiaProps { ["users"] = Data.Users() }));
}
else
{
    // What an app without Inertia serves for the same screen: a JSON API, and an HTML shell with the data embedded in it.
    app.MapGet("/api/users", () => Results.Json(Data.Page(), ProbeJsonContext.Default.UsersPage));
    app.MapGet("/users", () => Results.Text(
        string.Concat(Data.HtmlStart, JsonSerializer.Serialize(Data.Page(), ProbeJsonContext.Default.UsersPage), Data.HtmlEnd),
        "text/html; charset=utf-8"));
}

app.Run();

namespace Inertia.Net.HostingProbe
{
    public sealed record User(int Id, string Name, string Email, DateTime CreatedAt, bool Admin);

    public sealed record Auth(string Email);

    public sealed record UsersPage(string AppName, Auth Auth, User[] Users);

    public sealed record TodoRow(int Id, string Title, string Note, bool Done, string[] Tags, string Assignee, DateTime DueAt, int Priority, int Progress);

    /// <summary>One <c>load</c> run: latency in ms, server CPU µs per request and peak memory in MB (0 without --cgroup).</summary>
    public sealed record LoadReport(double Rps, double P50Ms, double P95Ms, double P99Ms, double P999Ms, long Errors, double CpuMicrosPerRequest, double PeakMb,
        long Completed, double Seconds, long TotalResponses);

    public sealed record PageInfo(int Page, int PerPage, int Total);

    public sealed record Filters(string Status, string Search);

    public sealed record Feature(string Title, string Body);

    /// <summary>The /__metrics answer: GC counters since startup, and inertia.ssr.outcomes counts by "outcome/reason".</summary>
    public sealed record ProbeMetrics(long AllocatedBytes, double GcPauseMs, int Gen0, int Gen1, int Gen2, Dictionary<string, long> SsrOutcomes, int PrewarmCompleted);

    internal static class AllMetrics
    {
        public static MeterListener Listen()
        {
            var listener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == InertiaDiagnostics.MeterName) l.EnableMeasurementEvents(instrument);
                },
            };
            listener.SetMeasurementEventCallback<long>(static (_, _, _, _) => { });
            listener.SetMeasurementEventCallback<double>(static (_, _, _, _) => { });
            listener.SetMeasurementEventCallback<int>(static (_, _, _, _) => { });
            listener.Start();
            return listener;
        }
    }

    internal static class SsrOutcomes
    {
        // Counts every inertia.ssr.outcomes measurement, so the bench can tell a server-rendered response from a fallback.
        // Held for the life of the process: disposing it would stop the counts.
        private static MeterListener? s_listener;

        public static ConcurrentDictionary<string, long> Listen()
        {
            var counts = new ConcurrentDictionary<string, long>();
            var workers = Environment.GetEnvironmentVariable("PROBE_SSR_WORKER_METRICS") == "1";
            var listener = s_listener = new MeterListener
            {
                InstrumentPublished = (instrument, l) =>
                {
                    if (instrument.Meter.Name == InertiaDiagnostics.MeterName && instrument.Name == "inertia.ssr.outcomes") l.EnableMeasurementEvents(instrument);
                    if (workers && instrument.Name is ("inertia.ssr.queue.duration" or "inertia.ssr.worker.events"))
                        l.EnableMeasurementEvents(instrument);
                },
            };
            listener.SetMeasurementEventCallback<double>((_, seconds, _, _) =>
            {
                counts.AddOrUpdate("queue/ns", (long)(seconds * 1e9), (_, total) => total + (long)(seconds * 1e9));
                counts.AddOrUpdate("queue/count", 1, static (_, total) => total + 1);
                if (seconds >= 0.001) counts.AddOrUpdate("queue/over1ms", 1, static (_, total) => total + 1);
            });
            listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                string? outcome = null, reason = null;
                foreach (var tag in tags)
                {
                    if (instrument.Name == "inertia.ssr.worker.events" && tag.Key == "outcome")
                    {
                        counts.AddOrUpdate($"worker/{tag.Value}", value, (_, total) => total + value);
                        return;
                    }
                    if (tag.Key == "inertia.ssr.outcome") outcome = tag.Value as string;
                    else if (tag.Key == "inertia.ssr.reason") reason = tag.Value as string;
                }

                counts.AddOrUpdate($"{outcome}/{reason}", value, (_, total) => total + value);
            });
            listener.Start();
            return counts;
        }
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(User[]))]
    [JsonSerializable(typeof(Auth))]
    [JsonSerializable(typeof(UsersPage))]
    [JsonSerializable(typeof(Todo[]))]
    [JsonSerializable(typeof(TodoRow[]))]
    [JsonSerializable(typeof(PageInfo))]
    [JsonSerializable(typeof(Filters))]
    [JsonSerializable(typeof(Feature[]))]
    [JsonSerializable(typeof(ProbeMetrics))]
    [JsonSerializable(typeof(LoadReport))]
    internal sealed partial class ProbeJsonContext : JsonSerializerContext;

    internal static class Data
    {
        public const string HtmlStart = "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n  <meta charset=\"utf-8\">\n  <title>Users</title>\n</head>\n<body>\n  <script data-page=\"app\" type=\"application/json\">";
        public const string HtmlEnd = "</script><div id=\"app\"></div>\n</body>\n</html>\n";

        private static readonly DateTime Created = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // Built per request, as a handler that queries its data would.
        public static User[] Users()
        {
            var users = new User[25];
            for (var i = 0; i < users.Length; i++)
            {
                users[i] = new User(i + 1, "User " + (i + 1), $"user{i + 1}@example.com", Created.AddDays(i), i % 5 == 0);
            }

            return users;
        }

        public static UsersPage Page() => new("Probe", new Auth("ada@example.com"), Users());

        private static readonly string[] TagNames = ["home", "work", "errand", "urgent", "later", "team"];
        private static readonly string[] People = ["ada", "grace", "linus", "barbara", "dennis"];

        public static TodoRow[] Todos(int count)
        {
            var todos = new TodoRow[count];
            for (var i = 0; i < todos.Length; i++)
            {
                todos[i] = new TodoRow(i + 1, "Todo " + (i + 1), $"Notes for todo {i + 1}: check the details before the due date.", i % 3 == 0,
                    [TagNames[i % 6], TagNames[(i + 1) % 6], TagNames[(i + 2) % 6]], People[i % 5], Created.AddDays(i), i % 3, i * 7 % 101);
            }

            return todos;
        }

        public static Feature[] Features() =>
        [
            new("Lists", "Group todos by project, tag and due date."),
            new("Reports", "See what got done this week and what slipped."),
            new("Teams", "Share lists and assign todos to people."),
        ];
    }
}
