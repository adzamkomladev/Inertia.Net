// Startup / at-rest probe. PROBE_MODE=plain|inertia. PROBE_T0 = spawn time (CLOCK_MONOTONIC ns, same clock as Stopwatch on Linux).
// Prints one "PHASES ..." line at ApplicationStarted with ms since spawn and JIT counts per phase; /__stats reports at-rest counters.
using System.Diagnostics;
using System.Runtime;
using System.Text.Json;
using System.Text.Json.Serialization;
using StartupProbe;

var t0 = long.Parse(Environment.GetEnvironmentVariable("PROBE_T0") ?? "0");
var marks = new List<string>();
void Mark(string name)
{
    var ms = t0 == 0 ? 0 : (Stopwatch.GetTimestamp() - t0) / 1e6;
    marks.Add(FormattableString.Invariant($"{name}={ms:F1}/{System.Runtime.JitInfo.GetCompiledMethodCount()}/{System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds:F1}"));
}
Mark("main");
if (Environment.GetEnvironmentVariable("PROBE_ASMTRACE") == "1")
{
    AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
    {
        var frames = new StackTrace(1, false).GetFrames().Select(f => f.GetMethod()).Where(m => m?.DeclaringType?.Namespace?.StartsWith("Inertia", StringComparison.Ordinal) == true || m?.DeclaringType?.Name.Contains("Program", StringComparison.Ordinal) == true)
            .Select(m => m!.DeclaringType!.Name + "." + m.Name).Take(3);
        Console.Error.WriteLine($"ASM {e.LoadedAssembly.GetName().Name} <- {string.Join(" < ", frames)}");
    };
}
var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ProbeJsonContext.Default));
Mark("builder");
var inertia = Environment.GetEnvironmentVariable("PROBE_MODE") == "inertia";
#if !NO_INERTIA
if (inertia)
{
    builder.Services.AddInertia(o =>
    {
        o.Version = "1";
        o.Share("appName", "Probe");
        o.Share("auth", new Auth("ada@example.com"));
    });
}
#endif
#if !NO_INERTIA
if (Environment.GetEnvironmentVariable("PROBE_DP") == "1") builder.Services.AddDataProtection();
if (Environment.GetEnvironmentVariable("PROBE_NODPHS") == "1")
{
    // Attribution only: drop the data protection hosted service that loads the key ring at startup.
    for (var i = builder.Services.Count - 1; i >= 0; i--)
        if (builder.Services[i].ImplementationType?.Name == "DataProtectionHostedService") builder.Services.RemoveAt(i);
}
#endif
#if PLAIN_DEPS
// AOT attribution only: the framework services AddInertia registers, without Inertia itself.
builder.Services.AddDataProtection();
builder.Services.AddHttpClient("x");
builder.Services.AddMemoryCache();
builder.Services.AddMetrics();
#endif
Mark("services");
var app = builder.Build();
Mark("build");
app.MapGet("/healthz", () => "ok");
app.MapGet("/__stats", () =>
{
    var gc = GC.GetGCMemoryInfo();
    return new Stats(GC.GetTotalMemory(false), gc.HeapSizeBytes, gc.TotalCommittedBytes, AppDomain.CurrentDomain.GetAssemblies().Length,
        Timer.ActiveCount, ThreadPool.ThreadCount, System.Runtime.JitInfo.GetCompiledMethodCount(), System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds,
        GC.GetTotalAllocatedBytes(), string.Join(",", AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).Order()));
});
#if !NO_INERTIA
if (inertia)
{
    app.UseInertia();
    app.MapGet("/users", () => Render("Users/Index", new InertiaProps { ["users"] = Data.Users() }));
}
else
#endif
{
    app.MapGet("/api/users", () => Results.Json(Data.Page(), ProbeJsonContext.Default.UsersPage));
    app.MapGet("/users", () => Results.Text(
        string.Concat(Data.HtmlStart, JsonSerializer.Serialize(Data.Page(), ProbeJsonContext.Default.UsersPage), Data.HtmlEnd),
        "text/html; charset=utf-8"));
}
Mark("pipeline");
app.Lifetime.ApplicationStarted.Register(() =>
{
    Mark("started");
    Console.WriteLine("PHASES " + string.Join(" ", marks));
    Console.Out.Flush();
});
app.Run();

namespace StartupProbe
{
    public sealed record User(int Id, string Name, string Email, DateTime CreatedAt, bool Admin);
    public sealed record Auth(string Email);
    public sealed record UsersPage(string AppName, Auth Auth, User[] Users);
    public sealed record Stats(long ManagedHeap, long GcHeapSize, long GcCommitted, int Assemblies, long Timers, int PoolThreads, long JitMethods, double JitMs, long Allocated, string AssemblyNames);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(User[]))]
    [JsonSerializable(typeof(Auth))]
    [JsonSerializable(typeof(UsersPage))]
    [JsonSerializable(typeof(Stats))]
    internal sealed partial class ProbeJsonContext : JsonSerializerContext;

    internal static class Data
    {
        public const string HtmlStart = "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n  <meta charset=\"utf-8\">\n  <title>Users</title>\n</head>\n<body>\n  <script data-page=\"app\" type=\"application/json\">";
        public const string HtmlEnd = "</script><div id=\"app\"></div>\n</body>\n</html>\n";
        private static readonly DateTime Created = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static User[] Users()
        {
            var users = new User[25];
            for (var i = 0; i < users.Length; i++) users[i] = new User(i + 1, "User " + (i + 1), $"user{i + 1}@example.com", Created.AddDays(i), i % 5 == 0);
            return users;
        }
        public static UsersPage Page() => new("Probe", new Auth("ada@example.com"), Users());
    }
}
