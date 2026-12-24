using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inertia.Net.Mvc;

/// <summary>Options for <see cref="InertiaMvcExtensions.AddInertiaMvc"/>.</summary>
public sealed class InertiaMvcOptions
{
    internal string? RazorView { get; private set; }

    internal bool TempDataStore { get; private set; }

    /// <summary>
    /// The component <see cref="InertiaControllerExtensions.InertiaView"/> renders for the current action. Default
    /// <c>{Controller}/{Action}</c>, prefixed with <c>{area}/</c> in an area: <c>UsersController.Index</c> renders <c>Users/Index</c>.
    /// </summary>
    public Func<ControllerContext, string>? ComponentResolver { get; set; }

    /// <summary>
    /// Renders the first-visit HTML with a Razor view instead of the <c>app.html</c> template. The view gets an
    /// <see cref="InertiaRootViewContext"/> as its model and the <c>&lt;inertia /&gt;</c>, <c>&lt;inertia-head /&gt;</c>, <c>&lt;vite /&gt;</c> and
    /// <c>&lt;vite-react-refresh /&gt;</c> tag helpers (<c>@addTagHelper *, Inertia.Net.Mvc</c>). Sets <see cref="InertiaOptions.RootView"/>
    /// to <paramref name="view"/>, so <c>WithRootView</c> then takes Razor view names too.
    /// </summary>
    /// <param name="view">A view name (<c>App</c> finds <c>Views/Shared/App.cshtml</c>) or an app-relative path (<c>~/Views/App.cshtml</c>).</param>
    public InertiaMvcOptions UseRazorRootView(string view = "App")
    {
        ArgumentException.ThrowIfNullOrEmpty(view);
        RazorView = view;
        return this;
    }

    /// <summary>
    /// Keeps the redirect state (flash, errors, history flags) in MVC TempData instead of the encrypted cookie, so it follows the app's
    /// TempData provider: the default cookie provider, or <c>AddSessionStateTempDataProvider()</c> with <c>AddSession()</c> and
    /// <c>app.UseSession()</c> before <c>app.UseInertia()</c>. Replaces the <see cref="IInertiaStateStore"/> registration.
    /// </summary>
    public InertiaMvcOptions UseTempDataStateStore()
    {
        TempDataStore = true;
        return this;
    }
}

/// <summary>Registers the Inertia.Net MVC integration.</summary>
public static class InertiaMvcExtensions
{
    /// <summary>
    /// Adds the <see cref="InertiaModelStateFilter"/> behavior as a global filter (a synchronous form of it) and, with <see cref="InertiaMvcOptions.UseRazorRootView"/>, the Razor root view.
    /// Call it after <c>AddControllers()</c> / <c>AddControllersWithViews()</c> (the Razor root view needs the latter) and <c>AddInertia()</c>.
    /// <c>[ApiController]</c> controllers are covered too: for Inertia requests the automatic 400 is replaced by the same redirect back.
    /// </summary>
    public static IMvcBuilder AddInertiaMvc(this IMvcBuilder builder, Action<InertiaMvcOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new InertiaMvcOptions();
        configure?.Invoke(options);

        builder.Services.AddSingleton(options);
        builder.AddMvcOptions(o => o.Filters.Add(new InertiaSyncModelStateFilter()));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IRouteBodySource, MvcRouteBodySource>());

        // ModelStateInvalidFilter (the [ApiController] 400) runs before global filters, so it is wrapped rather than followed.
        builder.Services.PostConfigure<ApiBehaviorOptions>(o =>
        {
            var inner = o.InvalidModelStateResponseFactory;
            o.InvalidModelStateResponseFactory = context => InertiaModelStateFilter.Respond(context) ?? inner(context);
        });

        if (options.RazorView is { } view)
        {
            builder.Services.Configure<InertiaOptions>(o => o.RootView = view);
            builder.Services.Replace(ServiceDescriptor.Singleton<IInertiaRootView, RazorInertiaRootView>());
        }

        if (options.TempDataStore)
        {
            builder.Services.Replace(ServiceDescriptor.Singleton<IInertiaStateStore, TempDataInertiaStateStore>());
        }

        return builder;
    }
}

/// <summary>Inertia helpers for controllers.</summary>
public static class InertiaControllerExtensions
{
    /// <summary>
    /// Renders the action's own page component, named by <see cref="InertiaMvcOptions.ComponentResolver"/> (default
    /// <c>{Controller}/{Action}</c>): <c>return this.InertiaView(props);</c> in <c>UsersController.Index</c> renders <c>Users/Index</c>.
    /// </summary>
    /// <param name="controller">The controller.</param>
    /// <param name="props">The page props, as for <c>Render</c>.</param>
    public static InertiaResult InertiaView(this ControllerBase controller, object? props = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var context = controller.ControllerContext;
        var resolver = context.HttpContext?.RequestServices?.GetService<InertiaMvcOptions>()?.ComponentResolver ?? DefaultComponent;
        return Inertia.Render(resolver(context), props);
    }

    internal static string DefaultComponent(ControllerContext context)
    {
        var descriptor = context.ActionDescriptor
            ?? throw new InvalidOperationException("InertiaView() needs the action's ControllerContext; call it from a controller action.");
        var component = $"{descriptor.ControllerName}/{descriptor.ActionName}";
        return descriptor.RouteValues.TryGetValue("area", out var area) && !string.IsNullOrEmpty(area) ? $"{area}/{component}" : component;
    }
}

/// <summary>The <c>[FromBody]</c> parameter of a controller action (also when <c>[ApiController]</c> inferred it), for <c>routes.ts</c>.</summary>
internal sealed class MvcRouteBodySource : IRouteBodySource
{
    public Type? BodyType(Microsoft.AspNetCore.Http.Endpoint endpoint) =>
        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()?.Parameters
            .FirstOrDefault(p => p.BindingInfo?.BindingSource == Microsoft.AspNetCore.Mvc.ModelBinding.BindingSource.Body)?.ParameterType;

    public IEnumerable<Type> ResponseTypes(Microsoft.AspNetCore.Http.Endpoint endpoint)
    {
        Type[] declared = [.. endpoint.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Mvc.ApiExplorer.IApiResponseMetadataProvider>()
            .Where(static r => r.StatusCode is >= 200 and < 300 && r.Type is { } type && type != typeof(void)).Select(static r => r.Type!)];
        if (declared.Length > 0) return declared;
        var returned = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()?.MethodInfo.ReturnType;
        if (returned is { IsGenericType: true } && (returned.GetGenericTypeDefinition() == typeof(Task<>) || returned.GetGenericTypeDefinition() == typeof(ValueTask<>)))
            returned = returned.GetGenericArguments()[0];
        if (returned is { IsGenericType: true } && returned.GetGenericTypeDefinition() == typeof(ActionResult<>)) returned = returned.GetGenericArguments()[0];
        // IActionResult and IResult say nothing about the body, and MVC writes a string or a stream as it is, not as JSON.
        return returned is null || returned == typeof(void) || returned == typeof(Task) || returned == typeof(ValueTask) || returned == typeof(string)
            || typeof(IActionResult).IsAssignableFrom(returned) || typeof(Microsoft.AspNetCore.Http.IResult).IsAssignableFrom(returned)
            || typeof(Stream).IsAssignableFrom(returned) ? [] : [returned];
    }
}

/// <summary>Inertia helpers for Razor Pages.</summary>
public static class InertiaPageModelExtensions
{
    /// <summary>
    /// Renders the page's own component, named by its path: <c>return this.InertiaView(props);</c> in <c>Pages/Users/Index.cshtml</c>
    /// renders <c>Users/Index</c> (with an area, <c>{Area}/Users/Index</c>).
    /// </summary>
    /// <param name="page">The page model.</param>
    /// <param name="props">The page props, as for <c>Render</c>.</param>
    public static IActionResult InertiaView(this Microsoft.AspNetCore.Mvc.RazorPages.PageModel page, object? props = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Inertia(DefaultComponent(page.PageContext), props);
    }

    /// <summary>Renders <paramref name="component"/> from a page handler: <c>return this.Inertia("Users/Index", props);</c></summary>
    /// <param name="page">The page model.</param>
    /// <param name="component">The page component.</param>
    /// <param name="props">The page props, as for <c>Render</c>.</param>
    public static IActionResult Inertia(this Microsoft.AspNetCore.Mvc.RazorPages.PageModel page, string component, object? props = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new ResultAdapter(global::Inertia.Net.Inertia.Render(component, props));
    }

    internal static string DefaultComponent(Microsoft.AspNetCore.Mvc.RazorPages.PageContext context)
    {
        var descriptor = context.ActionDescriptor
            ?? throw new InvalidOperationException("InertiaView() needs the page's PageContext; call it from a page handler.");
        var component = descriptor.ViewEnginePath.TrimStart('/');
        return string.IsNullOrEmpty(descriptor.AreaName) ? component : $"{descriptor.AreaName}/{component}";
    }
}

