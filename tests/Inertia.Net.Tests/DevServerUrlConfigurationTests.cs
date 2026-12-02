using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Tests;

public sealed class DevServerUrlConfigurationTests
{
    private static IOptionsMonitor<InertiaOptions> Build(string? configured, Action<InertiaOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Inertia:Vite:DevServerUrl"] = configured })
            .Build());
        services.AddInertia(configure ?? (_ => { }));
        services.AddInertia("admin", _ => { });
        return services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<InertiaOptions>>();
    }

    [Fact]
    public void Configuration_sets_the_dev_server_of_the_default_mount()
    {
        var options = Build("http://localhost:5199");

        Assert.Equal("http://localhost:5199", options.Get("").Vite.DevServerUrl);
        Assert.Null(options.Get("admin").Vite.DevServerUrl);
    }

    [Fact]
    public void A_value_set_in_code_wins_and_an_empty_value_is_ignored()
    {
        Assert.Equal("http://code", Build("http://config", o => o.Vite.DevServerUrl = "http://code").Get("").Vite.DevServerUrl);
        Assert.Null(Build("").Get("").Vite.DevServerUrl);
    }

    [Fact]
    public void Without_configuration_nothing_changes()
    {
        var services = new ServiceCollection();
        services.AddInertia();

        Assert.Null(services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<InertiaOptions>>().Get("").Vite.DevServerUrl);
    }
}
