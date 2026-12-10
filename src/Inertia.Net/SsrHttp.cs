using System.Diagnostics.CodeAnalysis;

namespace Inertia.Net;

/// <summary>
/// The trimming switch for SSR over HTTP (the Node server, a remote renderer, the Vite dev server). With
/// <c>&lt;InertiaSsrHttp&gt;false&lt;/InertiaSsrHttp&gt;</c> a trimmed or Native AOT app leaves out the HTTP renderer, the SSR client factory
/// and its handlers (about 0.3 MB) and renders only with an embedded engine. HttpClient itself stays: Data Protection's certificate code uses it.
/// </summary>
internal static class SsrHttp
{
    internal const string Switch = "Inertia.Net.Ssr.Http.IsSupported";

    [FeatureSwitchDefinition(Switch)]
    internal static bool IsSupported { get; } = !AppContext.TryGetSwitch(Switch, out var supported) || supported;
}
