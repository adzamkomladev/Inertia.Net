namespace Inertia.Net;

/// <summary>
/// A renderer that runs in the app's process (an embedded JavaScript engine) instead of SSR servers. An engine package sets it with
/// <see cref="SsrOptions.UseEngine"/>; <see cref="SsrNodeProcess"/> creates, starts and disposes it for its mount, and
/// <see cref="SsrGateway"/> sends renders to it through the same policy, render cache, slots, circuit breaker and metrics as a server.
/// </summary>
internal interface ISsrEngine : IDisposable
{
    /// <summary>The engine's name in logs and failure messages, for instance <c>quickjs</c>.</summary>
    string Name { get; }

    /// <summary>Whether it can take renders: started, with its bundle and native library loaded. Read on every render.</summary>
    bool IsReady { get; }

    /// <summary>Whether a development bundle change can affect subsequent renders.</summary>
    bool ReloadsBundle => false;

    /// <summary>Loads the bundle. A failure is logged and leaves the engine not ready; it does not throw.</summary>
    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Renders <paramref name="pageJson"/>. A cancelled <paramref name="cancellationToken"/> (the render deadline or the request) stops
    /// the render: it returns a <see cref="SsrFailure.Timeout"/> or throws <see cref="OperationCanceledException"/>. Render problems are
    /// returned, not thrown. <paramref name="pageJson"/> is a pooled buffer: it is not read once the returned task has completed.
    /// </summary>
    ValueTask<SsrEngineResult> RenderAsync(ReadOnlyMemory<byte> pageJson, CancellationToken cancellationToken);
}

/// <summary>An engine render: the page (parsed with <see cref="SsrGateway.ParseRender"/>, disposed by the gateway) or why there is none.</summary>
internal readonly record struct SsrEngineResult(SsrRender? Render, SsrFailure Failure = SsrFailure.Unknown, string? Message = null, string? Stack = null)
{
    public static SsrEngineResult Rendered(SsrRender render) => new(render);

    public static SsrEngineResult Failed(SsrFailure failure, string message, string? stack = null) => new(null, failure, message, stack);
}
