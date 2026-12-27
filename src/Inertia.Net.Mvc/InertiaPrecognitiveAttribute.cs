using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Inertia.Net.Mvc;

/// <summary>
/// Enables validation-only requests on a controller action. MVC still authorizes, binds and validates
/// the request. A <c>Precognition: true</c> request returns 204 or 422 without invoking the action.
/// Keep submission side effects in the action, outside binding and validation.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class InertiaPrecognitiveAttribute : Attribute, IActionModelConvention
{
    void IActionModelConvention.Apply(ActionModel action)
    {
        foreach (var selector in action.Selectors)
            selector.EndpointMetadata.Add(new InertiaPrecognitionMetadata());
        action.Filters.Add(new PreviewFilter());
    }

    private sealed class PreviewFilter : IActionFilter, IOrderedFilter
    {
        // After model binding, before ApiController's automatic 400 (order -2000).
        public int Order => -2001;

        public void OnActionExecuting(ActionExecutingContext context)
        {
            var http = context.HttpContext;
            if (!InertiaPrecognition.IsPrecognitive(http.Request))
            {
                InertiaPrecognition.AppendVary(http.Response.Headers);
                return;
            }

            context.Result = context.ModelState.IsValid
                ? new ResultAdapter(InertiaPrecognition.Result(http, null, null))
                : InertiaModelStateFilter.Respond(context, preview: true);
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }
}
