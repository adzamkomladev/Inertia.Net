using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>Configures embedded V8 server-side rendering on Linux x64 with glibc 2.39 or newer, or on Windows x64 or arm64.</summary>
public static class V8SsrExtensions
{
    /// <summary>
    /// Uses dedicated in-process V8 workers to render a trusted bundled script. When SSR is disabled,
    /// sets <see cref="SsrOptions.Mode"/> to <see cref="SsrMode.Preferred"/>.
    /// The existing render deadline, cache, concurrency limits and fallback policy apply.
    /// </summary>
    /// <exception cref="ArgumentException">A V8 setting is out of range.</exception>
    public static SsrOptions UseV8(this SsrOptions ssr, Action<V8SsrOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(ssr);
        var options = new V8SsrOptions();
        configure?.Invoke(options);
        if (string.IsNullOrWhiteSpace(options.BundlePath))
            throw new ArgumentException("V8SsrOptions.BundlePath must be set.", nameof(configure));
        if (options.Workers is < 1 or > 64)
            throw new ArgumentException("V8SsrOptions.Workers must be between 1 and 64.", nameof(configure));
        if (options.HeapLimitBytes is < 16L * 1024 * 1024 or > 1024L * 1024 * 1024)
            throw new ArgumentException("V8SsrOptions.HeapLimitBytes must be between 16 MiB and 1 GiB.", nameof(configure));
        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentException("V8SsrOptions.StartupTimeout must be a positive timer duration.", nameof(configure));

        return ssr.UseEngine(nameof(UseV8), services =>
        {
            var environment = services.GetRequiredService<IHostEnvironment>();
            var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Inertia.Net.Ssr.V8");
            return ReloadingSsrEngine.Create(options.BundlePath, environment.ContentRootPath,
                options.ReloadBundleOnChange && environment.IsDevelopment(),
                () => new V8SsrEngine(options, ssr, environment.ContentRootPath, logger), logger);
        }, capacity: options.Workers);
    }
}
