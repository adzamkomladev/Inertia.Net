using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

internal static class InertiaErrorPages
{
    private static readonly Action<ILogger, string, int, Exception?> Rendered = LoggerMessage.Define<string, int>(
        LogLevel.Debug, new EventId(1, "InertiaErrorPage"), "Rendered Inertia error component {Component} for status {StatusCode}.");

    public static Task HandleStatusCodeAsync(StatusCodeContext context) =>
        TryRenderAsync(context.HttpContext, null).AsTask();

    /// <summary>The request's mount renders an error component for <paramref name="status"/> (registered, listed, enabled here).</summary>
    internal static bool Handles(HttpContext context, int status) => Options(context, status) is not null;

    private static InertiaErrorPagesOptions? Options(HttpContext context, int status)
    {
        var services = context.RequestServices;
        // Each mount renders only the error components it registered: another mount's would not exist in its bundle.
        var mount = InertiaMountServices.Mount(context);
        if (services.GetService<InertiaErrorPagesRegistration>()?.Mounts.Contains(mount ?? "") != true) return null;
        var options = mount is null
            ? services.GetRequiredService<IOptions<InertiaErrorPagesOptions>>().Value
            : services.GetRequiredService<IOptionsMonitor<InertiaErrorPagesOptions>>().Get(mount);
        return status is 409 or 419 || !options.StatusCodes.Contains(status)
            || (!options.EnabledInDevelopment && services.GetRequiredService<IHostEnvironment>().IsDevelopment())
            ? null
            : options;
    }

    internal static async ValueTask<bool> TryRenderAsync(HttpContext context, Exception? exception)
    {
        var services = context.RequestServices;
        var status = context.Response.StatusCode;
        if (context.Response.HasStarted || Options(context, status) is not { } options) return false;
        // Without X-Inertia, Accept chooses between the error page and the response API clients get: a shared cache must not mix them.
        var inertia = !string.IsNullOrEmpty(context.Request.Headers[InertiaHeaders.Inertia]);
        if (!inertia) InertiaHeaders.AppendVary(context.Response.Headers, "Accept");
        if (!inertia && !AcceptsHtml(context.Request)) return false;

        var component = options.Components.GetValueOrDefault(status, options.Component);
        var props = new InertiaProps { ["status"] = status };
        if (options.Props?.Invoke(context, status, exception) is { } extra)
        {
            foreach (var (key, value) in extra) props[key] = value;
        }

        var feature = context.Inertia();
        var omitted = feature.OmitSharedData;
        try
        {
            feature.OmitSharedData = omitted || !options.IncludeSharedProps;
            await Inertia.Render(component, props).WithStatusCode(status).ExecuteAsync(context);
        }
        finally
        {
            feature.OmitSharedData = omitted;
        }
        Rendered(services.GetRequiredService<ILoggerFactory>().CreateLogger("Inertia.Net.InertiaErrorPages"), component, status, null);
        return true;
    }

    private static bool AcceptsHtml(HttpRequest request)
    {
        try
        {
            return request.GetTypedHeaders().Accept?.Any(value =>
                string.Equals(value.MediaType.Value, "text/html", StringComparison.OrdinalIgnoreCase) && value.Quality is not 0) == true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

internal sealed class InertiaExceptionHandler : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken) =>
        InertiaErrorPages.TryRenderAsync(httpContext, exception);
}
