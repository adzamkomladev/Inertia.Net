using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

public sealed class MinimalApiConformanceTests : ProtocolConformanceTests<MinimalApiHost>
{
    [Theory]
    [InlineData("/paged/scroll", "p")]
    [InlineData("/paged/cursor", "c")]
    public async Task Bound_custom_parameter_names_follow_the_next_scroll_page(string route, string parameter)
    {
        await using var app = await StartAsync(new ConformanceSetup
        {
            Inertia = options =>
            {
                options.Pagination.PageName = "p";
                options.Pagination.CursorName = "c";
                options.Pagination.PerPageName = "size";
            },
        });
        var client = app.CreateClient();
        var first = await (await client.InertiaGetAsync(route)).PageAsync();
        var metadata = first["scrollProps"]!["posts"]!;
        Assert.Equal(parameter, (string?)metadata["pageName"]);
        var next = metadata["nextPage"]!.ToString();
        var second = await (await client.InertiaGetAsync(route + "?" + parameter + "=" + Uri.EscapeDataString(next), request =>
        {
            request.WithHeader(InertiaHeaders.PartialComponent, "Paged");
            request.WithHeader(InertiaHeaders.PartialData, "posts");
        })).PageAsync();
        Assert.Equal("[11,12,13,14,15,16,17,18,19,20]", second["props"]!["posts"]!["data"]!.ToJsonString());
        Assert.Equal(parameter, (string?)second["scrollProps"]!["posts"]!["pageName"]);
    }

    [Fact]
    public async Task Page_request_binding_clamps_untrusted_query_values()
    {
        await using var app = await StartAsync();
        var page = await (await app.CreateClient().InertiaGetAsync("/paged?page=abc&perPage=9999")).PageAsync();
        Assert.Equal(1, (int)page["props"]!["posts"]!["currentPage"]!);
        Assert.Equal(100, (int)page["props"]!["posts"]!["perPage"]!);
        Assert.Equal(25, page["props"]!["posts"]!["data"]!.AsArray().Count);
    }
}

/// <summary>The generated <c>routes.ts</c>, run in Node as the client runs it.</summary>
public sealed class GeneratedRouteUrlTests
{
    [Fact]
    public async Task Values_cannot_leave_the_route_they_are_built_for()
    {
        var directory = Directory.CreateTempSubdirectory("inertia-route-urls-");
        try
        {
            await using var app = await ConformanceApp.StartAsync<Host>(new ConformanceSetup
            {
                EnvironmentName = "Development",
                Inertia = o => o.TypeScript.RoutesOutputPath = Path.Join(directory.FullName, "routes.ts"),
            });
            await File.WriteAllTextAsync(Path.Join(directory.FullName, "run.mts"), """
                import { routes } from './routes.ts'
                const url = (build: () => { url: string }) => { try { return build().url } catch { return 'refused' } }
                console.log(JSON.stringify([
                  url(() => routes.docs('../admin/delete')), url(() => routes.docs('a/./b')), url(() => routes.docs('a/..b/c.d')),
                  url(() => routes.posts('..')), url(() => routes.posts('../x')), url(() => routes.files('..')), url(() => routes.files('.')),
                  url(() => routes.files('a.txt')), url(() => routes.any('/evil.example/x')),
                ]))
                """, TestContext.Current.CancellationToken);
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("node")
            {
                ArgumentList = { "--experimental-strip-types", "--no-warnings", Path.Join(directory.FullName, "run.mts") },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.True(process.ExitCode == 0, await error);
            Assert.Equal(
                ["refused", "refused", "/docs/a/..b/c.d", "refused", "/users/..%2Fx/posts", "refused", "refused", "/files/a.txt", "/evil.example/x"],
                System.Text.Json.JsonSerializer.Deserialize<string[]>(output)!);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) { }

        public static void MapRoutes(WebApplication app)
        {
            app.MapGet("/docs/{**path}", (string path) => path).WithName("docs");
            app.MapGet("/users/{id}/posts", (string id) => id).WithName("posts");
            app.MapGet("/files/{name}", (string name) => name).WithName("files");
            app.MapGet("/{**path}", (string path) => path).WithName("any");
        }
    }
}

/// <summary>Minimal API validation glue: .NET 10 <c>AddValidation()</c>, returned validation problems, filter ordering.</summary>
public sealed class MinimalApiValidationTests
{
    private static Task<ConformanceApp> StartAsync() => ConformanceApp.StartAsync<Host>();

    [Fact]
    public async Task Missing_validation_services_fail_at_endpoint_build_time()
    {
        await using var app = await ConformanceApp.StartAsync<MissingValidationHost>();
        // TestServer initializes routing lazily; materialize endpoints to invoke the filter factory.
        var exception = Assert.Throws<InvalidOperationException>(() =>
            ((IEndpointRouteBuilder)app.App).DataSources.SelectMany(source => source.Endpoints).ToArray());
        Assert.Equal("WithInertiaValidation() needs services.AddValidation(). Add it at startup, or remove the call.", exception.Message);
    }

    public sealed class MissingValidationHost : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services) { }
        public static void MapRoutes(WebApplication app) => app.MapPost("/form", () => Results.Ok()).WithInertiaValidation();
    }

    [Fact]
    public async Task Built_in_validation_still_answers_400_problem_details_without_x_inertia()
    {
        await using var app = await StartAsync();
        var response = await app.CreateClient().PostAsJsonAsync("/form", new { name = "" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Without_the_glue_add_validation_answers_400_even_for_inertia_requests()
    {
        await using var app = await StartAsync();
        var response = await app.CreateClient().InertiaAsync(HttpMethod.Post, "/plain-validation", new { name = "" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Validation_runs_before_other_endpoint_filters_and_the_handler()
    {
        await using var app = await StartAsync();
        var calls = app.App.Services.GetRequiredService<FilterCalls>();
        var response = await app.CreateClient().InertiaAsync(HttpMethod.Post, "/ordered", new { name = "" });

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(["outer"], calls.Names); // the inner filter and the handler never ran

        await app.CreateClient().InertiaAsync(HttpMethod.Post, "/ordered", new { name = "Ann" });
        Assert.Equal(["outer", "outer", "inner", "handler"], calls.Names);
    }

    [Theory]
    [InlineData("/typed-problem")]
    [InlineData("/untyped-problem")]
    [InlineData("/problem-details")]
    [InlineData("/union-problem")]
    public async Task Returned_validation_problems_become_a_redirect_back_with_errors(string url)
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();

        var response = await client.InertiaAsync(HttpMethod.Post, url, configure: r => r.WithHeader(InertiaHeaders.ErrorBag, "login"));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);

        var page = await (await client.InertiaGetAsync("/page", r => r.WithHeader(InertiaHeaders.ErrorBag, "login"))).PageAsync();
        JsonAssert.Equal("""{"login":{"email":"Taken"}}""", page["props"]!["errors"]);

        var plain = await client.PostAsync(url, null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
    }

    [Fact]
    public async Task Inertia_gets_keep_their_validation_problem()
    {
        await using var app = await StartAsync();
        var response = await app.CreateClient().InertiaGetAsync("/typed-problem");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Manual_back_with_errors_and_flash()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        var response = await client.InertiaAsync(HttpMethod.Delete, "/manual", configure: r => r.Headers.Referrer = new Uri("http://localhost/page"));
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("http://localhost/page", response.Headers.Location?.OriginalString);

        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        JsonAssert.Equal("""{"name":"Nope"}""", page["props"]!["errors"]);
        JsonAssert.Equal("""{"toast":{"text":"Check the form","level":2}}""", page["flash"]);
    }

    [Fact]
    public async Task Validation_glue_applies_to_route_groups()
    {
        await using var app = await StartAsync();
        var response = await app.CreateClient().InertiaAsync(HttpMethod.Post, "/group/form", new { name = "" });
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
    }

    [Fact]
    public async Task Nested_error_keys_use_json_names()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        await client.InertiaAsync(HttpMethod.Post, "/nested", new { address = new { street = "" } });
        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        Assert.Equal(["address.street"], page["props"]!["errors"]!.AsObject().Select(p => p.Key));
    }

    public sealed class FilterCalls
    {
        public List<string> Names { get; } = [];
    }

    public sealed record Toast(string Text, int Level);

    /// <summary>The Minimal API host plus extra validation routes.</summary>
    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services)
        {
            MinimalApiHost.ConfigureServices(services);
            services.AddSingleton<FilterCalls>();
        }

        public static void MapRoutes(WebApplication app)
        {
            MinimalApiHost.MapRoutes(app);
            var errors = new Dictionary<string, string[]> { ["email"] = ["Taken"] };

            app.MapPost("/plain-validation", ([FromBody] FormInput input) => Results.Ok());
            app.MapPost("/nested", ([FromBody] NestedInput input) => Results.Ok()).WithInertiaValidation();

            app.MapPost("/ordered", ([FromBody] FormInput input, FilterCalls calls) =>
                {
                    calls.Names.Add("handler");
                    return Results.Ok();
                })
                .AddEndpointFilter(async (context, next) =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<FilterCalls>().Names.Add("outer");
                    return await next(context);
                })
                .WithInertiaValidation()
                .AddEndpointFilter(async (context, next) =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<FilterCalls>().Names.Add("inner");
                    return await next(context);
                });

            app.MapMethods("/typed-problem", [HttpMethods.Get, HttpMethods.Post], () => TypedResults.ValidationProblem(errors)).WithInertiaValidation();
            app.MapPost("/untyped-problem", () => Results.ValidationProblem(errors)).WithInertiaValidation();
            app.MapPost("/problem-details", (HttpContext context) =>
            {
                context.Response.StatusCode = 400;
                return new HttpValidationProblemDetails(errors);
            }).WithInertiaValidation();
            app.MapPost("/union-problem", Results<Ok, ValidationProblem> () => TypedResults.ValidationProblem(errors)).WithInertiaValidation();

            app.MapDelete("/manual", () => Back("/fallback")
                .WithErrors(new Dictionary<string, string> { ["name"] = "Nope" })
                .WithFlash("toast", new Toast("Check the form", 2)));

            app.MapGroup("/group").WithInertiaValidation().MapPost("/form", ([FromBody] GroupInput input) => Results.Redirect("/page"));
        }
    }

    public sealed class NestedInput
    {
        [Required]
        public Address? Address { get; set; }
    }

    public sealed class Address
    {
        [Required]
        public string? Street { get; set; }
    }

    public sealed class GroupInput
    {
        [Required]
        [StringLength(10)]
        public string? Name { get; set; }
    }
}
