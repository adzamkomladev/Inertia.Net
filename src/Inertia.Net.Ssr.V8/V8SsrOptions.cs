namespace Inertia.Net;

/// <summary>Options for the embedded V8 server-side renderer.</summary>
public sealed class V8SsrOptions
{
    /// <summary>
    /// Path to the trusted classic-script bundle, absolute or relative to the content root.
    /// The bundle exposes <c>globalThis.renderInertiaPage(json)</c>. Defaults to <c>ssr/embedded.js</c>.
    /// </summary>
    public string BundlePath { get; set; } = "ssr/embedded.js";

    /// <summary>Logs bounded JavaScript console messages with the component name. Defaults to false. Bundles should avoid logging sensitive values.</summary>
    public bool LogJavaScriptConsole { get; set; }

    /// <summary>In Development, reloads a changed bundle before the next render and bypasses the render cache. Defaults to false.</summary>
    public bool ReloadBundleOnChange { get; set; }

    /// <summary>
    /// Number of dedicated V8 isolates and rendering threads: the renders that run at once. Default half the processor count, between
    /// 1 and 8, as for QuickJS. Each worker costs about 5 MiB plus its heap use.
    /// </summary>
    public int Workers { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>
    /// V8 heap budget in bytes per isolate. Defaults to 128 MiB. Process RSS also includes native memory and the .NET host.
    /// The engine may use temporary headroom to terminate and replace a worker that reaches its limit.
    /// </summary>
    public long HeapLimitBytes { get; set; } = 128L * 1024 * 1024;

    /// <summary>Time allowed to initialize the bundle at startup and when replacing a worker. Defaults to ten seconds.</summary>
    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
