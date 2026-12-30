namespace Inertia.Net.Testing;

/// <summary>
/// Records live props publishes instead of sending them, for tests of the code that publishes. Register it as the broadcaster
/// (<c>services.AddSingleton&lt;IInertiaLiveBroadcaster&gt;(recorder)</c>; one you register yourself wins over the transports'), then
/// check with <see cref="AssertPublished"/>.
/// </summary>
public sealed class LiveRecorder : IInertiaLiveBroadcaster
{
    private readonly Lock _gate = new();
    private readonly List<LiveMessage> _messages = [];
    private readonly HashSet<string> _disconnects = new(StringComparer.Ordinal);

    /// <summary>Every message published so far, in order.</summary>
    public IReadOnlyList<LiveMessage> Messages
    {
        get
        {
            lock (_gate) return [.. _messages];
        }
    }

    /// <inheritdoc />
    public ValueTask PublishAsync(LiveMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate) _messages.Add(message);
        return ValueTask.CompletedTask;
    }

    /// <summary>Records a user disconnect request without contacting a transport.</summary>
    public ValueTask DisconnectAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) _disconnects.Add(userId);
        return ValueTask.CompletedTask;
    }

    /// <summary>Asserts that the app requested a disconnect for this user since the last <see cref="Clear"/>.</summary>
    public void AssertDisconnectRequested(string userId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        lock (_gate)
        {
            if (!_disconnects.Contains(userId)) throw new InertiaAssertionException("No disconnect was requested for the expected user.");
        }
    }

    /// <summary>Forgets the recorded messages and disconnect requests.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _messages.Clear();
            _disconnects.Clear();
        }
    }

    /// <summary>
    /// Asserts that <paramref name="event"/> was published on <paramref name="channel"/>, given as its key (<c>"{type}:{name}"</c>, e.g.
    /// <c>private:orders.1</c>), and returns the last such message.
    /// </summary>
    public LiveMessage AssertPublished(string channel, string @event) => Find(Messages, channel, @event);

    internal static LiveMessage Find(IReadOnlyList<LiveMessage> messages, string channel, string @event)
    {
        ArgumentException.ThrowIfNullOrEmpty(channel);
        ArgumentException.ThrowIfNullOrEmpty(@event);
        return messages.LastOrDefault(m => m.Channel.Key == channel && m.Event == @event)
            ?? throw new InertiaAssertionException($"No [{@event}] was published on [{channel}]; published: [{string.Join(", ", messages.Select(m => $"{m.Event} on {m.Channel.Key}"))}].");
    }
}
