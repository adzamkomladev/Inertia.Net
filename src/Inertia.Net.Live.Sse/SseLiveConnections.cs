using System.Buffers;
using System.Diagnostics.Metrics;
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
    internal const long DefaultReplayBytes = 4 * 1024 * 1024;

    private readonly long replayBytes;
    private readonly Counter<long>? _closed;
    private readonly Counter<long>? _reconnects;

    public SseLiveConnections(long replayBytes = DefaultReplayBytes, IMeterFactory? meters = null)
    {
        this.replayBytes = replayBytes;
        if (meters?.Create(InertiaDiagnostics.MeterName) is not { } meter) return;
        meter.CreateObservableUpDownCounter("inertia.live.sse.streams", () => _connections.Count, "{stream}", "Open SSE live streams on this instance.");
        _closed = meter.CreateCounter<long>("inertia.live.sse.closed", "{stream}",
            "SSE streams the server ended: reason = overflow (the client fell behind), resync (a backplane gap) or shutdown.");
        _reconnects = meter.CreateCounter<long>("inertia.live.sse.reconnects", "{stream}",
            "SSE streams that reconnected with Last-Event-ID: outcome = resumed (replayed) or reload (the client reloads its live props).");
    }

    private readonly ConcurrentDictionary<string, SseConnection> _connections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, SseConnection>> _channels = new(StringComparer.Ordinal);
    // Add, Remove and Deliver: an empty channel entry is dropped without racing a join, and a resumed stream's replay and its queue
    // neither overlap nor leave a gap.
    private readonly Lock _gate = new();

    // The latest events in delivery order, so a stream that reconnects with Last-Event-ID gets what it missed instead of reloading.
    // Ids are "{epoch}.{seq}": a resync or a restart starts a new epoch, and an id from another epoch (or instance) is not resumed.
    private readonly Queue<Recent> _recent = new();
    private long _recentBytes;
    private long _seq;
    private string _epoch = NewEpoch();

    public int Count => _connections.Count;

    internal SseConnection[] Snapshot() => [.. _connections.Values];

    /// <summary>Registers <paramref name="connection"/>; with a <paramref name="lastEventId"/> still in the buffer, sets what it missed.</summary>
    /// <returns>True when the stream resumes: <see cref="SseConnection.Replay"/> holds every event of its channels after <paramref name="lastEventId"/>.</returns>
    public bool Add(SseConnection connection, string? lastEventId = null)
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

            var resumed = !string.IsNullOrEmpty(lastEventId) && TryResume(connection, lastEventId);
            if (!string.IsNullOrEmpty(lastEventId)) _reconnects?.Add(1, new KeyValuePair<string, object?>("outcome", resumed ? "resumed" : "reload"));
            // The stream's starting point, sent with `connected`: a stream that gets no event before it drops can still resume. A
            // resumed stream keeps the id it came with until its replay arrives.
            if (replayBytes > 0) connection.Position = resumed ? lastEventId : $"{_epoch}.{_seq}";
            return resumed;
        }
    }

    private bool TryResume(SseConnection connection, string lastEventId)
    {
        if (!TryParseId(lastEventId, out var last)) return false;
        // Resumable when nothing after `last` was evicted: the oldest kept event is at most the next one.
        if (last == _seq)
        {
            connection.Replay = [];
            return true;
        }
        if (_recent.Count == 0 || _recent.Peek().Seq > last + 1) return false;
        connection.Replay = [.. _recent.Where(e => e.Seq > last && connection.Channels.Contains(e.Message.Channel.Key)).Select(Frame)];
        // Encoding a previously unseen frame grows the history. Finish enumerating before we evict.
        TrimReplay();
        return true;
    }

    // A kept event. Its frame is encoded on first use (a subscriber here, or a replay): with a backplane every instance keeps every
    // message, mostly for channels it has no stream on.
    private sealed class Recent(long seq, LiveMessage message)
    {
        public long Seq { get; } = seq;
        public LiveMessage Message { get; } = message;
        public byte[]? Frame { get; set; }
        // Measured: a kept message costs its payload plus ~400 bytes (the cloned JsonDocument, LiveMessage and this entry).
        public int Size { get; set; } = System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(message.Payload).Length + 400;
    }

    // Under _gate: the epoch is the entry's own, since a new epoch empties _recent.
    private byte[] Frame(Recent entry)
    {
        if (entry.Frame is null)
        {
            entry.Frame = Event(entry.Message.Channel.Key, entry.Message.Payload, $"{_epoch}.{entry.Seq}");
            entry.Size += entry.Frame.Length;
            _recentBytes += entry.Frame.Length;
        }

        return entry.Frame;
    }

    private bool TryParseId(string? id, out long seq)
    {
        seq = 0;
        var dot = id?.LastIndexOf('.') ?? -1;
        return replayBytes > 0 && dot > 0 && id.AsSpan(0, dot).SequenceEqual(_epoch)
            && long.TryParse(id.AsSpan(dot + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seq)
            && seq <= _seq;
    }

    private static string NewEpoch() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));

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
        lock (_gate)
        {
            Recent? entry = null;
            if (replayBytes > 0)
            {
                // Kept even without subscribers here: the stream that will resume it may be the channel's only one, now reconnecting.
                entry = new(++_seq, message);
                _recent.Enqueue(entry);
                _recentBytes += entry.Size;
            }

            if (_channels.TryGetValue(key, out var members))
            {
                byte[]? data = null; // encoded once, shared by every subscriber's queue
                // Enumerating the dictionary itself avoids the snapshot .Values takes on every publish.
                foreach (var (_, connection) in members)
                {
                    if (connection.Id == message.ExceptSocketId) continue;
                    data ??= entry is null ? Event(key, message.Payload, null) : Frame(entry);
                    // A connection that cannot keep up is closed: its client reconnects and resumes, or reloads its live props.
                    if (!connection.TryEnqueue(data) && connection.Close()) Closed("overflow");
                }
            }

            TrimReplay();
        }

        return default;
    }

    private void TrimReplay()
    {
        while (_recentBytes > replayBytes && _recent.Count > 0) _recentBytes -= _recent.Dequeue().Size;
    }

    public ValueTask ResyncAsync(CancellationToken cancellationToken = default)
    {
        // Events were lost: no stream may resume past the gap.
        lock (_gate)
        {
            _epoch = NewEpoch();
            _recent.Clear();
            _recentBytes = 0;
        }

        CloseAll("resync");
        return default;
    }

    /// <summary>
    /// Ends every stream, after a backplane gap or when the app stops: each EventSource reconnects, and a reconnect that is not resumed
    /// reloads the page's live props. Each stream first sends a random retry delay, so the reconnects and reloads spread out instead of
    /// arriving at once.
    /// </summary>
    internal void CloseAll(string reason)
    {
        foreach (var connection in _connections.Values)
        {
            if (CloseWithRetry(connection)) Closed(reason);
        }
    }

    internal static bool CloseWithRetry(SseConnection connection)
    {
        connection.RetryAfter = TimeSpan.FromMilliseconds(Random.Shared.Next(1_000, (int)ResyncSpread.TotalMilliseconds));
        return connection.Close();
    }

    private void Closed(string reason) => _closed?.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>The longest reconnect delay a resync asks for.</summary>
    internal static readonly TimeSpan ResyncSpread = TimeSpan.FromSeconds(10);

    // The whole SSE frame as SseFormatter writes it, "event: inertia\ndata: {json}\n[id: X\n]\n": the stream writes it as is.
    internal static byte[] Event(string channel, JsonElement payload, string? id)
    {
        // Sized for the whole event: Utf8JsonWriter asks for 4 KB more whenever the first buffer runs out.
        using var buffer = new PooledBufferWriter(System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(payload).Length + channel.Length * 6 + 80);
        buffer.Write("event: inertia\ndata: "u8);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("channel", channel);
            writer.WritePropertyName("payload");
            // WriteTo, not the raw bytes: an SSE data line must not contain the newlines an indented payload would carry.
            payload.WriteTo(writer);
            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        if (id is not null)
        {
            buffer.Write("id: "u8);
            System.Text.EncodingExtensions.GetBytes(System.Text.Encoding.ASCII, id, buffer);
            buffer.Write("\n"u8);
        }

        buffer.Write("\n"u8);
        return buffer.WrittenMemory.Span.ToArray();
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

    /// <summary>The missed events a resumed stream writes after <c>connected</c>, before its queue.</summary>
    public byte[][] Replay { get; set; } = [];

    /// <summary>The event id the <c>connected</c> event carries, or null without replay.</summary>
    public string? Position { get; set; }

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
    /// <returns>True when this call ended the stream (not an earlier close, nor the client going away).</returns>
    public bool Close()
    {
        var ended = Queue.Writer.TryComplete();
        if (Interlocked.Exchange(ref _closed, 1) == 0 && Abort is { } abort)
        {
            _ = AbortUnlessEndedAsync(_ended.Task, AbortAfter, clock ?? TimeProvider.System, abort);
        }

        return ended;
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
