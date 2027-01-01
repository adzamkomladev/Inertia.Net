using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

/// <summary>Registers Inertia.Net services.</summary>
public static class InertiaServiceCollectionExtensions
{
    /// <summary>
    /// The configuration key that sets <see cref="ViteOptions.DevServerUrl"/> of the default mount when code leaves it null, in the
    /// Development environment only.
    /// </summary>
    internal const string DevServerUrlKey = "Inertia:Vite:DevServerUrl";

    private static readonly Action<ILogger, string, Exception?> DevServerUrlIgnored = LoggerMessage.Define<string>(LogLevel.Warning,
        new EventId(1, "ViteDevServerUrlIgnored"),
        "The configuration key {Key} is ignored outside the Development environment. Set o.Vite.DevServerUrl in code to use a Vite dev server there.");

    /// <summary>
    /// Validates production SSR settings at startup for every enabled mount. Requires reduced log details
    /// and strict HTTP or managed Node configuration. Embedded engines require reduced details only.
    /// </summary>
    /// <param name="services">The service collection containing the Inertia mounts.</param>
    /// <param name="allowServer">Approves an external renderer URL for a mount (empty name for the default).
    /// When omitted only loopback URLs are allowed. Managed Node and embedded engines have no external URL.</param>
    public static IServiceCollection RequireProductionInertiaSsr(this IServiceCollection services, Func<string, Uri, bool>? allowServer = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddSingleton<IValidateOptions<InertiaOptions>>(new ProductionSsrValidator(allowServer));
    }

    private sealed class ProductionSsrValidator(Func<string, Uri, bool>? allowServer) : IValidateOptions<InertiaOptions>
    {
        public ValidateOptionsResult Validate(string? name, InertiaOptions options)
        {
            var ssr = options.Ssr;
            if (ssr.Mode == SsrMode.Disabled) return ValidateOptionsResult.Success;
            var mount = string.IsNullOrEmpty(name) ? "default" : name;
            if (!ssr.ReduceLogDetails) return ValidateOptionsResult.Fail($"Inertia mount '{mount}' requires Ssr.ReduceLogDetails.");
            if (ssr.EngineFactory is not null) return ValidateOptionsResult.Success;
            if (!ssr.StrictConfiguration) return ValidateOptionsResult.Fail($"Inertia mount '{mount}' requires Ssr.StrictConfiguration.");
            if (ssr.NodeProcess is not null) return ValidateOptionsResult.Success;
            foreach (var url in SsrGateway.EndpointUrls(ssr))
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !(allowServer?.Invoke(name ?? "", uri) ?? uri.IsLoopback))
                    return ValidateOptionsResult.Fail($"Inertia mount '{mount}' has an unapproved SSR destination.");
            }
            return ValidateOptionsResult.Success;
        }
    }

#pragma warning disable RS0027 // the shipped overload keeps its optional parameter; the named overload is new
    /// <summary>Adds the Inertia.Net services and the options of the default mount.</summary>
    public static IServiceCollection AddInertia(this IServiceCollection services, Action<InertiaOptions>? configure = null) =>
        AddInertia(services, Options.DefaultName, configure);
#pragma warning restore RS0027

    /// <summary>
    /// Adds the Inertia.Net services and the options of the mount <paramref name="name"/>: its own shared props, asset version,
    /// state cookie (default <c>.Inertia.State.{name}</c>), root view, Vite manifest and SSR. Select the mount with
    /// <c>app.UseInertia(name)</c>, usually in an <c>app.Map("/path", ...)</c> branch. A keyed <see cref="IInertiaRootView"/>
    /// registered under <paramref name="name"/> replaces the mount's root template. <c>""</c> is the default mount.
    /// Calling it again for the same name adds to that mount's configuration.
    /// </summary>
    public static IServiceCollection AddInertia(this IServiceCollection services, string name, Action<InertiaOptions>? configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);
        var options = services.AddOptions<InertiaOptions>(name);
        var mounts = GetMounts(services);
        var firstMount = mounts.Names.Count == 0;
        if (mounts.Names.Add(name) && name.Length > 0)
        {
            options.Configure(o =>
            {
                o.Mount = name;
                o.State.CookieName = InertiaStateOptions.DefaultCookieName + "." + name;
                o.State.PreviousUrlCookieName = InertiaStateOptions.DefaultPreviousUrlCookieName + "." + name;
            });
            AddMount(services, name);
        }

        if (configure is not null)
        {
            options.Configure(configure);
        }

        if (name.Length == 0)
        {
            // An orchestrator (Inertia.Net.Aspire.Hosting's WithInertiaVite) passes the Vite dev server it runs as configuration:
            // Inertia__Vite__DevServerUrl. A value set in code wins. Only Development honours it: a stray variable in production
            // would load every page's scripts from that origin.
            // shortcut: only the default mount reads it; give named mounts their own key if multi-mount apps need it.
            options.PostConfigure<IServiceProvider>(static (o, sp) =>
            {
                if (o.Vite.DevServerUrl is not null || sp.GetService<IConfiguration>()?[DevServerUrlKey] is not { Length: > 0 } url) return;
                if (sp.GetService<IHostEnvironment>()?.IsDevelopment() == true)
                {
                    o.Vite.DevServerUrl = url;
                    return;
                }

                if (sp.GetService<ILoggerFactory>() is { } loggers)
                    DevServerUrlIgnored(loggers.CreateLogger("Inertia.Net.Vite"), DevServerUrlKey, null);
            });
        }

        options.ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<InertiaOptions>, InertiaOptionsValidator>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddMetrics();
        services.TryAddSingleton<InertiaMetrics>();
        services.TryAddSingleton<InertiaRefreshQueue>();
        services.AddHostedService(sp => sp.GetRequiredService<InertiaRefreshQueue>());
        services.TryAddSingleton<ViteAssets>();
        services.TryAddSingleton<IInertiaRootView, RootTemplateView>();
        services.AddMemoryCache(); // the default cache store keeps InertiaProp.Cache() values in it
        services.TryAddSingleton<IInertiaCacheStore, MemoryInertiaCacheStore>();
        services.TryAddSingleton<DeferredStores>();
        services.AddHostedService(sp => sp.GetRequiredService<DeferredStores>());
        services.TryAddSingleton<InertiaCaching>();
        services.TryAddSingleton<IInertiaCache, InertiaCache>();
        services.TryAddSingleton<InertiaPageWriter>();
        services.TryAddSingleton<PageComponentCheck>();
        if (firstMount && SsrHttp.IsSupported)
        {
            // Applications can supply their own primary handler or delegating handlers on this shared named client.
            // The transport recycles its own connections (PooledConnectionLifetime), so the factory never rebuilds the pool under load.
            services.AddHttpClient(SsrGateway.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan).RemoveAllLoggers();
            services.Configure<HttpClientFactoryOptions>(SsrGateway.HttpClientName, o => o.HttpMessageHandlerBuilderActions.Insert(0,
                static builder => builder.PrimaryHandler = SsrHttpTransport.Create(builder.Services)));
        }
        services.TryAddSingleton<SsrGateway>();
        services.TryAddSingleton<IInertiaSsrRenderer>(static sp => sp.GetRequiredService<SsrGateway>());
        if (firstMount)
        {
            // One for the app: it warms the paths of every mount through the whole pipeline.
            services.TryAddSingleton<SsrPrewarmer>();
            services.TryAddSingleton<IInertiaSsrPrewarmDiagnostics>(static sp => sp.GetRequiredService<SsrPrewarmer>());
            services.TryAddSingleton<IInertiaSsrPrewarmer>(static sp => sp.GetRequiredService<SsrPrewarmer>());
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(static sp => sp.GetRequiredService<SsrPrewarmer>());
            services.AddSingleton<IHostedService>(static sp => sp.GetRequiredService<SsrPrewarmer>());
        }
        services.TryAddSingleton<SsrNodeProcess>();
        services.AddHostedService(sp => sp.GetRequiredService<SsrNodeProcess>()); // no-op unless o.Ssr.UseNodeProcess()
        services.AddHostedService<InertiaTypeScriptWriter>(); // no-op unless o.TypeScript.OutputPath is set, in Development
        services.AddHostedService<ViteDevServer>(); // no-op unless o.Vite.StartDevServer is set, in Development
        if (InertiaTypeScriptWriter.IsGenerateOnly)
        {
            // Registered after the web host's server, so it wins: the app builds its endpoints but never listens.
            services.AddSingleton<Microsoft.AspNetCore.Hosting.Server.IServer, GenerateOnlyServer>();
        }
        services.TryAddSingleton<VersionProvider>();
        // Only the state cookie needs Data Protection: leave out its key-ring warm-up at startup (System.Private.Xml, about 5 MB of RSS),
        // so the ring loads on the first flash. An app that registered Data Protection first keeps it, and a later AddDataProtection()
        // (cookie auth, antiforgery, the app) adds it back.
        var appWarmsKeyRing = services.Any(IsKeyRingWarmUp);
        services.AddDataProtection();
        if (!appWarmsKeyRing)
        {
            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (IsKeyRingWarmUp(services[i])) services.RemoveAt(i);
            }
        }
        services.TryAddSingleton<IInertiaStateStore>(sp => sp.GetRequiredService<IOptions<InertiaOptions>>().Value.State.UsesSession
            ? ActivatorUtilities.CreateInstance<SessionInertiaStateStore>(sp)
            : ActivatorUtilities.CreateInstance<CookieInertiaStateStore>(sp));
        return services;
    }

    private static bool IsKeyRingWarmUp(ServiceDescriptor descriptor) =>
        descriptor.ServiceType == typeof(IHostedService)
        && descriptor.ImplementationType?.FullName == "Microsoft.AspNetCore.DataProtection.Internal.DataProtectionHostedService";

    private static InertiaMounts GetMounts(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => d.ServiceType == typeof(InertiaMounts) && !d.IsKeyedService)?.ImplementationInstance is InertiaMounts mounts)
        {
            return mounts;
        }

        mounts = new InertiaMounts();
        services.AddSingleton(mounts);
        return mounts;
    }

    // The per-mount services of a named mount, keyed by its name; the default mount keeps the unkeyed registrations above.
    private static void AddMount(IServiceCollection services, string name)
    {
        services.AddKeyedSingleton(name, (sp, _) => new ViteAssets(MountOptions(sp, name), sp.GetRequiredService<IHostEnvironment>(), sp.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton(name, (sp, _) => new VersionProvider(MountOptions(sp, name), sp.GetRequiredKeyedService<ViteAssets>(name)));
        services.AddKeyedSingleton(name, (sp, _) => new PageComponentCheck(MountOptions(sp, name), sp.GetRequiredService<IHostEnvironment>(), sp.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton(name, (sp, _) => ActivatorUtilities.CreateInstance<SsrNodeProcess>(sp, MountOptions(sp, name), sp.GetRequiredKeyedService<ViteAssets>(name)));
        services.AddKeyedSingleton(name, (sp, _) => ActivatorUtilities.CreateInstance<SsrGateway>(sp,
            MountOptions(sp, name), sp.GetRequiredKeyedService<ViteAssets>(name), sp.GetRequiredKeyedService<SsrNodeProcess>(name)));
        services.AddKeyedSingleton<IInertiaSsrRenderer>(name, (sp, _) => sp.GetRequiredKeyedService<SsrGateway>(name));
        services.AddKeyedSingleton(name, (sp, _) => ActivatorUtilities.CreateInstance<InertiaPageWriter>(sp,
            MountOptions(sp, name), sp.GetRequiredKeyedService<VersionProvider>(name), sp.GetRequiredKeyedService<PageComponentCheck>(name)));
        services.TryAddKeyedSingleton<IInertiaRootView>(name, (sp, _) => new RootTemplateView(sp.GetRequiredService<IHostEnvironment>(),
            sp.GetRequiredKeyedService<ViteAssets>(name), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredKeyedService<IInertiaSsrRenderer>(name)));
        services.TryAddKeyedSingleton<IInertiaStateStore>(name, (sp, _) => MountOptions(sp, name).Value.State.UsesSession
            ? ActivatorUtilities.CreateInstance<SessionInertiaStateStore>(sp, MountOptions(sp, name))
            : ActivatorUtilities.CreateInstance<CookieInertiaStateStore>(sp, MountOptions(sp, name)));
        // Not AddHostedService: it skips a second hosted service of the same type, and each mount needs its own.
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredKeyedService<SsrNodeProcess>(name));
        services.AddSingleton<IHostedService>(sp => new ViteDevServer(MountOptions(sp, name), sp.GetRequiredKeyedService<ViteAssets>(name),
            sp.GetRequiredService<IHostEnvironment>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        services.AddSingleton<IHostedService>(sp => ActivatorUtilities.CreateInstance<InertiaTypeScriptWriter>(sp,
            MountOptions(sp, name), sp.GetRequiredKeyedService<InertiaPageWriter>(name)));
    }

    private static IOptions<InertiaOptions> MountOptions(IServiceProvider services, string name) =>
        Options.Create(services.GetRequiredService<IOptionsMonitor<InertiaOptions>>().Get(name));

#pragma warning disable RS0027 // the shipped overload keeps its optional parameter; the named overload is new
    /// <summary>
    /// Registers Inertia error page options and an exception handler. Also call <c>AddInertia()</c>.
    /// Register application exception handlers first if they should take precedence.
    /// </summary>
    public static IServiceCollection AddInertiaErrorPages(this IServiceCollection services, Action<InertiaErrorPagesOptions>? configure = null) =>
        AddInertiaErrorPages(services, Options.DefaultName, configure);
#pragma warning restore RS0027

    /// <summary>
    /// Registers the error pages of the mount <paramref name="name"/> (see <c>AddInertia(name, ...)</c>): its requests render
    /// these components. A named mount without its own error pages leaves its errors to the pipeline. Also call
    /// <c>app.UseInertiaErrorPages()</c> in the mount's branch, before <c>UseInertia(name)</c>, or once before the branch.
    /// </summary>
    public static IServiceCollection AddInertiaErrorPages(this IServiceCollection services, string name, Action<InertiaErrorPagesOptions>? configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(name);
        var options = services.AddOptions<InertiaErrorPagesOptions>(name);
        if (configure is not null) options.Configure(configure);
        options.ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<InertiaErrorPagesOptions>, InertiaErrorPagesOptionsValidator>());
        if (services.FirstOrDefault(d => d.ServiceType == typeof(InertiaErrorPagesRegistration) && !d.IsKeyedService)?.ImplementationInstance is InertiaErrorPagesRegistration registration)
        {
            registration.Mounts.Add(name);
            return services;
        }

        services.AddSingleton(new InertiaErrorPagesRegistration { Mounts = { name } });
        // The built-in middleware needs a fallback even when every registered IExceptionHandler declines.
        services.AddProblemDetails();
        services.AddExceptionHandler<InertiaExceptionHandler>();
        return services;
    }

    /// <summary>
    /// Adds <see cref="IInertiaLive"/>, which publishes live-prop events. Chain a transport (<c>.AddSse()</c> from
    /// <c>Inertia.Net.Live.Sse</c>, <c>.AddSignalR()</c> from <c>Inertia.Net.Live.SignalR</c>), a backplane for several instances or a
    /// separate worker (<c>.AddRedisBackplane()</c>, <c>.AddPostgresBackplane()</c>), or register an <see cref="IInertiaLiveBroadcaster"/>.
    /// Works without <c>AddInertia()</c>, for a worker that only publishes. Safe to call more than once.
    /// </summary>
    public static IInertiaLiveBuilder AddInertiaLive(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddMetrics();
        services.TryAddSingleton<InertiaMetrics>();
        services.TryAddSingleton<IInertiaLive, InertiaLive>();
        services.TryAddSingleton<LiveBackplaneRelay>();
        services.TryAddSingleton<IInertiaLiveBroadcaster>(static sp => sp.GetRequiredService<LiveBackplaneRelay>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LiveBackplaneSubscription>());
        return new InertiaLiveBuilder(services);
    }
}

internal sealed class InertiaErrorPagesRegistration
{
    public HashSet<string> Mounts { get; } = new(StringComparer.Ordinal);
}

/// <summary>The mount names registered with <c>AddInertia</c>; <c>""</c> is the default mount.</summary>
internal sealed class InertiaMounts
{
    public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

}
