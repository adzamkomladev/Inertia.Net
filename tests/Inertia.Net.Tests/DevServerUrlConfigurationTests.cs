using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inertia.Net.Tests;

public sealed class DevServerUrlConfigurationTests
{
    private static IOptionsMonitor<InertiaOptions> Build(string? configured, Action<InertiaOptions>? configure = null,
        string environment = "Development", CapturingLoggerProvider? logs = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Inertia:Vite:DevServerUrl"] = configured })
            .Build());
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Path.GetTempPath(), environment));
        if (logs is not null) services.AddLogging(b => b.AddProvider(logs));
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

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Configuration_is_ignored_with_a_warning_outside_development(string environment)
    {
        var logs = new CapturingLoggerProvider();
        Assert.Null(Build("http://localhost:5199", environment: environment, logs: logs).Get("").Vite.DevServerUrl);
        var warning = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("Inertia:Vite:DevServerUrl", warning.Message, StringComparison.Ordinal);

        // Code is explicit, so it still applies anywhere, and nothing is logged.
        var explicitLogs = new CapturingLoggerProvider();
        Assert.Equal("http://code", Build("http://config", o => o.Vite.DevServerUrl = "http://code", environment, explicitLogs).Get("").Vite.DevServerUrl);
        Assert.DoesNotContain(explicitLogs.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public void Without_configuration_nothing_changes()
    {
        var services = new ServiceCollection();
        services.AddInertia();

        Assert.Null(services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<InertiaOptions>>().Get("").Vite.DevServerUrl);
    }
}
