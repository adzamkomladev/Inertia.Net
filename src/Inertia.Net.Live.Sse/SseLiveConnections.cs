using System.Buffers;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;

namespace Inertia.Net.Live.Sse;

/// <summary>
/// The open event streams of this app instance, indexed by channel, and the local transport that writes to them. With a backplane
/// every instance gets every message, so a publish looks up its channel instead of scanning every connection.
/// </summary>
internal sealed class SseLiveConnections : IInertiaLiveLocalTransport
{
    private readonly ConcurrentDictionary<string, SseConnection> _connections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, SseConnection>> _channels = new(StringComparer.Ordinal);
    private readonly Lock _gate = new(); // Add and Remove only: an empty channel entry is dropped without racing a join

    public int Count => _connections.Count;

    internal SseConnection[] Snapshot() => [.. _connections.Values];

    public void Add(SseConnection connection)
    {
        lock (_gate)
        {
            _connections[connection.Id] = connection;
            foreach (var key in connection.Channels)
            {
                // Concurrency level 1: writers already hold _gate, and the default (one lock per core) costs ~3 KB per channel on a 64-core
                // machine, paid for every private channel.
                _channels.GetOrAdd(key, static _ => new(1, 1, StringComparer.Ordinal))[connection.Id] = connection;
            }
        }
    }

    public void Remove(SseConnection connection)
    {
        lock (_gate)
        {
            if (!_connections.TryRemove(new(connection.Id, connection))) return;
            // Add and Remove both hold _gate, so a channel found here is still there on the next line.
            foreach (var key in connection.Channels.Where(_channels.ContainsKey))
            {
                var members = _channels[key];
                members.TryRemove(new(connection.Id, connection));
                if (members.IsEmpty) _channels.TryRemove(key, out _);
            }
        }
    }

    public ValueTask DeliverAsync(LiveMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var key = message.Channel.Key;
        if (!_channels.TryGetValue(key, out var members)) return default;
        byte[]? data = null; // encoded once, shared by every subscriber's queue
        // Enumerating the dictionary itself avoids the snapshot .Values takes on every publish.
        foreach (var (_, connection) in members)
        {
            if (connection.Id == message.ExceptSocketId) continue;
            data ??= Event(key, message.Payload);
            // A connection that cannot keep up is closed: its client reconnects and reloads its live props, so nothing is lost.
            if (!connection.TryEnqueue(data)) connection.Close();
        }

        return default;
    }

    public ValueTask ResyncAsync(CancellationToken cancellationToken = default)
    {
        // Ending every stream makes each EventSource reconnect, and a reconnect reloads the page's live props. Each stream first sends
        // a random retry delay, so the reloads after a backplane failover spread out instead of arriving at once.
        foreach (var connection in _connections.Values)
        {
            connection.RetryAfter = TimeSpan.FromMilliseconds(Random.Shared.Next(1_000, (int)ResyncSpread.TotalMilliseconds));
            connection.Close();
        }

        return default;
    }

    /// <summary>The longest reconnect delay a resync asks for.</summary>
    internal static readonly TimeSpan ResyncSpread = TimeSpan.FromSeconds(10);

    private static byte[] Event(string channel, JsonElement payload)
    {
        // Sized for the whole event: Utf8JsonWriter asks for 4 KB more whenever the first buffer runs out.
        var buffer = new ArrayBufferWriter<byte>(System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(payload).Length + channel.Length * 6 + 32);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("channel", channel);
            writer.WritePropertyName("payload");
            // WriteTo, not the raw bytes: an SSE data line must not contain the newlines an indented payload would carry.
            payload.WriteTo(writer);
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}

internal sealed class SseConnection(string id, HashSet<string> channels, int capacity, TimeProvider? clock = null)
{
    public string Id { get; } = id;

    public HashSet<string> Channels { get; } = channels;

    public int Capacity { get; } = capacity;

    /// <summary>How long a closed stream may take to finish writing before its connection is aborted.</summary>
    public TimeSpan AbortAfter { get; init; } = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closed;

    /// <summary>Set before <see cref="Close"/> to send a <c>retry:</c> delay as the stream's last event.</summary>
    public TimeSpan? RetryAfter { get; set; }

    // One slot beyond Capacity is the heartbeat's (see TryEnqueue): a queued ping never makes an event overflow the queue.
    public Channel<byte[]> Queue { get; } = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(capacity + 1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.Wait, // TryWrite fails when full instead of dropping an event silently
    });

    /// <summary>1 while the stream's idle ping is in <see cref="Queue"/>; at most one is ever queued.</summary>
    internal int PingQueued;

    // Events in the queue, counted apart from the ping so that a heartbeat never makes an event look like an overflow.
    private int _events;

    /// <summary>Queues a live event unless <see cref="Capacity"/> events are already waiting.</summary>
    public bool TryEnqueue(byte[] data)
    {
        if (Interlocked.Increment(ref _events) <= Capacity && Queue.Writer.TryWrite(data)) return true;
        Interlocked.Decrement(ref _events);
        return false;
    }

    /// <summary>Called by the stream for each event it takes from <see cref="Queue"/>.</summary>
    public void Dequeued() => Interlocked.Decrement(ref _events);

    /// <summary>Aborts the HTTP connection (set by the endpoint).</summary>
    public Action? Abort { get; set; }

    /// <summary>
    /// Ends the stream, so its client reconnects and reloads. A write blocked on a stalled client never sees the end of the queue, so
    /// the connection is aborted if the stream has not ended after <see cref="AbortAfter"/>.
    /// </summary>
    public void Close()
    {
        Queue.Writer.TryComplete();
        if (Interlocked.Exchange(ref _closed, 1) != 0 || Abort is not { } abort) return;
        _ = AbortUnlessEndedAsync(_ended.Task, AbortAfter, clock ?? TimeProvider.System, abort);
    }

    private static async Task AbortUnlessEndedAsync(Task ended, TimeSpan after, TimeProvider clock, Action abort)
    {
        try
        {
            await ended.WaitAsync(after, clock);
        }
        catch (TimeoutException)
        {
            // WaitAsync's continuation can lose to the timer even though Ended has already completed.
            if (!ended.IsCompleted) abort();
        }
    }

    /// <summary>Called when the stream has ended: no abort is needed any more.</summary>
    public void Ended()
    {
        _ended.TrySetResult();
    }
}

/// <summary>The stream request as the <see cref="Live.SignalR.ILiveChannelAuthorizer"/> sees a hub caller.</summary>
internal sealed class SseCallerContext(HttpContext http, string connectionId) : HubCallerContext
{
    public override string ConnectionId => connectionId;

    public override string? UserIdentifier => http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    public override ClaimsPrincipal? User => http.User;

    public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();

    public override IFeatureCollection Features => http.Features;

    public override CancellationToken ConnectionAborted => http.RequestAborted;

    public override void Abort() => http.Abort();
}
