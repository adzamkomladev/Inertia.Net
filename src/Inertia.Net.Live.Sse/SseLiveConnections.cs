using System.Buffers;
using System.Diagnostics.Metrics;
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

    private readonly LivePresence? _presence;

    public SseLiveConnections(long replayBytes = DefaultReplayBytes, IMeterFactory? meters = null, LivePresence? presence = null)
    {
        this.replayBytes = replayBytes;
        _presence = presence;
        if (meters?.Create(InertiaDiagnostics.MeterName) is not { } meter) return;
        meter.CreateObservableUpDownCounter("inertia.live.sse.streams", () => { lock (_gate) return _connections.Count; }, "{stream}", "Open SSE live streams on this instance.");
        meter.CreateObservableUpDownCounter("inertia.live.sse.queued_bytes", () =>
        {
            long bytes = 0;
            lock (_gate)
            {
                foreach (var connection in _connections.Values) bytes += connection.QueuedBytes;
            }
            return bytes;
        }, "By");
        _closed = meter.CreateCounter<long>("inertia.live.sse.closed", "{stream}",
            "SSE streams the server ended: reason = overflow (the client fell behind), resync (a backplane gap), disconnect (DisconnectAsync) or shutdown.");
        _reconnects = meter.CreateCounter<long>("inertia.live.sse.reconnects", "{stream}",
            "SSE streams that reconnected with Last-Event-ID: outcome = resumed (replayed) or reload (the client reloads its live props).");
    }

    private readonly Dictionary<string, SseConnection> _connections = new(StringComparer.Ordinal);
    // All access to channel membership is under _gate. Close and abort callbacks run outside it.
    private readonly Dictionary<string, Dictionary<string, SseConnection>> _channels = new(StringComparer.Ordinal);
    // Add, Remove and Deliver: an empty channel entry is dropped without racing a join, and a resumed stream's replay and its queue
    // neither overlap nor leave a gap.
    private readonly Lock _gate = new();

    // The latest events in delivery order, so a stream that reconnects with Last-Event-ID gets what it missed instead of reloading.
    // Sequences are contiguous even across channels. A power-of-two ring lets a reconnect start at
    // its first missed event without scanning earlier events under the delivery lock.
    private Recent?[] _recent = [];
    private int _retained;
    private long _recentBytes;
    private long _seq;
    // Ids are sealed with this instance's keys (see SseEventIds): a resync or a restart changes them, so an id from before it (or
    // from another instance) is not resumed.
    private readonly SseEventIds _ids = new();

    internal SseConnection[] Snapshot()
    {
        lock (_gate) return [.. _connections.Values];
    }

    /// <summary>Registers <paramref name="connection"/>; with a <paramref name="lastEventId"/> still in the buffer, sets what it missed.</summary>
    /// <returns>True when the stream resumes: <see cref="SseConnection.Replay"/> holds every event of its channels after <paramref name="lastEventId"/>.</returns>
    public bool Add(SseConnection connection, string? lastEventId = null)
    {
        lock (_gate)
        {
            _connections[connection.Id] = connection;
            foreach (var key in connection.Channels)
            {
                if (!_channels.TryGetValue(key, out var members))
                {
                    members = new(StringComparer.Ordinal);
                    _channels.Add(key, members);
                }
                members[connection.Id] = connection;
                _presence?.Join(key, connection.UserId);
            }

            long last = 0, start = 0;
            var resumed = !string.IsNullOrEmpty(lastEventId) && TryResume(connection, lastEventId, out last, out start);
            if (!string.IsNullOrEmpty(lastEventId)) _reconnects?.Add(1, new KeyValuePair<string, object?>("outcome", resumed ? "resumed" : "reload"));
            if (replayBytes > 0)
            {
                // Every id this stream sends ends with its token: the point its channels were authorized from, sealed with the set. A
                // resumed stream keeps the start it came with, so the chain of streams stays bound to when the set was first authorized.
                if (!resumed) start = last = _seq;
                var token = _ids.Token(start, connection.Channels);
                connection.IdSuffix = System.Text.Encoding.ASCII.GetBytes($".{token}\n\n");
                // The stream's starting point, sent with `connected`: a stream that gets no event before it drops can still resume. A
                // resumed stream keeps the position it came with until its replay arrives.
                connection.Position = $"{_ids.Sequence(last)}.{token}";
            }

            return resumed;
        }
    }

    /// <summary>The id of event <paramref name="seq"/> as a stream on <paramref name="channels"/> opened at <paramref name="start"/> sees it.</summary>
    internal string IdFor(long seq, long start, HashSet<string> channels)
    {
        lock (_gate) return $"{_ids.Sequence(seq)}.{_ids.Token(start, channels)}";
    }

    /// <summary>The sequence an id carries, or -1 for an id this instance did not issue for <paramref name="channels"/>.</summary>
    internal long SequenceOf(string id, HashSet<string> channels)
    {
        lock (_gate) return _ids.TryRead(id, channels, out var seq, out _) ? seq : -1;
    }

    private bool TryResume(SseConnection connection, string lastEventId, out long last, out long start)
    {
        // Only an id this instance issued to a stream on exactly these channels resumes, and only from after the point the earlier
        // stream was authorized: a caller granted a channel since cannot replay its earlier events with an older id.
        if (replayBytes == 0 || !_ids.TryRead(lastEventId, connection.Channels, out last, out start) || last < start || last > _seq)
        {
            last = start = 0;
            return false;
        }

        // The retained events are precisely (_seq - _retained, _seq].
        if (last < _seq - _retained) return false;
        if (last == _seq)
        {
            connection.Replay = [];
            return true;
        }
        connection.Replay = [.. ReplayAfter(last, connection.Channels)];
        // Encoding a previously unseen frame grows the history. Finish enumerating before we evict.
        TrimReplay();
        return true;
    }

    private IEnumerable<byte[]> ReplayAfter(long last, HashSet<string> channels)
    {
        // For one subscription compare the two parts directly, without formatting or hashing each event's key.
        var single = channels.Count == 1 ? channels.First() : null;
        while (last < _seq)
        {
            var entry = _recent[Slot(++last, _recent.Length)]!;
            var channel = entry.Channel;
            if (single is null ? Subscribed(channels, channel) : Matches(single, channel)) yield return Frame(entry);
        }
    }

    private static bool Matches(string key, LiveChannel channel)
    {
        var type = channel.TypeName;
        return key.Length == type.Length + 1 + channel.Name.Length && key[type.Length] == ':'
            && key.AsSpan(0, type.Length).SequenceEqual(type)
            && key.AsSpan(type.Length + 1).SequenceEqual(channel.Name);
    }

    private static bool Subscribed(HashSet<string> channels, LiveChannel channel)
    {
        // A replay can check thousands of channels. Avoid allocating a formatted key per event.
        Span<char> key = stackalloc char[128];
        if (channels.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup)
            && key.TryWrite($"{channel.TypeName}:{channel.Name}", out var length))
            return lookup.Contains(key[..length]);

        return channels.Contains(channel.Key);
    }

    private static int Slot(long sequence, int capacity) => (int)(sequence & (capacity - 1));

    private void Retain(Recent entry)
    {
        if (_retained == _recent.Length)
        {
            var larger = new Recent?[Math.Max(4, _retained * 2)];
            foreach (var item in _recent) larger[Slot(item!.Seq, larger.Length)] = item;
            _recent = larger;
        }

        _recent[Slot(entry.Seq, _recent.Length)] = entry;
        _retained++;
        _recentBytes += entry.Size;
    }

    // A kept event. Its frame is encoded on first use (a subscriber here, or a replay): with a backplane every instance keeps every
    // message, mostly for channels it has no stream on. Such an event keeps a copy of its payload's bytes, not the parsed document,
    // whose index can be several times larger: Size is what the event really holds.
    private sealed class Recent(long seq, LiveMessage message)
    {
        public long Seq { get; } = seq;
        public LiveChannel Channel { get; } = message.Channel;
        public JsonElement Payload { get; set; } = message.Payload;
        public byte[]? Raw { get; set; }
        public byte[]? Frame { get; set; }
        public int Size { get; set; } = System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(message.Payload).Length + Overhead;

        // The entry, its frame's id and the ring slot.
        public const int Overhead = 400;

        // Called once delivery is done: the message's document is not kept.
        public void Release()
        {
            if (Frame is null && Raw is null) Raw = System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(Payload).ToArray();
            Payload = default;
        }
    }

    // Under _gate: the ids are the entry's own, since new keys empty _recent. The frame ends inside its id: each stream adds its token.
    private byte[] Frame(Recent entry, string? key = null)
    {
        if (entry.Frame is null)
        {
            var id = _ids.Sequence(entry.Seq);
            entry.Frame = entry.Raw is { } raw ? Event(key ?? entry.Channel.Key, raw, default, id, open: true)
                : Event(key ?? entry.Channel.Key, entry.Payload, id, open: true);
            entry.Payload = default;
            entry.Raw = null;
            _recentBytes -= entry.Size;
            entry.Size = entry.Frame.Length + Recent.Overhead;
            _recentBytes += entry.Size;
        }

        return entry.Frame;
    }

    public void Remove(SseConnection connection)
    {
        lock (_gate)
        {
            if (!_connections.TryGetValue(connection.Id, out var current) || current != connection) return;
            _connections.Remove(connection.Id);
            foreach (var key in connection.Channels)
            {
                _presence?.Leave(key, connection.UserId);
                if (!_channels.TryGetValue(key, out var members)) continue;
                members.Remove(connection.Id);
                if (members.Count == 0) _channels.Remove(key);
            }
        }
    }

    public ValueTask DeliverAsync(LiveMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate)
        {
            Recent? entry = null;
            if (replayBytes > 0)
            {
                // Kept even without subscribers here: the stream that will resume it may be the channel's only one, now reconnecting.
                entry = new(++_seq, message);
                Retain(entry);
            }

            // Backplane traffic often arrives on an instance with no local listeners.
            var key = _channels.Count == 0 ? null : message.Channel.Key;
            if (key is not null && _channels.TryGetValue(key, out var members))
            {
                byte[]? data = null; // encoded once, shared by every subscriber's queue
                var overflow = 0;
                foreach (var (_, connection) in members)
                {
                    if (connection.Id == message.ExceptSocketId) continue;
                    data ??= entry is null ? Event(key, message.Payload, null) : Frame(entry, key);
                    // A connection that cannot keep up is closed: its client reconnects and resumes, or reloads its live props.
                    if (!connection.TryEnqueue(data) && connection.Close()) overflow++;
                }
                // Meter listeners can re-enter the transport. Notify them after enumeration.
                for (var i = 0; i < overflow; i++) Closed("overflow");
            }

            entry?.Release();
            TrimReplay();
        }

        return default;
    }

    private void TrimReplay()
    {
        while (_recentBytes > replayBytes && _retained > 0)
        {
            var oldest = Slot(_seq - _retained + 1, _recent.Length);
            _recentBytes -= _recent[oldest]!.Size;
            _recent[oldest] = null;
            _retained--;
        }
    }

    public ValueTask ResyncAsync(CancellationToken cancellationToken = default)
    {
        // Events were lost: no stream may resume past the gap.
        lock (_gate)
        {
            _ids.Rotate();
            Array.Clear(_recent);
            _retained = 0;
            _recentBytes = 0;
        }

        CloseAll("resync");
        return default;
    }

    private int _disconnects;

    /// <summary>
    /// How many times <see cref="DisconnectAsync"/> ran: a request reads it before it authorizes its channels, and closes its stream if it
    /// changed by the time the stream is registered, since that call could not see it.
    /// </summary>
    public int Disconnects => Volatile.Read(ref _disconnects);

    public ValueTask DisconnectAsync(string userId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _disconnects);
        // Most backplane disconnects match no local stream. Snapshot only this user's tabs.
        List<SseConnection>? matches = null;
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
                if (connection.UserId == userId) (matches ??= []).Add(connection);
        }

        if (matches is null) return default;
        foreach (var connection in matches)
        {
            if (connection.Close()) Closed("disconnect");
            connection.AbortUnlessEnded(); // at once: the events still queued are not for this user any more
        }

        return default;
    }

    /// <summary>
    /// Ends every stream, after a backplane gap or when the app stops: each EventSource reconnects, and a reconnect that is not resumed
    /// reloads the page's live props. Each stream first sends a random retry delay, so the reconnects and reloads spread out instead of
    /// arriving at once.
    /// </summary>
    internal void CloseAll(string reason)
    {
        foreach (var connection in Snapshot())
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

    // The whole SSE frame as SseFormatter writes it, "event: inertia\ndata: {json}\n[id: X\n]\n": the stream writes it as is. An open
    // frame stops after its id, for the stream to end with its own token (SseConnection.IdSuffix).
    internal static byte[] Event(string channel, JsonElement payload, string? id, bool open = false) =>
        Event(channel, System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(payload), payload, id, open);

    private static byte[] Event(string channel, ReadOnlySpan<byte> raw, JsonElement payload, string? id, bool open)
    {
        // Sized for the whole event: Utf8JsonWriter asks for 4 KB more whenever the first buffer runs out.
        using var buffer = new PooledBufferWriter(raw.Length + channel.Length * 6 + 80);
        buffer.Write("event: inertia\ndata: "u8);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("channel", channel);
            writer.WritePropertyName("payload");
            // The parsed bytes as they are, unless they hold a line break (an indented payload): an SSE data line must not contain one,
            // and WriteTo writes the value again without it. JSON strings escape CR and LF, so a break can only be whitespace.
            if (raw.IndexOfAny((byte)'\r', (byte)'\n') < 0) writer.WriteRawValue(raw, skipInputValidation: true);
            else if (payload.ValueKind != JsonValueKind.Undefined) payload.WriteTo(writer);
            else
            {
                var reader = new Utf8JsonReader(raw);
                using var document = JsonDocument.ParseValue(ref reader);
                document.RootElement.WriteTo(writer);
            }
            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        if (id is not null)
        {
            buffer.Write("id: "u8);
            System.Text.EncodingExtensions.GetBytes(System.Text.Encoding.ASCII, id, buffer);
            if (open) return buffer.WrittenMemory.Span.ToArray();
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

    /// <summary>The signed-in user, or null.</summary>
    public string? UserId { get; init; }

    public int Capacity { get; } = capacity;
    public long MaxQueuedBytes { get; init; } = long.MaxValue;

    /// <summary>How long a closed stream may take to finish writing before its connection is aborted.</summary>
    public TimeSpan AbortAfter { get; init; } = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _closed;

    /// <summary>The missed events a resumed stream writes after <c>connected</c>, before its queue.</summary>
    public byte[][] Replay { get; set; } = [];

    /// <summary>The event id the <c>connected</c> event carries, or null without replay.</summary>
    public string? Position { get; set; }

    /// <summary>
    /// Written after each <c>inertia</c> frame: with replay, the frame stops inside its id and this ends the id with the stream's
    /// token, then the event. Empty without replay.
    /// </summary>
    public byte[] IdSuffix { get; set; } = [];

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
    private long _bytes;
    internal long QueuedBytes => Volatile.Read(ref _bytes);

    /// <summary>Reserve both budgets before publishing to the reader; pings bypass both.</summary>
    public bool TryEnqueue(byte[] data)
    {
        var count = Interlocked.Increment(ref _events);
        var bytes = Interlocked.Add(ref _bytes, data.Length);
        if (count <= Capacity && bytes <= MaxQueuedBytes && Queue.Writer.TryWrite(data)) return true;
        Dequeued(data.Length);
        return false;
    }

    /// <summary>Called by the stream for each event it takes from <see cref="Queue"/>.</summary>
    public void Dequeued(int bytes)
    {
        Interlocked.Add(ref _bytes, -bytes);
        Interlocked.Decrement(ref _events);
    }

    /// <summary>Aborts the HTTP connection (set by the endpoint).</summary>
    public Action? Abort { get; set; }

    private readonly Lock _abortGate = new();

    /// <summary>Aborts the connection while its request runs: afterwards the server may be using it for another request.</summary>
    public void AbortUnlessEnded()
    {
        lock (_abortGate)
        {
            if (!_ended.Task.IsCompleted) Abort?.Invoke();
        }
    }

    /// <summary>
    /// Ends the stream, so its client reconnects and reloads. A write blocked on a stalled client never sees the end of the queue, so
    /// the connection is aborted if the stream has not ended after <see cref="AbortAfter"/>.
    /// </summary>
    /// <returns>True when this call ended the stream (not an earlier close, nor the client going away).</returns>
    public bool Close()
    {
        var ended = Queue.Writer.TryComplete();
        if (Interlocked.Exchange(ref _closed, 1) == 0 && Abort is not null)
        {
            _ = AbortUnlessEndedAsync(_ended.Task, AbortAfter, clock ?? TimeProvider.System);
        }

        return ended;
    }

    private async Task AbortUnlessEndedAsync(Task ended, TimeSpan after, TimeProvider clock)
    {
        try
        {
            await ended.WaitAsync(after, clock);
        }
        catch (TimeoutException)
        {
            AbortUnlessEnded();
        }
    }

    /// <summary>Called when the stream has ended: no abort is needed any more.</summary>
    public void Ended()
    {
        lock (_abortGate) _ended.TrySetResult();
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

/// <summary>
/// Event ids, <c>{sequence}.{token}</c>. The sequence part is the event's position, encrypted, so ids reveal neither how many events
/// this instance has delivered nor how many were published between two of a stream's events; it is shared by every stream that gets
/// the event. The token is the stream's: the position its channels were authorized from and a MAC over that position and its exact
/// channel set, encrypted. Both are AES blocks under this instance's random keys, replaced on a resync, so an id from another instance,
/// from before a restart or resync, or for another set of channels does not resume. Not thread-safe: used under the transport's lock.
/// </summary>
internal sealed class SseEventIds
{
    private const int Block = 16;
    private const int MacBytes = 8;
    // The length of one Base64Url-encoded block.
    private const int Encoded = 22;

    private readonly System.Security.Cryptography.Aes _aes = System.Security.Cryptography.Aes.Create();
    private byte[] _macKey = [];

    public SseEventIds() => Rotate();

    /// <summary>New keys: every id issued so far stops resuming.</summary>
    public void Rotate()
    {
        _aes.Key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(Block);
        _macKey = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    }

    /// <summary>An event's sequence: the first half of its id.</summary>
    public string Sequence(long seq)
    {
        // The second half of the block stays zero: decryption checks it, so a token never passes for a sequence.
        Span<byte> block = stackalloc byte[Block];
        block.Clear();
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(block, seq);
        return Seal(block);
    }

    /// <summary>A stream's token: the second half of each id it sends.</summary>
    public string Token(long start, HashSet<string> channels)
    {
        Span<byte> block = stackalloc byte[Block];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(block, start);
        Mac(start, channels, block[8..]);
        return Seal(block);
    }

    /// <summary>Reads an id issued by <see cref="Sequence"/> and <see cref="Token"/> for exactly <paramref name="channels"/>.</summary>
    public bool TryRead(string id, HashSet<string> channels, out long seq, out long start)
    {
        seq = start = 0;
        Span<byte> sequence = stackalloc byte[Block];
        Span<byte> token = stackalloc byte[Block];
        if (id.Length != Encoded * 2 + 1 || id[Encoded] != '.' || !Open(id.AsSpan(0, Encoded), sequence) || !Open(id.AsSpan(Encoded + 1), token)
            || System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(sequence[8..]) != 0)
        {
            return false;
        }

        seq = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(sequence);
        start = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(token);
        Span<byte> expected = stackalloc byte[MacBytes];
        Mac(start, channels, expected);
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, token[8..]);
    }

    // The set in a canonical form: sorted, and each key length-prefixed so no two sets share an encoding.
    private void Mac(long start, HashSet<string> channels, Span<byte> destination)
    {
        var keys = channels.ToArray();
        Array.Sort(keys, StringComparer.Ordinal);
        using var mac = System.Security.Cryptography.IncrementalHash.CreateHMAC(System.Security.Cryptography.HashAlgorithmName.SHA256, _macKey);
        Span<byte> number = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(number, start);
        mac.AppendData(number);
        foreach (var key in keys)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(key);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(number, bytes.Length);
            mac.AppendData(number);
            mac.AppendData(bytes);
        }

        Span<byte> hash = stackalloc byte[32];
        mac.GetHashAndReset(hash);
        hash[..MacBytes].CopyTo(destination);
    }

    private string Seal(ReadOnlySpan<byte> block)
    {
        Span<byte> sealedBlock = stackalloc byte[Block];
        _aes.EncryptEcb(block, sealedBlock, System.Security.Cryptography.PaddingMode.None);
        return System.Buffers.Text.Base64Url.EncodeToString(sealedBlock);
    }

    private bool Open(ReadOnlySpan<char> text, Span<byte> block)
    {
        Span<byte> sealedBlock = stackalloc byte[Block];
        if (!System.Buffers.Text.Base64Url.TryDecodeFromChars(text, sealedBlock, out var written) || written != Block) return false;
        _aes.DecryptEcb(sealedBlock, block, System.Security.Cryptography.PaddingMode.None);
        return true;
    }
}
