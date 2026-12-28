# Inertia.Net.Mvc

MVC integration for [Inertia.Net](https://inertia-dotnet.temtem.dev/) 1.15.4 on .NET 10 and .NET 11 with Inertia.js 3.12.0. Install it next to `Inertia.Net`:

```sh
dotnet add package Inertia.Net --version 1.15.4
dotnet add package Inertia.Net.Mvc --version 1.15.4
```

```csharp
builder.Services.AddInertia();
builder.Services.AddControllersWithViews().AddInertiaMvc(o => o.UseRazorRootView("App")); // UseRazorRootView is optional
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();
app.UseInertiaAntiforgery();   // CSRF: XSRF-TOKEN cookie, 419 for mutations without a valid token
app.MapControllers();
```

Mark a POST action with `[InertiaPrecognitive]` from `Inertia.Net.Mvc` to accept validation previews. Binding and validation run before the filter returns 204 or 422. Put writes in the action. Use `[InertiaNoStore]` on sensitive actions or controllers to bypass Inertia output caching.

```csharp
public sealed class UsersController : Controller
{
    [HttpGet("/users")]
    public IResult Index() => Render("Users/Index", new InertiaProps { ["users"] = users });   // also Back(), Location(url)

    [HttpPost("/users")]
    public IActionResult Store([FromBody] CreateUserInput input) => Redirect("/users");
}
```

- **Validation:** a global filter redirects an Inertia non-GET request with an invalid `ModelState` back with the errors, in the bag named by `X-Inertia-Error-Bag` (default `default`). Keys go through the JSON naming policy per segment (`Address.Street` becomes `address.street`). `[ApiController]` controllers are covered too. A `useHttp` request (`X-Requested-With: XMLHttpRequest` without `X-Inertia`) gets a `422` `{ message, errors }` with the same keys instead.
- **Razor root view (optional):** `UseRazorRootView("App")` renders `Views/Shared/App.cshtml` with an `InertiaRootViewContext` model. After `@addTagHelper *, Inertia.Net.Mvc` the view can use `<inertia />`, `<inertia-head />`, `<vite entry="resources/js/app.tsx" />` and `<vite-react-refresh />`.
- **Early deferred props:** with `o.FetchDeferredPropsEarly`, the first `<inertia-head />`, `<vite />` or `<vite-react-refresh />` in the view also writes the [inline script that requests deferred props](https://inertia-dotnet.temtem.dev/docs/smaller-reloads#request-deferred-props-early).
- **TempData state store (optional):** `AddInertiaMvc(o => o.UseTempDataStateStore())` keeps flash data, errors and history flags in TempData (cookie provider by default, or `AddSessionStateTempDataProvider()` plus `AddSession()`/`app.UseSession()` before `app.UseInertia()`). It also serves Minimal API endpoints.
- **Razor Pages:** with `AddRazorPages().AddInertiaMvc()` the validation filter also runs before page handlers; `return this.InertiaView(props);` renders the page's own component (`Pages/Users/Index.cshtml` renders `Users/Index`), and `this.Inertia(component, props)` renders any component.
- **Action components:** `return this.InertiaView(props);` renders `{Controller}/{Action}` (`{Area}/...` in an area); change the rule with `AddInertiaMvc(o => o.ComponentResolver = ctx => ...)`.
- Not Native AOT compatible (MVC is not).

For partial reloads, put database work inside a loader. The [Vue sample controller](https://github.com/adzamkomladev/Inertia.Net/blob/main/samples/Mvc.Vue/Controllers/PagesController.cs) returns `IResult` directly and passes `Scroll(ct => ...)` the EF Core query. The query runs only when the visit includes `posts`.

Documentation:
- [Quick start (MVC)](https://github.com/adzamkomladev/Inertia.Net#mvc)
- [Root template and Razor](https://github.com/adzamkomladev/Inertia.Net#the-root-template)
- [Validation and error bags](https://github.com/adzamkomladev/Inertia.Net#validation-and-error-bags)
