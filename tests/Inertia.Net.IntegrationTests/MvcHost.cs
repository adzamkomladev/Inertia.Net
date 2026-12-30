using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Inertia.Net.Mvc;

namespace Inertia.Net.IntegrationTests;

/// <summary>The MVC conformance host: <see cref="ConformanceController"/> maps the route contract. Controllers return the core <c>IResult</c> factories.</summary>
public sealed class MvcHost : IConformanceHost
{
    public static void ConfigureServices(IServiceCollection services) => services.AddControllersWithViews().AddInertiaMvc();

    public static void MapRoutes(WebApplication app) => app.MapControllers();
}

public sealed class ConformanceController(ConformanceCounters counters) : Controller
{
    [HttpGet("/throw")]
    public IResult Throw() => throw new InvalidOperationException("failed");

    [HttpGet("/page")]
    public IResult Page()
    {
        counters.HitPage();
        return Render("Page", new InertiaProps { ["message"] = "hello" });
    }

    [HttpGet("/typed/{id:int}", Name = "typed.show")]
    public IResult Typed(int id) => Render(new TypedHostPage(id));

    [HttpPost("/typed", Name = "typed.store")]
    public IActionResult TypedStore([FromBody] TypedStoreInput input) => Redirect($"/typed/{input.Id}");

    [HttpGet("/typed/data", Name = "typed.data")]
    public async Task<ActionResult<TypedData[]>> TypedDataAction()
    {
        await Task.Yield();
        return new[] { new TypedData(1) };
    }

    [HttpGet("/secret")]
    [InertiaSensitive]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public IResult Secret() => Render("Secret");

    [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", "QUERY")]
    [Route("/secret")]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public IResult SecretMutation() => Back();

    [HttpGet("/secret/admin")]
    [Microsoft.AspNetCore.Authorization.Authorize(Roles = "admin")]
    public IResult Admin() => Render("Admin");

    [HttpPost("/sign-in")]
    public async Task<IActionResult> SignIn()
    {
        await AuthRoutes.SignInAsync(HttpContext);
        return NoContent();
    }

    [HttpGet("/users")]
    public IResult Users() => Render("Users");

    [AcceptVerbs("POST", "PUT")]
    [Route("/back-test")]
    public IResult BackTest() => Back();

    [HttpGet("/café")]
    public IResult Cafe() => Render("Page");

    [HttpGet("/paged")]
    public async Task<IResult> Paged(CancellationToken ct) => Render("Paged",
        await PagedPage.OffsetAsync(PageRequest.From(Request.Query, defaultPerPage: 10), false, ct));

    [HttpGet("/paged/scroll")]
    public async Task<IResult> PagedScroll(CancellationToken ct) => Render("Paged",
        await PagedPage.OffsetAsync(PageRequest.From(Request.Query, defaultPerPage: 10), true, ct));

    [HttpGet("/paged/cursor")]
    public async Task<IResult> PagedCursor(CancellationToken ct) => Render("Paged",
        await PagedPage.CursorAsync(CursorRequest.From(Request.Query, defaultPerPage: 10), ct));

    [HttpGet("/live")]
    public IResult Live()
    {
        HttpContext.Inertia().Share("bell", LivePage.Bell());
        return Render("Live", LivePage.Props(HttpContext.InertiaRequest().SocketId));
    }

    [HttpGet("/array")]
    public IResult Array() => Render("Array", MinimalApiHost.ArrayProps());

    [HttpGet("/partial")]
    public IResult Partial() => Render("Partial", new InertiaProps
    {
        ["a"] = 1,
        ["b"] = Prop(() => 2),
        ["c"] = Always(3),
        ["d"] = Optional(() => 4),
    });

    [HttpGet("/deferred")]
    public IResult Deferred() => Render("Deferred", new InertiaProps
    {
        ["a"] = 1,
        ["b"] = Defer(ct => Task.FromResult("b")),
        ["c"] = Defer(() => "c", "other"),
    });

    [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", "QUERY")]
    [Route("/form")]
    public IActionResult Form([FromBody] FormInput input)
    {
        counters.Submit();
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState); // non-Inertia requests; Inertia ones never get here
        }

        HttpContext.Inertia().Flash("success", $"Saved {input.Name}");
        return Redirect("/page");
    }

    [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", "QUERY")]
    [Route("/redirect")]
    public IActionResult RedirectToPage() => Redirect("/page");

    [HttpPost("/flash/{n:int}")]
    public IActionResult Flash(int n)
    {
        HttpContext.Inertia().Flash("n", n);
        return Redirect($"/isolated/{n}");
    }

    [HttpGet("/isolated/{n:int}")]
    public IResult Isolated(int n)
    {
        HttpContext.Inertia().Share("shared", n).EncryptHistory(n % 2 == 0);
        return Render("Isolated", new InertiaProps
        {
            ["n"] = Prop(async () =>
            {
                await Task.Yield();
                return n;
            }),
        });
    }

    [HttpGet("/fragment-redirect")]
    public IActionResult FragmentRedirect() => Redirect("/page#section");

    [HttpGet("/external")]
    public IResult External() => Location("https://external.example/path");

    [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", "QUERY")]
    [Route("/empty")]
    public IActionResult EmptyOk() => Ok();

    [HttpGet("/clear-history")]
    public IActionResult ClearHistory()
    {
        HttpContext.Inertia().ClearHistory();
        return Redirect("/page");
    }

    [HttpGet("/preserve-fragment")]
    public IActionResult PreserveFragment()
    {
        HttpContext.Inertia().PreserveFragment();
        return Redirect("/page");
    }

    [HttpGet("/encrypt")]
    public IResult Encrypt()
    {
        HttpContext.Inertia().EncryptHistory();
        return Render("Page");
    }

    [HttpGet("/error-page")]
    public IResult ErrorPage() => Render("Error", new InertiaProps { ["status"] = 404 }).WithStatusCode(404);

    [HttpGet("/ssr-off")]
    public IResult SsrOff() => Render("Page").WithoutSsr();

    [HttpGet("/ssr-required")]
    public IResult SsrRequired() => Render("Page").WithSsr(SsrMode.Required);

    // MVC-specific routes, used by MvcTests.
    [HttpPost("/mvc/nested")]
    public IActionResult Nested([FromBody] MvcNestedInput input) => Ok();

    [HttpPost("/mvc/collection")]
    public IActionResult Collection([FromBody] PrecognitionTests.CollectionInput input) => Ok();

    [HttpPost("/mvc/preview"), InertiaPrecognitive]
    public IActionResult Preview([FromBody] PrecognitionTests.CollectionInput input)
    {
        counters.HitPage();
        return Ok();
    }

    [HttpPost("/mvc/back")]
    public IResult BackWithErrors() => Back("/fallback").WithErrors(new Dictionary<string, string> { ["name"] = "Nope" }).WithFlash("toast", "Check the form");

    [HttpGet("/mvc/razor")]
    public IResult Razor() => Render("Razor", new InertiaProps { ["message"] = "hello" }).WithViewData("title", "<Razor> & co");

    [HttpGet("/mvc/razor-deferred")]
    public IResult RazorDeferred() => Render("Razor", new InertiaProps { ["stats"] = Defer(() => 1) });

    [HttpGet("/mvc/razor-head")]
    public IResult RazorHead() => Render("Razor").WithHead(h => h.Meta("description", "a & b"));

    // Larger than one 4 KiB decode chunk, with multi-byte characters that straddle chunk boundaries.
    internal static readonly string LargeText = string.Concat(Enumerable.Repeat("é😀a</script>", 5000));

    [HttpGet("/mvc/razor-large")]
    public IResult RazorLarge() => Render("Razor", new InertiaProps { ["text"] = LargeText });

    [HttpGet("/mvc/razor-other")]
    public IResult RazorOther() => Render("Razor").WithRootView("Other");
}

/// <summary>An <c>[ApiController]</c>: its automatic 400 must not win over the Inertia redirect.</summary>
[ApiController]
public sealed class ApiFormController : ControllerBase
{
    [HttpPost("/mvc/api-preview"), InertiaPrecognitive]
    public IActionResult Preview(PrecognitionTests.CollectionInput input, [FromServices] ConformanceCounters counters)
    {
        counters.HitPage();
        return Ok();
    }

    [HttpPost("/mvc/api-form")]
    public IActionResult Post(FormInput input) => Redirect("/page");
}

public sealed class MvcNestedInput
{
    [Required]
    public MvcAddress? Address { get; set; }

    [Required]
    public string? FirstName { get; set; }
}

public sealed class MvcAddress
{
    [Required]
    public string? Street { get; set; }
}
