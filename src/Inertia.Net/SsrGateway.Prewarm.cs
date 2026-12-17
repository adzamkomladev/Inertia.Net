namespace Inertia.Net;

internal sealed partial class SsrGateway
{
    // Take both claims: stale readers can keep using matching HTML, while misses can join the fill.
    // Keep them until the synthetic response (including OnStarting) is known to have succeeded.
    private async ValueTask<SsrRender?> PrewarmAsync(SsrMode mode, InertiaRootViewContext context, InertiaCacheKey key,
        TimeSpan duration, TimeSpan staleFor, SsrPrewarmAttempt attempt)
    {
        var token = context.HttpContext.RequestAborted;
        var stamp = _caching.InvalidationStamp(key, InertiaCaching.SsrTags);
        attempt.Duration = duration;
        if (attempt.Lease is { } held) held.Key = key;
        attempt.Result = "contention";
        if (attempt.Release is not null || !_caching.TryBeginRefresh(key, out var claim)) return null;
        if (!BeginRenderFill(key, out var fill))
        {
            _caching.EndRefresh(key, claim);
            await fill.Task.WaitAsync(token);
            return await ReadFreshAsync();
        }

        InertiaRefreshQueue.SsrReservation? reservation = null;
        attempt.Release = () =>
        {
            reservation?.ReleaseIfPending();
            _caching.EndFill(key, fill);
            _caching.EndRefresh(key, claim);
        };
        var observed = attempt.Lease is null ? await _caching.ObserveAsync(key, token) : null;
        if (await ReadFreshAsync() is { } fresh) return fresh;
        if (!attempt.IsCurrent) return null;
        reservation = _refreshes.TryReserveSsr(context.PageJson.Length);
        if (reservation is null)
        {
            attempt.Result = "dropped";
            return null;
        }
        attempt.Result = "shell";
        using var render = await RenderOnServersAsync(mode, context.PageJson, _endpoints, _managed, token);
        if (render is null || !attempt.IsCurrent) return null;
        // An oversized replacement must not evict an otherwise usable stale entry.
        attempt.Result = "unconfirmed";
        if (_caching.Store is MemoryInertiaCacheStore memory && !memory.Fits(key, CacheEntry.RenderSize(render.Head.Length, render.Body.Length), InertiaCaching.SsrTags))
            return null;
        var expiration = InertiaCaching.Expiration(duration, staleFor);
        var (freshUntil, expiresAt) = _caching.Times(duration, expiration);
        var entry = CacheEntry.CreateRender(render.Head.Span, render.Body.Span, freshUntil, expiresAt, out var stored);
        attempt.Publish = async () =>
        {
            token.ThrowIfCancellationRequested();
            if (attempt.Lease is { } lease)
            {
                if (!Current() || !await lease.PublishAsync(key, entry, expiration, token)) return;
                _caching.Local?.Drop(key);
                _caching.MarkWritten(key);
            }
            else
            {
                if (!await _caching.SetAsync(key, entry, expiration, InertiaCaching.SsrTags, token, stamp, observed: observed)) return;
                // A coordinated publication acknowledges admission. Otherwise SetAsync's return value means the generation is
                // current, not that the store admitted the entry.
                if (observed is null)
                {
                    var confirmed = await _caching.Store.GetAsync(key, token);
                    if (!entry.AsSpan().SequenceEqual(confirmed)) return;
                }
            }
            if (!Current() || freshUntil <= _timeProvider.GetUtcNow().ToUnixTimeMilliseconds()) return;
            attempt.FreshUntil = freshUntil;
            attempt.Result = "stored";
            fill.TrySetResult(entry);
        };
        return new SsrRender(stored.Head, stored.Body);

        bool Current() => attempt.IsCurrent && stamp == _caching.InvalidationStamp(key, InertiaCaching.SsrTags);

        async ValueTask<SsrRender?> ReadFreshAsync()
        {
            var bytes = await _caching.Store.GetAsync(key, token);
            if (bytes is null || !CacheEntry.TryReadRender(bytes, _timeProvider.GetUtcNow().ToUnixTimeMilliseconds(), out var hit)
                || hit.IsStale || !Current()) return null;
            var until = CacheEntry.FreshUntil(bytes);
            if (until == attempt.PreviousDeadline) return null;
            attempt.FreshUntil = until;
            attempt.Result = "fresh";
            _metrics.RecordOutcome("rendered", "cache", _mount);
            return new SsrRender(hit.Head, hit.Body);
        }
    }
}
