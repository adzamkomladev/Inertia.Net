using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

/// <summary>Leaves pending page state untouched on background endpoints, including redirects.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaIgnoreStateAttribute : Attribute;

/// <summary>Forces <c>Cache-Control: no-store</c> on rendered pages and bypasses Inertia output caching.
/// Configure history, prop caching and SSR retention independently.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaNoStoreAttribute : Attribute;

/// <summary>
/// Forces encrypted history and no-store, skips DevTools recording, prewarming, page and prop caching,
/// once props and changed-row negotiation. SSR still runs when enabled. The built-in gateway suppresses
/// renderer failure details and the failure callback. Apply authorization separately.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaSensitiveAttribute : Attribute
{
    internal static bool NoStore(HttpContext http) =>
        http.Features.Get<InertiaFeature>()?.Sensitive == true ||
        http.GetEndpoint()?.Metadata is { } metadata &&
        (metadata.GetMetadata<InertiaNoStoreAttribute>() is not null || metadata.GetMetadata<InertiaSensitiveAttribute>() is not null);
}

/// <summary>
/// Encrypts the browser history of the Inertia pages of an endpoint, route group or MVC controller, like
/// <c>httpContext.Inertia().EncryptHistory()</c> in every handler. A handler's own call wins.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaEncryptHistoryAttribute(bool encrypt = true) : Attribute
{
    /// <summary>Whether the history is encrypted.</summary>
    public bool Encrypt { get; } = encrypt;
}

/// <summary>The SSR mode of the Inertia pages of an endpoint, route group or MVC controller. <c>Render(...).WithSsr(...)</c> wins.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaSsrAttribute(SsrMode mode) : Attribute
{
    /// <summary>The SSR mode.</summary>
    public SsrMode Mode { get; } = mode;
}

/// <summary>The root view of the Inertia pages of an endpoint, route group or MVC controller. <c>Render(...).WithRootView(...)</c> wins.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class InertiaRootViewAttribute(string rootView) : Attribute
{
    /// <summary>The root view, relative to the content root (a Razor view name with <c>UseRazorRootView</c>).</summary>
    public string RootView { get; } = rootView ?? throw new ArgumentNullException(nameof(rootView));
}

/// <summary>A prop shared with the Inertia pages of an endpoint or route group.</summary>
internal sealed record InertiaEndpointShare(string Key, object? Value);

internal sealed record InertiaLazyEndpointShare(Func<HttpContext, object?> Factory);

/// <summary>Inertia settings for an endpoint or a route group, such as an admin area.</summary>
public static class InertiaEndpointConventionExtensions
{
    /// <summary>Skips loading, saving and clearing pending Inertia page state on background endpoints.</summary>
    public static TBuilder WithoutInertiaState<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaIgnoreStateAttribute());
    }

    /// <summary>Applies <see cref="InertiaSensitiveAttribute"/> to this endpoint or group. Takes precedence over individual caching and history settings.</summary>
    public static TBuilder WithInertiaSensitive<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaSensitiveAttribute());
    }

    /// <summary>Disables HTTP storage and Inertia output caching for these pages, including grouped endpoints.</summary>
    public static TBuilder WithInertiaNoStore<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaNoStoreAttribute());
    }

    /// <summary>
    /// Shares <paramref name="value"/> under <paramref name="key"/> with the Inertia pages of these endpoints, after the app-wide
    /// shares. A share the handler makes itself (<c>httpContext.Inertia().Share</c>) wins, and <c>FlushShared()</c> drops it.
    /// </summary>
    public static TBuilder WithInertiaShare<TBuilder>(this TBuilder builder, string key, object? value) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(key);
        return builder.WithMetadata(new InertiaEndpointShare(key, value));
    }

    /// <summary>Shares the value <paramref name="factory"/> returns for each page render, as <see cref="WithInertiaShare{TBuilder}(TBuilder, string, object?)"/>.</summary>
    public static TBuilder WithInertiaShare<TBuilder>(this TBuilder builder, string key, Func<HttpContext, object?> factory) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(factory);
        return builder.WithInertiaShare(key, (object)factory);
    }

    /// <summary>
    /// Shares a pure value factory with the endpoint's pages. On a partial reload that leaves out the key, the factory is skipped
    /// and the key is still listed in shared props. Use <c>WithInertiaShare</c> for factories with side effects or that return <c>Always</c>.
    /// </summary>
    public static TBuilder WithInertiaLazyShare<TBuilder>(this TBuilder builder, string key, Func<HttpContext, object?> factory)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(factory);
        return builder.WithInertiaShare(key, new InertiaLazyEndpointShare(factory));
    }

    /// <summary>Encrypts the browser history of these endpoints' pages (see <see cref="InertiaEncryptHistoryAttribute"/>).</summary>
    public static TBuilder WithInertiaHistoryEncryption<TBuilder>(this TBuilder builder, bool encrypt = true) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaEncryptHistoryAttribute(encrypt));
    }

    /// <summary>Sets the SSR mode of these endpoints' pages, for example <see cref="SsrMode.Disabled"/> for an admin area.</summary>
    public static TBuilder WithInertiaSsr<TBuilder>(this TBuilder builder, SsrMode mode) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaSsrAttribute(mode));
    }

    /// <summary>Sets the root view of these endpoints' pages.</summary>
    public static TBuilder WithInertiaRootView<TBuilder>(this TBuilder builder, string rootView) where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new InertiaRootViewAttribute(rootView));
    }

    // Applied when a page renders, so the handler's own settings (made before) win.
    internal static void Apply(HttpContext httpContext, ref string? rootView, ref SsrMode? ssrMode)
    {
        if (httpContext.GetEndpoint()?.Metadata is not { Count: > 0 } metadata) return;
        if (metadata.GetMetadata<InertiaSensitiveAttribute>() is not null) httpContext.Inertia().Sensitive = true;
        rootView ??= metadata.GetMetadata<InertiaRootViewAttribute>()?.RootView;
        ssrMode ??= metadata.GetMetadata<InertiaSsrAttribute>()?.Mode;
        if (metadata.GetMetadata<InertiaEncryptHistoryAttribute>() is { } encrypt && httpContext.Inertia() is { HistoryEncrypted: null } feature)
        {
            feature.EncryptHistory(encrypt.Encrypt);
        }

        var shares = metadata.GetOrderedMetadata<InertiaEndpointShare>();
        if (shares.Count == 0) return;
        var page = httpContext.Inertia();
        if (page.SharedDefaultsCleared || page.OmitSharedData) return; // error pages without shared props must not run the factories
        Dictionary<string, object?>? own = page.SharedProps is { } current ? new(current, StringComparer.Ordinal) : null;
        foreach (var share in shares)
        {
            if (own?.ContainsKey(share.Key) == true) continue;
            page.Share(share.Key, share.Value is Func<HttpContext, object?> factory ? factory(httpContext) : share.Value);
        }
    }
}
