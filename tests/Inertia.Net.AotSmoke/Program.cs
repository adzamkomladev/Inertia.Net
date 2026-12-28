using Inertia.Net.Pwa;
// A Native AOT Minimal API app exercising the Inertia.Net surface; tests/Inertia.Net.AotSmoke/smoke.sh drives the published binary.
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using FastEndpoints;
using Inertia.Net.AotSmoke; // FastEndpoints.Generator output (DiscoveredTypes, ReflectionCache.AddFromInertiaNetAotSmoke)
using SmokeEndpoints;
using Inertia.Net.FastEndpoints;

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default);
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault;
});
builder.Services.AddValidation();
builder.Services.AddFastEndpoints(new[] { DiscoveredTypes.All });
// Registers the ProblemDetails JSON metadata: without it (reflection off) the 400 for non-Inertia clients cannot be serialized.
builder.Services.AddProblemDetails();
builder.Services.AddOutputCache();
builder.Services.AddResponseCompression();
builder.Services.AddInertia(o =>
{
    o.PreserveBigIntegers = true;
    o.Pagination.DefaultPerPage = 1;
    o.Share("appName", "AotSmoke");
    o.Share("auth", ctx => new AuthInfo(ctx.Request.Headers["X-User"].ToString() is { Length: > 0 } user ? user : null));
    o.CspNonce = ctx => ctx.Request.Headers["X-Nonce"].ToString();
    o.Vite.PageModule = component => $"src/pages/{component}.tsx";
    o.Vite.Prefetch = VitePrefetch.Waterfall;
    o.Vite.PrefetchEntries = ["src/pages/Home.tsx"];
    o.TypeScript.AddGeneratedPages(); // source-generated Page<TPage>() calls: no assembly scan under Native AOT
    o.TypeScript.RoutesOutputPath = Environment.GetEnvironmentVariable("INERTIA_SMOKE_ROUTES_PATH");
});
// Live props over SignalR (Inertia.Net.Live.SignalR): smoke.sh subscribes with a long-polling client made of curl calls. SSE runs beside
// it (a second local transport, at /inertia-live-sse), and both backplanes are compiled in (trim and AOT analysis); one is used when its
// store is set (POSTGRES_URL, else REDIS_URL), so the live checks then publish through it.
var live = builder.Services.AddInertiaLive().AddSignalR().AddSse();
if (Environment.GetEnvironmentVariable("POSTGRES_URL") is { Length: > 0 } postgres)
{
    builder.Services.AddInertiaPwaPostgresLimits(_ => new Npgsql.NpgsqlConnection(postgres), Guid.NewGuid().ToString("N"));
    live.AddPostgresBackplane(o => (o.ConnectionString, o.Channel) = (postgres, $"aot_smoke_{Guid.NewGuid():N}"));
}
else if (Environment.GetEnvironmentVariable("REDIS_URL") is { Length: > 0 } redisBackplane)
{
    builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(_ => StackExchange.Redis.ConnectionMultiplexer.Connect(redisBackplane));
    builder.Services.AddInertiaPwaRedisLimits(Guid.NewGuid().ToString("N"));
    live.AddRedisBackplane(o => (o.Configuration, o.Prefix) = (redisBackplane, $"aot-smoke:{Guid.NewGuid():N}:"));
}
// Recording on in the published binary too, so the smoke checks cover the DevTools protocol under Native AOT.
builder.Services.AddInertiaDevTools(o =>
{
    o.Enabled = true;
    o.Authorize = _ => true;
});

builder.Services.AddInertiaErrorPages();
// Cookie sign-in: an Inertia visit to a protected page is redirected to the login path instead of getting 401.
builder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/login";
        o.UseInertiaRedirects();
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<Greeter>();
// The Redis store is compiled in (trim and AOT analysis) and used only when REDIS_URL is set.
if (Environment.GetEnvironmentVariable("REDIS_URL") is { Length: > 0 } redis)
{
    // A prefix per run: the checks count loads, so entries left by an earlier run would fail them.
    var prefix = $"aot-smoke:{Guid.NewGuid():N}:";
    builder.Services.AddInertiaRedisCache(o =>
    {
        o.Configuration = redis;
        o.KeyPrefix = prefix;
    });
}
// A named mount (a library UI under /admin) with its own version, shared props, state cookie and error component.
builder.Services.AddInertia("admin", o =>
{
    o.Version = "admin-1";
    o.Share("area", "admin");
});
builder.Services.AddInertiaErrorPages("admin", o => o.Component = "Admin/Error");
// In-process SSR with QuickJS (Inertia.Net.Ssr.QuickJs) on its own mount: the Svelte fixture bundle of its tests, copied to ssr/embedded.js.
builder.Services.AddInertia("quickjs", o => o.Ssr.UseQuickJs(q => q.Workers = 1));

builder.Services.AddInertiaPwa(o => o.Name = "AOT smoke");
var app = builder.Build();
if (app.Services.GetService<IPushDailyBudget>() is { } daily)
{
    var today = DateOnly.FromDateTime(DateTime.UtcNow);
    if (!await daily.TryReserveAsync(today, 1, default) || await daily.TryReserveAsync(today, 1, default))
        throw new InvalidOperationException("The shared push budget must allow exactly one reservation.");
}
app.MapInertiaPwa();
app.UseWhen(c => !c.IsInertiaPwaRequest(), pages => pages.UseInertiaErrorPages());
var compressedCalls = 0;
app.Map("/public-output", branch =>
{
    branch.UseInertia("admin");
    branch.UseRouting();
    branch.UseOutputCache();
    branch.UseResponseCompression();
    branch.UseEndpoints(e => e.MapGet("/", () =>
        Render("Public", new InertiaProps { ["visit"] = Interlocked.Increment(ref compressedCalls) }))
        .CacheCompressedInertiaOutput());
});
app.Map("/admin", admin =>
{
    admin.UseInertia("admin");
    admin.UseRouting();
    admin.UseEndpoints(e => e.MapGet("/", () => Render("Admin/Index")));
});
app.Map("/quickjs", quickJs =>
{
    quickJs.UseInertia("quickjs");
    quickJs.UseRouting();
    quickJs.UseEndpoints(e => e.MapGet("/", () => Render("Home", new InertiaProps
    {
        ["appName"] = "Probe",
        ["features"] = new[] { new Feature("Lists", "Group todos by project, tag and due date.") },
    })));
});
app.UseWhen(c => !c.IsInertiaPwaRequest(), pages => pages.UseInertia());
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
var configuredFastEndpoints = 0;
app.UseFastEndpoints(c =>
{
    c.Endpoints.Configurator = _ => Interlocked.Increment(ref configuredFastEndpoints);
    c.ConfigureInertia();
    c.Serializer.Options.TypeInfoResolverChain.Insert(0, AppJsonContext.Default);
    c.Binding.ReflectionCache.AddFromInertiaNetAotSmoke();
});
if (configuredFastEndpoints == 0)
    throw new InvalidOperationException("The existing FastEndpoints configurator did not run.");

app.MapGet("/throw", (Func<IResult>)(() => throw new InvalidOperationException("smoke")));
app.MapGet("/healthz", () => "ok");
// A page record names its component (a static abstract member: no reflection under Native AOT).
app.MapGet("/typed/{id:int}", (int id, bool? preview) => Render(new TypedPage(id))).WithName("typed.show")
    .WithInertiaQuery("preview", typeof(bool?));
app.MapMethods("/secret", ["GET", "PUT"], () => Render("Secret")).RequireAuthorization();
// A loader taking a scoped service, with server-rendered head tags.
app.MapGet("/scoped", () => Render("Scoped", new InertiaProps
{
    ["greeting"] = Prop<Greeter, string>((greeter, ct) => Task.FromResult(greeter.Hello())),
}).WithHead(h => h.Title("Scoped <AOT>").Meta("description", "scoped & head")));
app.MapInertiaDevTools();
app.MapInertia("/about", "About", new InertiaProps { ["since"] = 2026 });
app.MapGet("/serialization", () => Render("Serialization", new SerializationPage()));

// Typed page props: plain members are serialized through AppJsonContext; InertiaProp members are resolved by Inertia.Net.
app.MapGet("/", () => Render("Home", new HomePage
{
    Title = "Home",
    Big = 9_007_199_254_740_993,
    Stats = Defer(() => new[] { new Stat("users", 42), new Stat("orders", 7) }),
    Plans = Once(ct => Task.FromResult(new[] { "free", "pro" })),
    Feed = Merge(new[] { new Stat("item", 1) }),
}).WithViewData("title", "Smoke & Mirrors"));

app.MapGet("/dashboard", (HttpContext context, PageRequest request) =>
{
    context.Inertia().Share("requestShared", true);
    return Render("Dashboard", new InertiaProps
    {
        ["title"] = "Dashboard",
        ["count"] = 3,
        ["tags"] = new[] { "a", "b" },
        ["user"] = new InertiaProps { ["name"] = "Ada", ["roles"] = Always(new[] { "admin" }) },
        ["stats"] = Defer(ct => ValueTask.FromResult(new Stat("visits", 1234))).Parallel(),
        ["chart"] = Defer(() => new[] { 1, 2, 3 }, "charts"),
        ["countries"] = Once(() => new[] { "BE", "FR" }).ExpiresAt(DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_000_000)),
        ["feed"] = Scroll(() => Pagination.Paginate(SmokeData.Stats, request)),
        ["filters"] = Always(() => "all"),
        ["lazy"] = Optional(() => "loaded"),
        ["cached"] = Prop(() => new Stat("cached", 5)).Cache("smoke-cached", TimeSpan.FromMinutes(5)),
        ["tagged"] = Prop(() => new Stat("tagged", Interlocked.Increment(ref SmokeCounters.TaggedLoads)))
            .Cache("smoke-tagged", TimeSpan.FromMinutes(5), staleFor: TimeSpan.FromMinutes(5), tags: ["smoke"]),
        ["live"] = Prop(() => new Stat("live", 1)).Live(SmokeEvents.StatsChanged).Throttle(TimeSpan.FromMilliseconds(250)),
        ["today"] = Prop(async ct =>
        {
            await Task.Yield();
            return new Stat("today", 7);
        }).Parallel(),
    });
});

app.MapGet("/cursor", async (CursorRequest request, CancellationToken ct) =>
{
    var page = await Pagination.PaginateAsync<Stat, int>(request, stat => stat.Value, (cursor, take, _) =>
    {
        IEnumerable<Stat> rows = SmokeData.Stats;
        if (cursor is { } position)
        {
            rows = rows.Where(stat => position.Direction == CursorDirection.After ? stat.Value > position.Value : stat.Value < position.Value);
            if (position.Direction == CursorDirection.Before) rows = rows.Reverse();
        }
        return Task.FromResult<IReadOnlyList<Stat>>(rows.Take(take).ToArray());
    }, ct: ct);
    return Render("Cursor", new InertiaProps { ["feed"] = Scroll(page) });
});

app.MapGet("/dictionary-keys", () => Render("DictionaryKeys", new InertiaProps
{
    ["guids"] = new Dictionary<Guid, SerializationRow> { [Guid.Empty] = new("guid", Prop(() => 1)) },
    ["dates"] = new System.Collections.ObjectModel.ReadOnlyDictionary<DateTime, SerializationRow>(
        new Dictionary<DateTime, SerializationRow> { [new(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc)] = new("date", Prop(() => 2)) }),
}));

app.MapGet("/users/create", () => Render("Users/Create"));

app.MapGet("/parity", async (HttpContext context) =>
{
    context.Inertia().Flash("remove", "gone").Flash("id", 9007199254740993L).ForgetFlashed("remove");
    var broadcast = await BroadcastPropsAsync(context, new InertiaProps
    {
        ["stats.total"] = Defer(() => 42),
        ["once"] = Once(() => 1),
    });
    return Render("Parity", new InertiaProps { ["id"] = 9007199254740993L, ["broadcast"] = broadcast }).PreserveBigIntegers();
});

// Replacing and removing cached props.
app.MapPost("/cache/reset", async (IInertiaCache cache, CancellationToken ct) =>
{
    await cache.SetPropAsync("smoke-cached", new Stat("set", 6), TimeSpan.FromMinutes(5), cancellationToken: ct);
    await cache.RemoveByTagAsync("smoke", ct);
    await cache.ClearSsrAsync(ct);
    return Results.Redirect("/dashboard");
});

app.MapPost("/users", (HttpContext context, [Required] UserInput input) =>
{
    context.Inertia().Flash("toast", $"Created {input.Name}");
    return Results.Redirect("/dashboard");
}).WithInertiaValidation();

app.MapPost("/validation-alias", (AliasInput input) => Results.Ok()).WithInertiaPrecognition();

app.MapPut("/users/{id:int}", (int id) => Results.Redirect("/dashboard"));

app.MapPost("/back", () => Back("/users/create")
    .WithErrors(new Dictionary<string, string> { ["email"] = "Taken" }, "createUser")
    .WithFlash("toast", "Rejected"));

app.MapPost("/flash", (HttpContext context) =>
{
    context.Inertia().Flash("toast", "Hello");
    return Results.Redirect("/dashboard");
});

app.MapGet("/external", () => Location("https://example.com/landing"));

// Live publishing: the JsonTypeInfo overload is the AOT path; X-Socket-Id is read with context.InertiaRequest().
app.MapPost("/live/publish", async (HttpContext context, IInertiaLive live, CancellationToken ct) =>
{
    await live.PublishAsync(SmokeEvents.StatsChanged, new LiveStats(new Stat("live", 2)), AppJsonContext.Default.LiveStats, context.InertiaRequest().SocketId, ct);
    return Results.Redirect("/dashboard");
});
// The generic overload resolves LiveStats through the page serializer options (AppJsonContext is chained in): camelCase names.
app.MapPost("/live/publish-page-options", async (IInertiaLive live, CancellationToken ct) =>
{
    await live.PublishAsync(SmokeEvents.StatsChanged, new LiveStats(new Stat("live", 3)), cancellationToken: ct);
    return Results.Redirect("/dashboard");
});
app.MapInertiaLiveHub();
app.MapInertiaLiveSse("/inertia-live-sse");

app.Run();

internal sealed class HomePage
{
    [JsonConverter(typeof(SmokeMaskConverter))]
    public string Token { get; init; } = "private-value";

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? KeepNull { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; set; } = new() { ["DynamicValue"] = JsonSerializer.SerializeToElement(42, AppJsonContext.Default.Int32) };

    public required string Title { get; init; }

    public long Big { get; init; }

    public required InertiaProp Stats { get; init; }

    public required InertiaProp Plans { get; init; }

    public required InertiaProp Feed { get; init; }
}

internal sealed class SmokeMaskConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetString()!;
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue("masked");
}

internal sealed record Stat(string Name, int Value);
internal sealed record Feature(string Title, string Body);

internal sealed class Greeter
{
    public string Hello() => "hello from a scoped service";
}

internal sealed record TypedPage(int Id) : IInertiaPage
{
    public static string Component => "Typed/Show";
}

internal sealed record LiveStats([property: JsonPropertyName("live")] Stat Live);

internal static class SmokeEvents
{
    public static readonly LiveEvent StatsChanged = new("StatsChanged", LiveChannel.Public("stats"));
}

internal static class SmokeCounters
{
    public static int TaggedLoads;
}

internal sealed record AuthInfo([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? User);

internal static class SmokeData
{
    public static readonly Stat[] Stats = [new("post-1", 1), new("post-2", 2), new("post-3", 3)];
}

// Must be public: the AddValidation() source generator skips internal types (and validation then silently does nothing).
public sealed class UserInput
{
    [Required]
    [StringLength(50)]
    public string? Name { get; set; }

    [Required]
    [EmailAddress]
    public string? Email { get; set; }
}

public sealed class AliasInput
{
    [Required, JsonPropertyName("mail")] public string? Email { get; set; }
    public List<AliasItem> Items { get; set; } = [];
}
public sealed class AliasItem
{
    [Required, JsonPropertyName("mail")] public string? Email { get; set; }
}

[JsonSerializable(typeof(AliasInput))]
[JsonSerializable(typeof(Dictionary<Guid, SerializationRow>))]
[JsonSerializable(typeof(System.Collections.ObjectModel.ReadOnlyDictionary<DateTime, SerializationRow>))]
[JsonSerializable(typeof(HomePage))]
[JsonSerializable(typeof(TypedPage))]
[JsonSerializable(typeof(Stat))]
[JsonSerializable(typeof(Stat[]))]
[JsonSerializable(typeof(Feature[]))]
[JsonSerializable(typeof(AuthInfo))]
[JsonSerializable(typeof(Page<Stat>))]
[JsonSerializable(typeof(CursorPage<Stat>))]
[JsonSerializable(typeof(UserInput))]
[JsonSerializable(typeof(ContactRequest))]
[JsonSerializable(typeof(SerializationPage))]
[JsonSerializable(typeof(LiveStats))]
internal sealed partial class AppJsonContext : JsonSerializerContext;

[JsonNumberHandling(JsonNumberHandling.WriteAsString)]
internal sealed class SerializationPage : IJsonOnSerializing
{
    public int Count { get; init; }
    public bool Enabled { get; init; }
    public ZeroValue Zero { get; init; }
    public int Number { get; init; } = 42;
    [JsonNumberHandling(JsonNumberHandling.Strict)] public int Strict { get; init; } = 42;
    public string Value { get; set; } = "raw";
    public InertiaProp Lazy { get; init; } = Defer(() => 1);
    public PolymorphicBase Item { get; init; } = new PolymorphicDerived();
    public JsonElement Data { get; init; } = JsonDocument.Parse("{\"id\":9007199254740993}").RootElement.Clone();
    public SerializationRow[] Rows { get; init; } = [new("first", Defer(() => 10, "a")), new("second", Defer(() => 20, "b"))];
    public void OnSerializing() => Value = "normalized";
}

internal struct ZeroValue
{
    public ZeroValue() => Value = 7;
    public int Value { get; set; }
}

[JsonPolymorphic]
[JsonDerivedType(typeof(PolymorphicDerived), "derived")]
internal class PolymorphicBase
{
    public InertiaProp Extra { get; init; } = Defer(() => 8);
}
internal sealed class PolymorphicDerived : PolymorphicBase { public string Name { get; init; } = "visible"; }
internal sealed record SerializationRow(string Name, InertiaProp Extra);
