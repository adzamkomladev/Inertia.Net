namespace Inertia.Net;

/// <summary>Settings of the embedded QuickJS renderer set by <see cref="QuickJsSsrExtensions.UseQuickJs"/>.</summary>
public sealed class QuickJsSsrOptions
{
    /// <summary>
    /// The embedded bundle, relative to the content root or absolute. Default <c>ssr/embedded.js</c>. A classic script (an IIFE, not an
    /// ES module) that sets <c>globalThis.renderInertiaPage(json)</c> to a function returning, or resolving to, the JSON text of
    /// <c>{"head": string[], "body": string}</c>. It is read and compiled once when the app starts.
    /// </summary>
    public string BundlePath { get; set; } = "ssr/embedded.js";

    /// <summary>Logs bounded JavaScript console messages with the component name. Defaults to false. Bundles should avoid logging sensitive values.</summary>
    public bool LogJavaScriptConsole { get; set; }

    /// <summary>In Development, reloads a changed bundle before the next render and bypasses the render cache. Defaults to false.</summary>
    public bool ReloadBundleOnChange { get; set; }

    /// <summary>
    /// Threads that render, each with its own QuickJS runtime: the renders that run at once. Default half the processor count, between
    /// 1 and 8. Requests beyond them wait in a queue, bounded by <see cref="SsrConcurrencyOptions"/> and <see cref="SsrOptions.Timeout"/>.
    /// </summary>
    public int Workers { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>
    /// Renders after which a worker replaces its runtime with a fresh one, so state a bundle leaves behind cannot grow without bound.
    /// Default 1,000. Workers stagger replacements by up to 25% around this target. A runtime is also replaced after a render that hit the deadline or the memory limit.
    /// </summary>
    public int RecycleAfterRenders { get; set; } = 1000;

    /// <summary>A worker replaces its runtime once the runtime's heap is larger than this, read every 50 renders. Default 64 MiB.</summary>
    public long MaxHeapBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>The most a runtime may allocate; a render that needs more fails as a render error. Default 256 MiB.</summary>
    public long MemoryLimitBytes { get; set; } = 256L * 1024 * 1024;

    /// <summary>
    /// How long workers have to load the bundle at startup and when replacing a runtime. A bundle that takes longer is interrupted: with
    /// <see cref="SsrMode.Preferred"/> pages render on the client, with <see cref="SsrMode.Required"/> startup fails. Default 10 seconds.
    /// </summary>
    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
