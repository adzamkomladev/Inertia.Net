using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Inertia.Net.Mvc;

namespace Inertia.Net.IntegrationTests;

/// <summary>Razor Pages handlers: the page's own component and the redirect back with ModelState errors.</summary>
public sealed class RazorPagesTests
{
    [Fact]
    public async Task Page_renders_its_own_component_and_invalid_posts_redirect_back_with_errors()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();

        var page = await (await client.InertiaGetAsync("/razor/signup")).PageAsync();
        Assert.Equal("RazorInertia/Signup", (string?)page["component"]);

        var response = await client.InertiaAsync(HttpMethod.Post, "/razor/signup", configure: r => r.Content = new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var next = await (await client.InertiaGetAsync("/razor/signup")).PageAsync();
        Assert.Equal(["email"], next["props"]!["errors"]!.AsObject().Select(p => p.Key));
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) => services.AddRazorPages().AddInertiaMvc();

        public static void MapRoutes(WebApplication app) => app.MapRazorPages();
    }
}

[IgnoreAntiforgeryToken]
public sealed class SignupPageModel : PageModel
{
    [BindProperty]
    [Required]
    public string? Email { get; set; }

    public IActionResult OnGet() => this.InertiaView();

    public IActionResult OnPost() => this.Inertia("Done");
}
