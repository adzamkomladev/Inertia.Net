using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Inertia.Net;

// Keep the shared named client's headers and delegating handlers. Group render and owned health
// connections by their connect timeout, and keep connection-closing probes out of render pools.
internal sealed class SsrHttpTransport : HttpMessageHandler
{
    internal static readonly HttpRequestOptionsKey<string> MountKey = new("Inertia.Net.Ssr.Mount");
    internal static readonly HttpRequestOptionsKey<bool> OwnedHealthProbeKey = new("Inertia.Net.Ssr.OwnedHealthProbe");
    private readonly HttpMessageInvoker _default;
    private readonly Dictionary<string, HttpMessageInvoker> _mounts;
    private readonly Dictionary<string, HttpMessageInvoker> _health;
    private readonly HttpMessageInvoker[] _pools;

    private SsrHttpTransport(HttpMessageInvoker defaultPool, Dictionary<string, HttpMessageInvoker> mounts,
        Dictionary<string, HttpMessageInvoker> health, HttpMessageInvoker[] pools)
    {
        _default = defaultPool;
        _mounts = mounts;
        _health = health;
        _pools = pools;
    }

    internal static HttpMessageHandler Create(IServiceProvider services, Func<TimeSpan, HttpMessageHandler>? createPool = null)
    {
        createPool ??= static timeout => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = timeout,
        };
        var options = services.GetRequiredService<IOptionsMonitor<InertiaOptions>>();
        var defaultSsr = options.CurrentValue.Ssr;
        var timeout = defaultSsr.ConnectTimeout;
        var names = services.GetRequiredService<InertiaMounts>().Names;
        var configured = names.Where(name => name.Length > 0)
            .Select(name => (Name: name, Ssr: options.Get(name).Ssr)).ToArray();
        var renderGroups = configured.Where(mount => mount.Ssr.ConnectTimeout != timeout)
            .GroupBy(mount => mount.Ssr.ConnectTimeout).ToArray();
        var healthGroups = configured.Prepend((Name: Options.DefaultName, Ssr: defaultSsr))
            .Where(mount => mount.Ssr is { Mode: not SsrMode.Disabled, NodeProcess: not null })
            .GroupBy(mount => mount.Ssr.ConnectTimeout).ToArray();
        var handler = createPool(timeout);
        if (renderGroups.Length == 0 && healthGroups.Length == 0) return handler;

        var defaultPool = new HttpMessageInvoker(handler);
        var pools = new List<HttpMessageInvoker> { defaultPool };
        var mounts = CreatePools(renderGroups);
        var health = CreatePools(healthGroups);
        return new SsrHttpTransport(defaultPool, mounts, health, [.. pools]);

        Dictionary<string, HttpMessageInvoker> CreatePools(IEnumerable<IGrouping<TimeSpan, (string Name, SsrOptions Ssr)>> groups)
        {
            var routes = new Dictionary<string, HttpMessageInvoker>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var pool = new HttpMessageInvoker(createPool(group.Key));
                pools.Add(pool);
                foreach (var mount in group) routes.Add(mount.Name, pool);
            }
            return routes;
        }
    }

    private HttpMessageInvoker Select(HttpRequestMessage request)
    {
        var mount = request.Options.TryGetValue(MountKey, out var name) ? name : Options.DefaultName;
        if (request.Options.TryGetValue(OwnedHealthProbeKey, out var health) && health && _health.TryGetValue(mount, out var probePool))
            return probePool;
        return _mounts.TryGetValue(mount, out var pool) ? pool : _default;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Select(request).SendAsync(request, cancellationToken);

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Select(request).Send(request, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var pool in _pools) pool.Dispose();
        }
        base.Dispose(disposing);
    }
}
