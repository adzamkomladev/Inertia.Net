using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>Server-side rendering inside the app's process with QuickJS.</summary>
public static class QuickJsSsrExtensions
{
    /// <summary>
    /// Renders pages with the embedded bundle (<see cref="QuickJsSsrOptions.BundlePath"/>) on QuickJS threads in the app's process,
    /// instead of a Node.js SSR server. Sets <see cref="SsrOptions.Mode"/> to <see cref="SsrMode.Preferred"/> when it is
    /// <see cref="SsrMode.Disabled"/>. The render cache, <see cref="SsrOptions.Timeout"/>, <see cref="SsrOptions.MaxResponseBytes"/>,
    /// render slots, circuit breaker and failure callback apply as for a server. Not combined with <see cref="SsrOptions.UseNodeProcess"/>
    /// or <see cref="SsrOptions.Urls"/>. While the Vite dev server runs, pages render through it.
    /// </summary>
    /// <exception cref="ArgumentException">A setting is out of range.</exception>
    public static SsrOptions UseQuickJs(this SsrOptions ssr, Action<QuickJsSsrOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(ssr);
        var options = new QuickJsSsrOptions();
        configure?.Invoke(options);
        if (string.IsNullOrWhiteSpace(options.BundlePath)) throw new ArgumentException("QuickJsSsrOptions.BundlePath must be set.", nameof(configure));
        if (options.Workers is < 1 or > 64) throw new ArgumentException("QuickJsSsrOptions.Workers must be between 1 and 64.", nameof(configure));
        if (options.RecycleAfterRenders < 1) throw new ArgumentException("QuickJsSsrOptions.RecycleAfterRenders must be at least 1.", nameof(configure));
        if (options.MaxHeapBytes < 1) throw new ArgumentException("QuickJsSsrOptions.MaxHeapBytes must be positive.", nameof(configure));
        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentException("QuickJsSsrOptions.StartupTimeout must be a positive timer duration.", nameof(configure));
        if (options.MemoryLimitBytes < 1024 * 1024) throw new ArgumentException("QuickJsSsrOptions.MemoryLimitBytes must be at least 1 MiB.", nameof(configure));

        return ssr.UseEngine(nameof(UseQuickJs), services =>
        {
            var environment = services.GetRequiredService<IHostEnvironment>();
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Inertia.Net.Ssr.QuickJs");
            return ReloadingSsrEngine.Create(options.BundlePath, environment.ContentRootPath,
                options.ReloadBundleOnChange && environment.IsDevelopment(),
                () => new QuickJsEngine(options, ssr, environment.ContentRootPath, logger), logger);
        }, capacity: options.Workers);
    }
}
