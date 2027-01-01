using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.Routing;

namespace Inertia.Net.Testing;

/// <summary>Assertions on the final endpoint metadata, including inherited conventions and attributes.</summary>
public static class InertiaEndpointAssertions
{
    /// <summary>
    /// Checks the endpoint's sensitive flag and optionally its explicit SSR mode. Rejects a cache policy on
    /// a sensitive or no-store endpoint. Test result-level overrides and authorization separately with HTTP requests.
    /// </summary>
    public static void AssertInertiaPolicy(this Endpoint endpoint, bool sensitive, SsrMode? ssr = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var metadata = endpoint.Metadata;
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? "(unnamed)";
        if ((metadata.GetMetadata<InertiaSensitiveAttribute>() is not null) != sensitive)
            throw new InertiaAssertionException($"Expected sensitive={sensitive} on route '{route}'.");
        if (ssr.HasValue && metadata.GetMetadata<InertiaSsrAttribute>()?.Mode != ssr)
            throw new InertiaAssertionException($"Expected explicit SSR mode {ssr} on route '{route}'.");
        if ((sensitive || metadata.GetMetadata<InertiaNoStoreAttribute>() is not null)
            && (metadata.GetMetadata<IOutputCachePolicy>() is not null || metadata.GetMetadata<OutputCacheAttribute>() is not null))
            throw new InertiaAssertionException($"Route '{route}' combines no-store with an output cache policy.");
    }
}
