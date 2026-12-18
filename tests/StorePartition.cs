using System.Net;
using System.Net.Sockets;

namespace Inertia.Net;

// Only the suspended host connects through these loopback listeners. Keep accepting during
// the outage, but close retries immediately, including connections to discovered cluster nodes.
internal sealed class StorePartition(Func<Exception, bool> disconnected) : IAsyncDisposable
{
    private static readonly InertiaCacheKey Probe = new(InertiaCacheEntryKind.Ssr, "partition-probe");
    private readonly Dictionary<EndPoint, TcpListener> _listeners = [];
    private readonly List<Task> _acceptors = [];
    private readonly List<Task> _clients = [];
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource _connections = new();

    public IPEndPoint Route(EndPoint destination)
    {
        lock (_listeners)
        {
            if (!_listeners.TryGetValue(destination, out var listener))
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                _listeners.Add(destination, listener);
                _acceptors.Add(AcceptAsync(listener, destination, _stop.Token));
            }
            return (IPEndPoint)listener.LocalEndpoint;
        }
    }

    public async Task DisconnectAsync(IInertiaCacheStore owner, CancellationToken token)
    {
        await CloseConnectionsAsync();
        var failure = await Record.ExceptionAsync(async () => await owner.GetAsync(Probe, token));
        Assert.NotNull(failure);
        Assert.True(disconnected(failure), failure.ToString());
    }

    private Task CloseConnectionsAsync()
    {
        lock (_listeners)
        {
            _connections.Cancel();
            var closed = Task.WhenAll(_clients);
            _clients.Clear();
            return closed;
        }
    }

    public async Task ReconnectAsync(IInertiaCacheStore owner, CancellationToken token)
    {
        lock (_listeners)
        {
            _connections.Dispose();
            _connections = new();
        }
        using var recovery = CancellationTokenSource.CreateLinkedTokenSource(token);
        recovery.CancelAfter(TimeSpan.FromSeconds(12));
        while (true)
        {
            try
            {
                await owner.GetAsync(Probe, recovery.Token);
                return;
            }
            catch (Exception ex) when (disconnected(ex)) { await Task.Delay(50, recovery.Token); }
        }
    }

    private async Task AcceptAsync(TcpListener listener, EndPoint destination, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(stop);
                lock (_listeners)
                {
                    if (_connections.IsCancellationRequested) client.Dispose();
                    else _clients.Add(ForwardAsync(client, destination, _connections.Token));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task ForwardAsync(TcpClient client, EndPoint destination, CancellationToken token)
    {
        using var downstream = client;
        using var upstream = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await upstream.ConnectAsync(destination, token);
            using var server = new NetworkStream(upstream);
            var user = client.GetStream();
            using var closed = CancellationTokenSource.CreateLinkedTokenSource(token);
            var send = user.CopyToAsync(server, closed.Token);
            var receive = server.CopyToAsync(user, closed.Token);
            await Task.WhenAny(send, receive);
            closed.Cancel();
            await Task.WhenAll(send, receive);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await Task.WhenAll(_acceptors);
        await CloseConnectionsAsync();
        _connections.Dispose();
        _stop.Dispose();
    }
}
