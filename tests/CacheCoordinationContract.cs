using System.Buffers.Binary;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

internal static class CacheCoordinationContract
{
    public static async Task VerifyAsync(IInertiaCacheStore first, IInertiaCacheStore second, Func<ServiceProvider> connect, CancellationToken token)
    {
        var a = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(first);
        var b = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(second);
        var ttl = TimeSpan.FromMinutes(1);
        var prop = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "p");
        var tagged = new InertiaCacheEntryOptions(ttl, ["catalog", InertiaCacheTags.Props]);
        var missing = await a.ObserveAsync(prop, token);
        Assert.Null(missing.Version);
        await b.RemoveByTagAsync("catalog", token);
        Assert.False(await a.TryPublishAsync(prop, [1], tagged, missing, null, token));
        missing = await a.ObserveAsync(prop, token);
        Assert.True(await a.TryPublishAsync(prop, [1], tagged, missing, null, token));
        var old = await a.ObserveAsync(prop, token);
        Assert.NotNull(old.Version);
        Assert.True(await b.TryPublishAsync(prop, [2], tagged, old, null, token));
        Assert.False(await a.TryPublishAsync(prop, [3], tagged, old, null, token));
        Assert.Equal([2], await a.GetAsync(prop, token));
        await b.RemoveByTagAsync("catalog", token);
        Assert.Null(await a.GetAsync(prop, token));
        var group = await a.GenerationAsync("catalog", false, token);
        Assert.Equal(group, await b.GenerationAsync("catalog", false, token));
        Assert.NotEqual(group, await b.GenerationAsync("catalog", true, token));
        Assert.Equal(await b.GenerationAsync("catalog", false, token), await a.GenerationAsync("catalog", false, token));

        var render = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "3.render");
        var options = new InertiaCacheEntryOptions(ttl, [InertiaCacheTags.Ssr]);
        var deadline = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 40_000;
        var entry = new byte[20000];
        entry[0] = 2;
        BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(2), deadline);
        InertiaCacheLease? abandoned;
        await using (var disconnected = connect())
        {
            var oldOwner = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(disconnected.GetRequiredService<IInertiaCacheStore>());
            abandoned = await oldOwner.TryAcquireAsync("home", TimeSpan.FromMilliseconds(100), token);
        }
        Assert.NotNull(abandoned);
        await Task.Delay(150, token);
        var owner = await b.TryAcquireAsync("home", ttl, token);
        Assert.NotNull(owner);
        await using var reconnected = connect();
        var resumed = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(reconnected.GetRequiredService<IInertiaCacheStore>());
        await resumed.ReleaseAsync(abandoned, token);
        Assert.Null(await a.TryAcquireAsync("home", ttl, token));
        Assert.True(await b.TryPublishAsync(render, entry, options, null, owner, token));
        var next = DateTimeOffset.FromUnixTimeMilliseconds(deadline - 5000);
        Assert.True(await b.CompleteAsync(owner, render, next, token));
        Assert.False(await resumed.TryPublishAsync(render, [9], options, null, abandoned, token));
        Assert.False(await resumed.CompleteAsync(abandoned, render, next.AddMinutes(1), token));
        Assert.Equal(entry, await a.GetAsync(render, token));
        Assert.Equal(deadline, (await a.ObserveAsync(render, token)).FreshUntil);
        await b.ReleaseAsync(owner, token);

        var peer = await a.TryAcquireAsync("home", ttl, token);
        Assert.NotNull(peer);
        Assert.Equal(deadline, peer.FreshUntil);
        Assert.Equal(next, peer.NextAttempt);
        await b.RemoveByTagAsync(InertiaCacheTags.Ssr, token);
        Assert.False(await a.TryPublishAsync(render, entry, options, null, peer, token));
        var takeover = await b.TryAcquireAsync("home", ttl, token);
        Assert.NotNull(takeover);
        Assert.Null(takeover.NextAttempt);
        Assert.Equal(0, takeover.FreshUntil);
        Assert.Null(await a.GetAsync(render, token));
        Assert.True(await b.TryPublishAsync(render, entry, options, null, takeover, token));
        await b.ReleaseAsync(takeover, token);
        await a.RemoveAsync(render, token);
        Assert.Null((await b.TryAcquireAsync("home", ttl, token))!.NextAttempt);
    }
}
