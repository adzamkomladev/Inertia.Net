using Inertia.Net.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Inertia.Net.Tests;

/// <summary>Presence between instances on one backplane, one round at a time on a fake clock.</summary>
public sealed class LivePresenceTests
{
    private const string Room = "presence:room";

    private readonly FakeTimeProvider _time = new();
    private readonly FakeBackplane _backplane = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Transport : IInertiaLiveLocalTransport
    {
        public int Told { get; set; }

        public ValueTask DeliverAsync(LiveMessage message, CancellationToken cancellationToken = default)
        {
            if (message.Event == LiveEvent.PresenceChanged("room").Name) Told++;
            return default;
        }

        public ValueTask ResyncAsync(CancellationToken cancellationToken = default) => default;
    }

    // The relay subscribes; the presence loop itself is not started, so each round is an explicit RunOnceAsync.
    private async Task<(ServiceProvider Services, LivePresence Presence, Transport Transport)> InstanceAsync()
    {
        var transport = new Transport();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddSingleton<TimeProvider>(_time);
        services.AddInertiaLive().AddPresence();
        services.AddSingleton<IInertiaLiveLocalTransport>(transport);
        services.AddSingleton<IInertiaLiveBackplane>(_backplane);
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<LiveBackplaneRelay>().StartAsync(Ct);
        return (provider, provider.GetRequiredService<LivePresence>(), transport);
    }

    private async Task RoundsAsync(params LivePresence[] instances)
    {
        for (var i = 0; i < 3; i++)
        {
            foreach (var instance in instances) await instance.RunOnceAsync(Ct);
            _time.Advance(LivePresence.Tick);
        }
    }

    [Fact]
    public async Task Disposing_the_host_without_a_graceful_stop_ends_the_presence_loop()
    {
        var (provider, presence, _) = await InstanceAsync();
        await using (provider)
        {
            await presence.StartAsync(Ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (_backplane.Published.Count == 0) await Task.Delay(10, timeout.Token);
        }

        await presence.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task Members_are_shared_by_joins_and_leaves_and_a_quick_reconnect_is_not_a_leave()
    {
        var (sa, a, onA) = await InstanceAsync();
        await using var _1 = sa;
        a.Join(Room, "alice");
        var snapshot = a.Members("room");
        Assert.Same(snapshot, a.Members("room"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)snapshot)[0] = "changed");
        a.Join(Room, "alice"); // a second tab
        a.Join(Room, null); // anonymous
        a.Join("private:room", "carol"); // not a presence channel
        await RoundsAsync(a);
        Assert.Equal(["alice"], a.Members("room"));
        Assert.Equal(1, onA.Told);

        // An instance that starts later asks for the members it missed.
        var (sb, b, onB) = await InstanceAsync();
        await using var _2 = sb;
        b.Join(Room, "bob");
        await RoundsAsync(b, a);
        Assert.Equal(["alice", "bob"], a.Members("room"));
        Assert.Equal(["alice", "bob"], b.Members("room"));
        Assert.Equal(2, onA.Told);

        a.Leave(Room, "alice");
        await RoundsAsync(a, b);
        a.Leave(Room, "alice");
        await RoundsAsync(a, b);
        a.Join(Room, "alice"); // a page change
        _time.Advance(LivePresence.Grace);
        await RoundsAsync(a, b);
        Assert.Equal(["alice", "bob"], b.Members("room"));
        var told = onB.Told;

        a.Leave(Room, "alice");
        _time.Advance(LivePresence.Grace);
        await RoundsAsync(a, b);
        Assert.Equal(["bob"], a.Members("room"));
        Assert.Equal(["bob"], b.Members("room"));
        Assert.Equal(told + 1, onB.Told);
    }

    [Fact]
    public async Task Members_of_an_instance_that_stops_or_crashes_go_and_come_back_with_it()
    {
        var (sa, a, _) = await InstanceAsync();
        var (sb, b, _) = await InstanceAsync();
        await using var _1 = sa;
        await using var _2 = sb;
        a.Join(Room, "alice");
        b.Join(Room, "bob");
        await RoundsAsync(a, b);
        Assert.Equal(["alice", "bob"], a.Members("room"));

        // Nothing changes: the heartbeats alone keep b's members.
        for (var i = 0; i < 100; i++) await RoundsAsync(a, b);
        Assert.Equal(["alice", "bob"], a.Members("room"));

        _time.Advance(LivePresence.Expiry);
        await a.RunOnceAsync(Ct);
        Assert.Equal(["alice"], a.Members("room"));

        await RoundsAsync(b, a); // it was only slow: its members are asked for again
        Assert.Equal(["alice", "bob"], a.Members("room"));

        await b.StopAsync(Ct);
        Assert.Equal(["alice"], a.Members("room"));
    }

    [Fact]
    public async Task A_failed_publish_or_a_gap_sends_the_whole_list_again_and_a_long_list_is_split()
    {
        var (sa, a, _) = await InstanceAsync();
        var (sb, b, _) = await InstanceAsync();
        await using var _1 = sa;
        await using var _2 = sb;
        await RoundsAsync(a, b);

        _backplane.MaxMessageBytes = 8000; // PostgreSQL
        var users = Enumerable.Range(0, 2000).Select(i => $"user-{i:0000}").ToArray();
        foreach (var user in users) a.Join(Room, user);
        _backplane.PublishFailure = new IOException("down");
        Assert.False(await a.RunOnceAsync(Ct));
        Assert.Empty(b.Members("room"));
        _backplane.PublishFailure = null;
        Assert.True(await a.RunOnceAsync(Ct));
        Assert.Equal(users, b.Members("room"));

        foreach (var user in users[1..]) a.Leave(Room, user);
        _time.Advance(LivePresence.Grace);
        _backplane.SimulateGap(); // both ask for, and send, everything
        await RoundsAsync(a, b);
        Assert.Equal(["user-0000"], b.Members("room"));
    }
}
