using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

/// <summary>Endpoint shortcuts for Inertia pages.</summary>
public static class InertiaEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps GET and HEAD requests for <paramref name="pattern"/> to <c>Render(component, props)</c>, for pages without a handler of their
    /// own, such as an about or terms page. The same <paramref name="props"/> object serves every request. Native AOT safe.
    /// </summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="pattern">The route pattern, e.g. <c>/about</c>.</param>
    /// <param name="component">The client-side page component.</param>
    /// <param name="props">Props for the page (an <see cref="InertiaProps"/>, dictionary or typed object), or null.</param>
    public static IEndpointConventionBuilder MapInertia(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, string component, object? props = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(component);
        return endpoints.MapMethods(pattern, ["GET", "HEAD"], httpContext => Inertia.Render(component, props).ExecuteAsync(httpContext))
            .WithDisplayName($"Inertia page {component}")
            .WithMetadata(new InertiaRouteComponent(component, Automatic: true), InertiaPageEndpoint.Instance);
    }

    /// <summary>
    /// Leaves the Inertia page endpoints of <paramref name="builder"/> (handlers that return <see cref="InertiaResult"/>, and
    /// <see cref="MapInertia"/> routes) out of OpenAPI and API Explorer descriptions, where they would show as a <c>void</c> operation. Other
    /// endpoints are unchanged. Apply it to a route group, or to <c>app.MapGroup("")</c> for the whole app.
    /// </summary>
    public static TBuilder ExcludeInertiaPagesFromDescription<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Finally(static endpoint =>
        {
            // A Results<InertiaResult, Ok<T>> handler also describes an API payload: it stays described.
            if (endpoint.Metadata.Contains(InertiaPageEndpoint.Instance)
                && endpoint.Metadata.OfType<Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata>().All(m => m.Type is null || m.Type == typeof(void)))
            {
                endpoint.Metadata.Add(new ExcludeFromDescriptionAttribute());
            }
        });
        return builder;
    }

    /// <summary>Declares the final component of a named GET route for generated TypeScript instant visits.</summary>
    public static TBuilder WithInertiaComponent<TBuilder>(this TBuilder builder, string component) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(component);
        return builder.WithMetadata(new InertiaRouteComponent(component, Automatic: false));
    }

    /// <summary>
    /// Declares a query parameter for a named endpoint's generated TypeScript route. Repeat for each supported parameter.
    /// This describes the client contract; it does not change ASP.NET Core binding or validation.
    /// </summary>
    /// <param name="builder">The endpoint builder, such as a Minimal API route or controller endpoint.</param>
    /// <param name="name">The name sent in the URL, including any binding alias.</param>
    /// <param name="parameterType">A supported scalar CLR type or a one-dimensional array of supported scalars.</param>
    /// <param name="required">Whether the generated route requires a value for this parameter.</param>
    /// <exception cref="ArgumentException">The name or parameter type is unsupported.</exception>
    public static TBuilder WithInertiaQuery<TBuilder>(this TBuilder builder, string name, Type parameterType, bool required = false)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(parameterType);
        if (name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
        {
            throw new ArgumentException("Query parameter names cannot contain control characters or line separators.", nameof(name));
        }

        var array = parameterType.IsSZArray;
        var scalar = array ? parameterType.GetElementType()! : parameterType;
        scalar = Nullable.GetUnderlyingType(scalar) ?? scalar;
        var type = scalar switch
        {
            _ when scalar == typeof(long) || scalar == typeof(ulong) => "number | bigint",
            _ when scalar == typeof(bool) => "boolean",
            _ when scalar.IsEnum => "string | number",
            _ when scalar == typeof(string) || scalar == typeof(char) || scalar == typeof(Guid) || scalar == typeof(Uri)
                || scalar == typeof(DateOnly) || scalar == typeof(TimeOnly) || scalar == typeof(TimeSpan)
                || scalar == typeof(DateTime) || scalar == typeof(DateTimeOffset) => "string",
            _ when (scalar.IsPrimitive && scalar != typeof(IntPtr) && scalar != typeof(UIntPtr)) || scalar == typeof(decimal) => "number",
            _ => throw new ArgumentException($"Unsupported route query type '{parameterType}'. Use a scalar or an array of scalars.", nameof(parameterType)),
        };
        if (array)
        {
            type = $"Array<{type}>";
        }

        return builder.WithMetadata(new InertiaRouteQuery(name, type, required));
    }
}

internal sealed record InertiaRouteComponent(string Name, bool Automatic);

internal sealed record InertiaRouteQuery(string Name, string Type, bool Required);

/// <summary>Marks an endpoint that renders Inertia pages.</summary>
internal sealed class InertiaPageEndpoint
{
    public static readonly InertiaPageEndpoint Instance = new();

    private InertiaPageEndpoint() { }
}
