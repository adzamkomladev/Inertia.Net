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

    [Fact]
    public async Task Use_http_posts_get_a_422_with_the_errors_and_plain_posts_reach_the_handler()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();

        // What useHttp sends: X-Requested-With without X-Inertia.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/razor/signup") { Content = new FormUrlEncodedContent([]) };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var json = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        Assert.False(string.IsNullOrEmpty((string?)json["message"]));
        Assert.Equal(["email"], json["errors"]!.AsObject().Select(p => p.Key));

        // Neither header: the handler runs with its invalid model, as before.
        using var empty = new FormUrlEncodedContent([]);
        using var plain = await client.PostAsync("/razor/signup", empty, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
    }

    [Fact]
    public async Task Valid_posts_pass_through_the_global_filter()
    {
        await using var app = await ConformanceApp.StartAsync<Host>();
        var client = app.CreateClient();
        var response = await client.InertiaAsync(HttpMethod.Post, "/razor/signup", configure: r => r.Content = new FormUrlEncodedContent([new("Email", "a@b.c")]));
        Assert.NotEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("Done", (string?)(await response.PageAsync())["component"]);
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
