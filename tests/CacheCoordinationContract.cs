using System.Buffers.Binary;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net;

internal static class CacheCoordinationContract
{
    public static async Task VerifyPartitionAsync(IInertiaCacheStore first, IInertiaCacheStore second,
        StorePartition partition, CancellationToken token)
    {
        var a = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(first);
        var b = Assert.IsAssignableFrom<IInertiaCoordinatedCacheStore>(second);
        var ttl = TimeSpan.FromMinutes(1);
        var key = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "3.partition");
        var options = new InertiaCacheEntryOptions(ttl, [InertiaCacheTags.Ssr]);
        var old = await a.TryAcquireAsync("partition", TimeSpan.FromSeconds(1), token);
        Assert.NotNull(old);
        Assert.Null(await b.TryAcquireAsync("partition", ttl, token));
        await partition.DisconnectAsync(a, token);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        InertiaCacheLease? winner;
        while ((winner = await b.TryAcquireAsync("partition", ttl, timeout.Token)) is null)
            await Task.Delay(50, timeout.Token);

        // Resume while the successor still holds the lease: even its release must be token-checked.
        await partition.ReconnectAsync(a, token);
        Assert.False(await a.TryPublishAsync(key, [9], options, null, old, token));
        await a.ReleaseAsync(old, token);
        Assert.Null(await a.TryAcquireAsync("partition", ttl, token));
        var next = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 30_000);
        var entry = new byte[20];
        entry[0] = 2;
        BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(2), next.ToUnixTimeMilliseconds() + 5000);
        Assert.True(await b.TryPublishAsync(key, entry, options, null, winner, token));
        Assert.True(await b.CompleteAsync(winner, key, next, token));
        Assert.False(await a.CompleteAsync(old, key, next.AddMinutes(1), token));
        await b.ReleaseAsync(winner, token);
        Assert.Equal(entry, await a.GetAsync(key, token));
        var reader = await a.TryAcquireAsync("partition", ttl, token);
        Assert.NotNull(reader);
        Assert.Equal(next, reader.NextAttempt);
        await a.ReleaseAsync(reader, token);

        // Also resume a real in-flight renderer after the successor has finished and released.
        await PrewarmHostContract.VerifyAsync(first, second, token, partition);
    }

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
        var batch = Assert.IsAssignableFrom<ICombinedCacheReads>(a);
        var generations = await batch.GenerationsAsync(["other", "catalog"], token);
        Assert.NotNull(generations);
        Assert.Null(generations[0]);
        Assert.Equal(await b.GenerationAsync("catalog", false, token), generations[1]);
        var other = await b.GenerationAsync("other", false, token);
        Assert.Equal(other, (await batch.GenerationsAsync(["catalog", "other"], token))![1]);

        var render = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "3.render");
        var options = new InertiaCacheEntryOptions(ttl, [InertiaCacheTags.Ssr]);
        var probe = new InertiaCacheKey(InertiaCacheEntryKind.Ssr, "combined");
        await a.ObserveAsync(probe, token);
        var (absent, fence) = await batch.ReadRenderAsync(probe, false, token);
        Assert.Null(absent);
        Assert.NotNull(fence);
        await b.RemoveAsync(probe, token);
        Assert.False(await a.TryPublishAsync(probe, [1], options, fence, null, token));
        await a.ObserveAsync(probe, token);
        await b.SetAsync(probe, [2], options, token);
        var (present, version) = await batch.ReadRenderAsync(probe, true, token);
        Assert.Equal([2], present!.Value.ToArray());
        Assert.NotNull(version?.Version);
        Assert.True(await a.TryPublishAsync(probe, [3], options, version, null, token));
        Assert.False(await a.TryPublishAsync(probe, [4], options, version, null, token));
        await b.RemoveAsync(probe, token);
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

        // A single-key removal fences only fills of its own key (stripe); an application tag leaves SSR fills alone.
        var plain = new InertiaCacheEntryOptions(ttl, [InertiaCacheTags.Props]);
        var fill = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "fill");
        var fillTagged = new InertiaCacheKey(InertiaCacheEntryKind.Prop, "fill-tagged");
        var pending = await a.ObserveAsync(fill, token);
        var pendingTagged = await a.ObserveAsync(fillTagged, token);
        var pendingRender = await a.ObserveAsync(render, token);
        for (var i = 0; i < 3; i++) await b.RemoveAsync(new(InertiaCacheEntryKind.Prop, "other-" + i), token);
        await b.RemoveByTagAsync("unrelated-tag", token);
        Assert.True(await a.TryPublishAsync(render, entry, options, pendingRender, null, token));
        pending = await a.ObserveAsync(fill, token);
        pendingTagged = await a.ObserveAsync(fillTagged, token);
        for (var i = 3; i < 6; i++) await b.RemoveAsync(new(InertiaCacheEntryKind.Prop, "other-" + i), token);
        Assert.True(await a.TryPublishAsync(fill, [5], plain, pending, null, token));
        Assert.True(await a.TryPublishAsync(fillTagged, [6], tagged, pendingTagged, null, token));
        Assert.Equal([5], await b.GetAsync(fill, token));
        await b.RemoveAsync(fill, token);
        var refill = await a.ObserveAsync(fill, token);
        var stale = await a.ObserveAsync(new(InertiaCacheEntryKind.Prop, "stale"), token);
        await b.RemoveAsync(new(InertiaCacheEntryKind.Prop, "stale"), token);
        await b.RemoveAsync(new(InertiaCacheEntryKind.Prop, "another"), token);
        Assert.False(await a.TryPublishAsync(new(InertiaCacheEntryKind.Prop, "stale"), [7], plain, stale, null, token));
        Assert.True(await a.TryPublishAsync(fill, [8], plain, refill, null, token));
        var beforeTag = await a.ObserveAsync(new(InertiaCacheEntryKind.Prop, "late"), token);
        await b.RemoveByTagAsync("catalog", token);
        Assert.False(await a.TryPublishAsync(new(InertiaCacheEntryKind.Prop, "late"), [9], plain, beforeTag, null, token));
        Assert.Null(await a.GetAsync(fillTagged, token));
    }
}
