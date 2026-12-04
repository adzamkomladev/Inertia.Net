// Wrapper overhead probe: the same Users page through Minimal API, MVC and FastEndpoints, with a plain JSON baseline per framework.
// RAZOR=1 renders the HTML shell with the MVC Razor root view instead of the default template. /__alloc reports server allocations and CPU.
using System.Diagnostics;
using FastEndpoints;
using Inertia.Net.FastEndpoints;
using Inertia.Net.Mvc;
using Microsoft.AspNetCore.Mvc;
using WrapperProbe;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Services.AddInertia(o => { o.Version = "1"; o.Share("appName", "Probe"); o.Share("auth", new Auth("ada@example.com")); });
var mvc = builder.Services.AddControllersWithViews();
if (Environment.GetEnvironmentVariable("RAZOR") == "1") mvc.AddInertiaMvc(o => o.UseRazorRootView("App")); else mvc.AddInertiaMvc();
builder.Services.AddFastEndpoints(o => o.Assemblies = [typeof(Program).Assembly]);
var app = builder.Build();
app.UseInertia();
app.MapGet("/__alloc", () => $"{GC.GetTotalAllocatedBytes(true)} {Process.GetCurrentProcess().TotalProcessorTime.TotalMicroseconds:F0}");
app.MapGet("/min/json", () => Results.Json(Data.Page()));
app.MapGet("/min/inertia", () => Render("Users/Index", new InertiaProps { ["users"] = Data.Users() }));
app.MapControllers();
app.UseFastEndpoints(c => c.ConfigureInertia(ep => ep.AllowAnonymous()));
app.Run();

namespace WrapperProbe
{
    public sealed record User(int Id, string Name, string Email, DateTime CreatedAt, bool Admin);
    public sealed record Auth(string Email);
    public sealed record UsersPage(string AppName, Auth Auth, User[] Users);

    public static class Data
    {
        private static readonly DateTime Created = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static User[] Users()
        {
            var users = new User[25];
            for (var i = 0; i < users.Length; i++) users[i] = new User(i + 1, "User " + (i + 1), $"user{i + 1}@example.com", Created.AddDays(i), i % 5 == 0);
            return users;
        }
        public static UsersPage Page() => new("Probe", new Auth("ada@example.com"), Users());
    }

    public sealed class UsersController : Controller
    {
        [Microsoft.AspNetCore.Mvc.HttpGet("/mvc/json")] public IResult Json() => Results.Json(Data.Page());
        [Microsoft.AspNetCore.Mvc.HttpGet("/mvc/inertia")] public IResult Index() => Render("Users/Index", new InertiaProps { ["users"] = Data.Users() });
        [Microsoft.AspNetCore.Mvc.HttpGet("/mvc/view")] public InertiaResult View2() => this.InertiaView(new InertiaProps { ["users"] = Data.Users() });
    }

    public sealed class FeJson : EndpointWithoutRequest
    {
        public override void Configure() { Get("/fe/json"); AllowAnonymous(); }
        public override Task HandleAsync(CancellationToken ct) => Send.OkAsync(Data.Page(), ct);
    }

    public sealed class FeInertia : EndpointWithoutRequest
    {
        public override void Configure() { Get("/fe/inertia"); AllowAnonymous(); }
        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Users/Index", new InertiaProps { ["users"] = Data.Users() });
    }
}
