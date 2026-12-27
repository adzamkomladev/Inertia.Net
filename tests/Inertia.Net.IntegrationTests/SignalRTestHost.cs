using Inertia.Net.Live.SignalR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

// Disposing a long-polling client can return before the server creates the scope for OnDisconnectedAsync.
internal class SignalRTestHost(WebApplication app) : IAsyncDisposable
{
    public TestServer Server { get; } = app.GetTestServer();
    public IServiceProvider Services => app.Services;

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var connections = Services.GetRequiredService<SignalRLiveConnections>();
            while (connections.All.Any()) await Task.Delay(10, timeout.Token);
            await app.StopAsync(timeout.Token);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
