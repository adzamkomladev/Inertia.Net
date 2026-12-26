using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Inertia.Net;

/// <summary>
/// Who is connected to a presence channel, on every app instance that shares the live backplane. Registered by
/// <see cref="InertiaLivePresenceExtensions.AddPresence"/>. Answered from memory: each instance tells the others who joined and left.
/// </summary>
/// <example><code>["here"] = Inertia.Prop(() =&gt; presence.Members("room.1")).Live(LiveEvent.PresenceChanged("room.1"))</code></example>
public interface IInertiaLivePresence
{
    /// <summary>
    /// The user ids subscribed to the presence channel <paramref name="channelName"/>, each once, in ordinal order. Only signed-in users
    /// count (SignalR's <c>UserIdentifier</c>; for SSE, the name identifier claim). Another instance's joins and leaves arrive within
    /// about a second.
    /// </summary>
    IReadOnlyList<string> Members(string channelName);
}

/// <summary>Registers presence tracking.</summary>
public static class InertiaLivePresenceExtensions
{
    /// <summary>
    /// Tracks who is subscribed to each presence channel (see <see cref="IInertiaLivePresence"/>) and publishes
    /// <see cref="LiveEvent.PresenceChanged"/> to the channel when its members change. A user who reconnects within five seconds, as on a
    /// page change, does not leave. Members of an instance that stops without saying so are dropped after 45 seconds.
    /// </summary>
    public static IInertiaLiveBuilder AddPresence(this IInertiaLiveBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddSingleton<LivePresence>();
        builder.Services.TryAddSingleton<IInertiaLivePresence>(static sp => sp.GetRequiredService<LivePresence>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LivePresence>(static sp => sp.GetRequiredService<LivePresence>()));
        return builder;
    }
}

/// <summary>
/// Every instance keeps its own members and a copy of every other's. It sends only joins and leaves, a heartbeat so that a crashed
/// instance expires, and its whole list when another instance says hello (it started, or it missed messages).
/// </summary>
internal sealed partial class LivePresence(IServiceProvider services, ILogger<LivePresence> logger, TimeProvider? time = null) : IInertiaLivePresence, IHostedService, IDisposable
{
    internal const string Event = "inertia:presence";
    private const string Prefix = "presence:";
    // Under PostgreSQL's NOTIFY limit with room for the envelope, so no message is ever sent without its members.
    private const int MaxMessageBytes = 6000;
    private static readonly LiveChannel Channel = LiveChannel.Private("inertia.presence");

    internal static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan Expiry = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    // A client reloads from any instance: let the others apply a change before telling the clients about it.
    private static readonly TimeSpan NotifyDelay = TimeSpan.FromMilliseconds(250);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    // This instance's subscriptions per user. A user at zero is still a member until the grace period ends.
    private readonly Dictionary<string, Dictionary<string, int>> _local = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Channel, string User), long> _leaving = [];
    private readonly Dictionary<string, Peer> _peers = new(StringComparer.Ordinal);
    private Dictionary<(string Channel, string User), bool> _unsent = []; // true: joined
    private readonly Dictionary<string, long> _changed = new(StringComparer.Ordinal); // when the channel's clients are told
    private readonly Dictionary<string, string[]> _told = new(StringComparer.Ordinal);
    private bool _hello = true, _full = true;
    private long _lastSent;
    private readonly CancellationTokenSource _stopping = new();
    private Task _loop = Task.CompletedTask;

    private sealed class Peer
    {
        public long Seen { get; set; }
        public Dictionary<string, HashSet<string>> Channels { get; } = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, IReadOnlyList<string>> _snapshots = new(StringComparer.Ordinal);

    public IReadOnlyList<string> Members(string channelName)
    {
        ArgumentException.ThrowIfNullOrEmpty(channelName);
        lock (_gate)
        {
            if (_snapshots.TryGetValue(channelName, out var members)) return members;
            var snapshot = Snapshot(channelName);
            if (snapshot.Length == 0) return Array.Empty<string>();
            return _snapshots[channelName] = Array.AsReadOnly(snapshot);
        }
    }

    private string[] Snapshot(string channel)
    {
        var members = new SortedSet<string>(StringComparer.Ordinal);
        if (_local.TryGetValue(channel, out var local)) members.UnionWith(local.Keys);
        foreach (var peer in _peers.Values)
            if (peer.Channels.TryGetValue(channel, out var users)) members.UnionWith(users);
        return [.. members];
    }

    /// <summary>A connection of <paramref name="user"/> subscribed to <paramref name="key"/>; ignored unless a signed-in user joined a presence channel.</summary>
    public void Join(string key, string? user)
    {
        if (string.IsNullOrEmpty(user) || !key.StartsWith(Prefix, StringComparison.Ordinal)) return;
        var channel = key[Prefix.Length..];
        lock (_gate)
        {
            if (!_local.TryGetValue(channel, out var users)) _local.Add(channel, users = new(StringComparer.Ordinal));
            var known = users.TryGetValue(user, out var count);
            users[user] = count + 1;
            _leaving.Remove((channel, user));
            if (!known)
            {
                _snapshots.Remove(channel);
                _unsent[(channel, user)] = true;
            }
        }
    }

    public void Leave(string key, string? user)
    {
        if (string.IsNullOrEmpty(user) || !key.StartsWith(Prefix, StringComparison.Ordinal)) return;
        var channel = key[Prefix.Length..];
        lock (_gate)
        {
            if (!_local.TryGetValue(channel, out var users) || !users.TryGetValue(user, out var count) || count == 0) return;
            users[user] = count - 1;
            if (count == 1) _leaving[(channel, user)] = _time.GetTimestamp();
        }
    }

    /// <summary>A message from another instance, in the order that instance sent them.</summary>
    public void Receive(string origin, JsonElement payload)
    {
        lock (_gate)
        {
            if (payload.TryGetProperty("bye", out _))
            {
                if (_peers.Remove(origin, out var gone)) foreach (var channel in gone.Channels.Keys) Changed(channel);
                return;
            }

            var full = payload.TryGetProperty("full", out _);
            if (!_peers.TryGetValue(origin, out var peer))
            {
                _peers.Add(origin, peer = new());
                _hello |= !full; // its earlier joins are unknown here
            }

            peer.Seen = _time.GetTimestamp();
            if (payload.TryGetProperty("hello", out _)) _full = true;
            if (full)
            {
                foreach (var channel in peer.Channels.Keys) Changed(channel);
                peer.Channels.Clear();
            }

            if (payload.TryGetProperty("joined", out var joined))
            {
                foreach (var channel in joined.EnumerateObject())
                {
                    if (!peer.Channels.TryGetValue(channel.Name, out var users)) peer.Channels.Add(channel.Name, users = new(StringComparer.Ordinal));
                    foreach (var user in channel.Value.EnumerateArray()) users.Add(user.GetString()!);
                    Changed(channel.Name);
                }
            }

            if (payload.TryGetProperty("left", out var left))
            {
                foreach (var channel in left.EnumerateObject())
                {
                    if (!peer.Channels.TryGetValue(channel.Name, out var users)) continue;
                    foreach (var user in channel.Value.EnumerateArray()) users.Remove(user.GetString()!);
                    if (users.Count == 0) peer.Channels.Remove(channel.Name);
                    Changed(channel.Name);
                }
            }
        }
    }

    /// <summary>After a backplane gap: messages may be missing in both directions.</summary>
    public void Missed()
    {
        lock (_gate) _hello = _full = true;
    }

    private void Changed(string channel)
    {
        _snapshots.Remove(channel);
        _changed.TryAdd(channel, _time.GetTimestamp());
    }

    /// <summary>One round of the loop; false when the other instances could not be told.</summary>
    internal async Task<bool> RunOnceAsync()
    {
        var relay = services.GetRequiredService<LiveBackplaneRelay>();
        List<JsonElement> messages = [];
        Dictionary<(string Channel, string User), bool> sending;
        bool hello, full;
        lock (_gate)
        {
            foreach (var (member, since) in _leaving)
            {
                if (_time.GetElapsedTime(since) < Grace) continue;
                _leaving.Remove(member); // allowed while enumerating
                var users = _local[member.Channel];
                users.Remove(member.User);
                _snapshots.Remove(member.Channel);
                if (users.Count == 0) _local.Remove(member.Channel);
                _unsent[member] = false;
            }

            foreach (var (origin, peer) in _peers)
            {
                if (_time.GetElapsedTime(peer.Seen) < Expiry) continue;
                _peers.Remove(origin);
                foreach (var channel in peer.Channels.Keys) Changed(channel);
            }

            (sending, _unsent) = (_unsent, []);
            (hello, full) = (_hello, _full);
            _hello = _full = false;
            if (relay.HasBackplane)
            {
                IEnumerable<KeyValuePair<(string Channel, string User), bool>> changes = full
                    ? _local.SelectMany(static c => c.Value.Keys, static (c, user) => KeyValuePair.Create((c.Key, user), true))
                    : sending;
                if (hello || full || sending.Count > 0 || _time.GetElapsedTime(_lastSent) >= Heartbeat) messages = Encode(changes, hello, full);
            }
        }

        var sent = true;
        try
        {
            foreach (var message in messages) await relay.PublishControlAsync(new LiveMessage(new LiveEvent(Event, Channel), message), _stopping.Token);
            if (messages.Count > 0) _lastSent = _time.GetTimestamp();
        }
        catch (Exception exception) when (!_stopping.IsCancellationRequested)
        {
            sent = false;
            LogPublishFailed(logger, exception);
            // Send everything again: some of the messages may have arrived, and applying one twice changes nothing.
            lock (_gate)
            {
                _hello |= hello;
                _full = true;
            }
        }

        List<string> due = [];
        lock (_gate)
        {
            foreach (var channel in sending.Keys.Select(static member => member.Channel).Distinct()) Changed(channel);
            foreach (var (channel, since) in _changed)
            {
                if (relay.HasBackplane && _time.GetElapsedTime(since) < NotifyDelay) continue;
                _changed.Remove(channel);
                if (!_local.ContainsKey(channel))
                {
                    _told.Remove(channel); // no client here
                    continue;
                }

                var members = Snapshot(channel);
                if (_told.TryGetValue(channel, out var told) && told.AsSpan().SequenceEqual(members)) continue;
                _told[channel] = members;
                due.Add(channel);
            }
        }

        foreach (var channel in due)
        {
            var changed = LiveEvent.PresenceChanged(channel);
            await relay.DeliverLocallyAsync(new LiveMessage(changed, LiveEnvelope.Build(changed, writeProps: null)), _stopping.Token);
        }

        return sent;
    }

    // At least one message: an empty one is the heartbeat.
    private static List<JsonElement> Encode(IEnumerable<KeyValuePair<(string Channel, string User), bool>> changes, bool hello, bool full)
    {
        List<JsonElement> messages = [];
        List<KeyValuePair<(string Channel, string User), bool>> batch = [];
        var length = 0;
        foreach (var change in changes)
        {
            var size = JsonEncodedText.Encode(change.Key.Channel).EncodedUtf8Bytes.Length + JsonEncodedText.Encode(change.Key.User).EncodedUtf8Bytes.Length + 8;
            if (length + size > MaxMessageBytes && batch.Count > 0) Flush();
            batch.Add(change);
            length += size;
        }

        if (batch.Count > 0 || messages.Count == 0) Flush();
        return messages;

        void Flush()
        {
            var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteStartObject("__inertia");
                writer.WriteString("event", Event);
                writer.WriteEndObject();
                if (hello && messages.Count == 0) writer.WriteBoolean("hello", true);
                if (full && messages.Count == 0) writer.WriteBoolean("full", true);
                foreach (var kind in batch.GroupBy(static change => change.Value))
                {
                    writer.WriteStartObject(kind.Key ? "joined" : "left");
                    foreach (var channel in kind.GroupBy(static change => change.Key.Channel, static change => change.Key.User, StringComparer.Ordinal))
                    {
                        writer.WriteStartArray(channel.Key);
                        foreach (var user in channel) writer.WriteStringValue(user);
                        writer.WriteEndArray();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            messages.Add(JsonElement.Parse(buffer.WrittenSpan));
            batch.Clear();
            length = 0;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _loop = Task.Run(LoopAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task LoopAsync()
    {
        using var timer = new PeriodicTimer(Tick, _time);
        try
        {
            do
            {
                var sent = false;
                try
                {
                    sent = await RunOnceAsync();
                }
                catch (Exception exception) when (!_stopping.IsCancellationRequested)
                {
                    LogPublishFailed(logger, exception); // the loop must survive: without it, members never leave
                }

                if (!sent) await Task.Delay(RetryDelay, _time, _stopping.Token);
            }
            while (await timer.WaitForNextTickAsync(_stopping.Token));
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        await _loop;
        try
        {
            var bye = JsonElement.Parse("{\"__inertia\":{\"event\":\"" + Event + "\"},\"bye\":true}");
            await services.GetRequiredService<LiveBackplaneRelay>().PublishControlAsync(new LiveMessage(new LiveEvent(Event, Channel), bye), cancellationToken);
        }
        catch (Exception exception)
        {
            LogPublishFailed(logger, exception); // the others drop this instance's members after Expiry
        }
    }

    public void Dispose() => _stopping.Dispose();

    [LoggerMessage(1, LogLevel.Warning, "Sharing live presence with the other app instances failed; it is sent again shortly.")]
    private static partial void LogPublishFailed(ILogger logger, Exception exception);
}
