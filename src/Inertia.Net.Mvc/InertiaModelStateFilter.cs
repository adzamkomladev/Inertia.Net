using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.Mvc;

/// <summary>
/// For Inertia requests other than GET with an invalid <see cref="ControllerBase.ModelState"/>, short-circuits the action with a redirect
/// back carrying the errors (bag from <c>X-Inertia-Error-Bag</c>, else <c>default</c>). Registered globally by <c>AddInertiaMvc()</c>.
/// Keys are the model paths mapped through the page JSON contract (<c>Address.Street</c> becomes <c>address.street</c>).
/// A request that is not an Inertia visit but carries <c>X-Requested-With: XMLHttpRequest</c> (the client's <c>useHttp</c>) gets a
/// <c>422</c> with <c>{ "message", "errors" }</c> instead. Razor Pages handlers get the same, as a page filter.
/// </summary>
public sealed class InertiaModelStateFilter : IAsyncActionFilter, IAsyncPageFilter
{
    /// <inheritdoc />
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (!context.ModelState.IsValid && Respond(context, context.HandlerMethod?.MethodInfo) is { } result)
        {
            context.Result = result;
            return;
        }

        await next();
    }

    /// <inheritdoc />
    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (!context.ModelState.IsValid && Respond(context) is { } result)
        {
            context.Result = result;
            return Task.CompletedTask;
        }

        return next();
    }

    /// <summary>The redirect back of an Inertia form, the 422 of a <c>useHttp</c> request, or null for any other request.</summary>
    internal static IActionResult? Respond(ActionContext context, System.Reflection.MethodInfo? handler = null, bool preview = false)
    {
        var httpContext = context.HttpContext;
        if (!preview && !InertiaValidationFilter.IsInertiaMutation(httpContext) && !InertiaValidationFilter.IsHttpRequest(httpContext)) return null;
        var modelState = context.ModelState;
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        // A form over the body size limit fails model binding with only a generic model-level message: the form read that failed with the
        // server's 413 tells it apart. Report it like the middleware does.
        if (InertiaMountServices.PageWriter(httpContext)?.Options is { RequestTooLargeErrorKey: { } tooLargeKey } options
            && modelState.TryGetValue(string.Empty, out var root) && root.Errors.Count > 0 && FormTooLarge(httpContext))
        {
            errors[tooLargeKey] = [options.RequestTooLargeMessage];
            if (preview) return new ResultAdapter(InertiaPrecognition.Rejected(errors));
            return InertiaValidationFilter.Respond(httpContext, errors, naming: null, schema: null) is { } tooLarge ? new ResultAdapter(tooLarge) : null;
        }

        foreach (var (key, entry) in modelState)
        {
            if (entry.Errors.Count > 0)
            {
                // Binding failures carry only an exception (whose message may expose internals), so they get a generic message.
                errors[key] = [.. entry.Errors.Select(e => e.ErrorMessage.Length > 0 ? e.ErrorMessage : "The value is invalid.")];
            }
        }

        var naming = InertiaValidationFilter.NamingPolicy(httpContext.RequestServices);
        var method = handler ?? (context.ActionDescriptor as ControllerActionDescriptor)?.MethodInfo;
        var schema = method is null ? null : BodySchema(method, httpContext.RequestServices);
        if (preview)
        {
            // A failed JSON bind is not evidence that the requested field passed validation.
            if (errors.Keys.Any(static k => k is "" or "$" || k.StartsWith("$.", StringComparison.Ordinal)))
                return new ResultAdapter(InertiaPrecognition.Rejected(InertiaValidationFilter.ToClientKeys(errors, naming, schema)));
            return new ResultAdapter(InertiaPrecognition.Result(httpContext, errors, naming, schema));
        }
        return InertiaValidationFilter.Respond(httpContext, errors, naming, schema) is { } result ? new ResultAdapter(result) : null;
    }

    private const int MaxBodySchemas = 4096;

    // Per app (its page writer holds the serializer options) and action: the reflection runs on the first invalid submission only.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<InertiaPageWriter,
        System.Collections.Concurrent.ConcurrentDictionary<System.Reflection.MethodInfo, System.Text.Json.Serialization.Metadata.JsonTypeInfo?>> BodySchemas = new();

    private static System.Text.Json.Serialization.Metadata.JsonTypeInfo? BodySchema(System.Reflection.MethodInfo method, IServiceProvider services)
    {
        if (services.GetService<InertiaPageWriter>() is not { } writer) return null;
        var schemas = BodySchemas.GetValue(writer, static _ => new());
        if (schemas.TryGetValue(method, out var schema)) return schema;
        schema = InertiaValidationFilter.BodySchema(method, services);
        if (schemas.Count < MaxBodySchemas) schemas.TryAdd(method, schema);
        return schema;
    }

    private static bool FormTooLarge(HttpContext httpContext)
    {
        // Only a form that binding already tried to read: the feature then returns that read's cached task instead of reading again.
        if (httpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IFormFeature>() is not { } form) return false;
        var read = form.ReadFormAsync(CancellationToken.None);
        return read.IsFaulted && read.Exception?.InnerException is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge };
    }
}

/// <summary>
/// The global form of <see cref="InertiaModelStateFilter"/> that <c>AddInertiaMvc()</c> registers: the same responses, as synchronous
/// filters, so a valid request does not allocate the async filter's state.
/// </summary>
internal sealed class InertiaSyncModelStateFilter : IActionFilter, IPageFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid && InertiaModelStateFilter.Respond(context) is { } result) context.Result = result;
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnPageHandlerSelected(PageHandlerSelectedContext context)
    {
    }

    public void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (!context.ModelState.IsValid && InertiaModelStateFilter.Respond(context, context.HandlerMethod?.MethodInfo) is { } result)
            context.Result = result;
    }

    public void OnPageHandlerExecuted(PageHandlerExecutedContext context)
    {
    }
}

/// <summary>Lets an <see cref="IResult"/> be used where MVC wants an <see cref="IActionResult"/>.</summary>
internal sealed class ResultAdapter(IResult result) : IActionResult
{
    public Task ExecuteResultAsync(ActionContext context) => result.ExecuteAsync(context.HttpContext);
}
