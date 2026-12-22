using System.Text.Json;
using System.Text.Json.Serialization;
using MinimalApi.React.QuickJs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default));
builder.Services.AddInertia(o =>
{
    o.Share("appName", "Inertia.Net QuickJS sample");
    o.Vite.PageModule = component => $"ClientApp/pages/{component}.tsx";
    o.Vite.PreloadPageImports = true;
    // Server-side rendering inside this process: ssr/embedded.js (npm run build) runs in QuickJS. No Node.js at run time.
    o.Ssr.UseQuickJs(q => q.Workers = 2);
});

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();

app.MapGet("/", () => Render("Home")).WithName("home");
app.MapGet("/users", () => Render("Users/Index", new UsersPage(Users.All)).PreserveBigIntegers()).WithName("users.index");

app.Run();

namespace MinimalApi.React.QuickJs
{
    internal sealed record User(long Id, string Name, string Email);

    internal sealed record UsersPage(User[] Users);

    internal static class Users
    {
        public static readonly User[] All =
        [
            new(9_007_199_254_740_993, "Ada Lovelace", "ada@example.com"),
            new(2, "Grace Hopper", "grace@example.com"),
            new(3, "Alan Turing", "alan@example.com"),
        ];
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(UsersPage))]
    internal sealed partial class AppJsonContext : JsonSerializerContext;
}
