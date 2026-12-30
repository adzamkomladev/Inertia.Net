# Inertia.Net.Redis

A Redis store for [Inertia.Net](https://inertia-dotnet.temtem.dev/)'s cache: cached props (`.Cache(...)`) and SSR renders are
shared by every app instance, and `IInertiaCache.RemoveByTagAsync` removes them everywhere while the tag indexes are intact.
The optional positive read limits include the cache envelope. The smaller of the configured prop limit and a recipe limit wins. Raw and compressed values are checked before copying or expanding the payload. Over-budget entries count in `inertia.cache.read.over_budget` and remain available to other readers. Limits apply after network transfer. Configure write sizes and the local tier separately.

Use a properly sized Redis instance with the `noeviction` policy when tag invalidation must be reliable. Redis eviction can discard a tag index while its cached value survives until expiration.

```sh
dotnet add package Inertia.Net.Redis --version 1.15.5
```

```csharp
builder.Services.AddInertia();
builder.Services.AddInertiaRedisCache(o =>
{
    o.MaxPropReadBytes = 512 * 1024;
    o.MaxSsrReadBytes = 2 * 1024 * 1024;
    o.Configuration = "localhost:6379"; // or leave it unset to use a registered IConnectionMultiplexer
    o.KeyPrefix = "myapp:v1:";          // apps (and cache versions) sharing a server need different prefixes
});
```

- Each entry is a Redis string with the entry's expiration. Each tag is a set of entry keys that lives as long as its longest
  entry, and each tagged entry keeps an index of its tags. Storing or removing a tagged entry is one script, so a removal racing a store
  leaves the entry either removed or whole and still tagged.
- A page reads its cached props with one `MGET` (on Redis Cluster only when `KeyPrefix` has a hash tag, since the keys must share a
  slot; otherwise key by key). If an ACL denies `MGET` (`NOPERM`) or a proxy does not know it, the store reads key by key from then on.
- Values of 1 KB or more are stored Brotli-compressed when that makes them smaller (`CompressionThreshold`, `null` to turn it off).
  SSR HTML and large JSON props typically shrink several times, in Redis memory and on the network.
- By default the built-in `inertia:props` and `inertia:ssr` tags are not stored. An untagged prop can be filled with `SET NX`, and
  clearing all props or all SSR renders scans their keys (`SCAN` + `UNLINK`), a rare admin operation.
- Keys live under `{KeyPrefix}v2:`. 1.11 changed the stored format, so during a rolling deploy older instances and 1.11
  instances do not read each other's entries; the old ones expire on their own. Invalidation does not cross versions either: an entry that
  a 1.11 instance cached can miss a removal made by an older instance. If stale entries matter, call `ClearPropsAsync()` and
  `ClearSsrAsync()` on `IInertiaCache` once the rollout ends, or deploy every instance at once.
- On Redis Cluster, put a hash tag in the prefix (`{myapp}:`): an entry, its index and its tag sets change together in one script.
- SSR cache keys include the page URL with its query string, so `/page?x=<random>` makes one entry per value. `MaxSsrEntries` (default 10,000;
  `null` for no cap) limits them: past the cap, each SSR write removes the renders closest to expiring. They are indexed in a sorted set,
  `{KeyPrefix}v2:ssr-index`, under the same prefix, so the Cluster hash-tag rule still applies. Each render and its index entry change in one
  script. Renders stored before the upgrade are not in the index; they expire on their own TTL. The cap is for
  `noeviction`: under an LRU or LFU policy Redis bounds memory itself and may evict the index, after which the cap counts only new renders. With a cap, a cache ACL must also allow `TIME` and the sorted-set
  commands (`+@sortedset`).
- Failures are not swallowed. While a page renders, Inertia.Net logs a failing store (rate-limited) and renders without the cache;
  `IInertiaCache` calls throw, so a failed invalidation is not silent.
- The cache store is not verified under Native AOT.

## Redis client version

Versions after 1.14.3 need StackExchange.Redis 3.5 or later; 1.14.3 and earlier use 2.13. NuGet upgrades it for you. If your app also uses the Redis connection directly, check two changes:

- Connections use the RESP3 protocol by default. Add `protocol=resp2` to the configuration string if your server or proxy needs the old one.
- `Execute` refuses admin commands such as `FLUSHALL` unless the configuration sets `allowAdmin=true`. Inertia.Net sends none.

## Coordinate SSR renewal across replicas

With the Redis cache registered, add `builder.Services.AddInertiaDistributedPrewarm()` to coordinate scheduled visits. Set `o.Ssr.Cache.AutoPrewarm = true` to renew `PrewarmPaths` without traffic. Use the same public `PrewarmOrigin` and `RenderRevision` across replicas of a build.

Redis stores a lease (30 seconds by default) and the last confirmed render for each target. Publication checks that the lease still belongs to the worker. Redis Cluster requires a shared hash tag in `KeyPrefix` (for example `"{myapp}:v1:"`) so the coordination script can access all keys in one slot. See [SSR caching](https://inertia-dotnet.temtem.dev/docs/ssr-cache).

## Live backplane

The same package carries [live props](https://inertia-dotnet.temtem.dev/docs/live-props) across instances and workers over
Redis pub/sub. It is independent of the cache store:

```csharp
builder.Services.AddInertiaLive().AddSse().AddRedisBackplane(o =>
{
    o.MaxPropReadBytes = 512 * 1024;
    o.MaxSsrReadBytes = 2 * 1024 * 1024;
    o.Configuration = "localhost:6379"; // or leave it unset to use a registered IConnectionMultiplexer
    o.Prefix = "myapp:";                // apps sharing a server need different prefixes
    // o.UseShardedPubSub = true; o.ShardCount = 16;  // Redis 7+ cluster: SPUBLISH/SSUBSCRIBE over 16 channels
});
```

- Pub/sub keeps no history. When the subscription connection drops, every instance closes its live connections and the clients
  reconnect and reload their live props.
- An event with values above 1 MiB goes out without values, and clients reload instead.
- A publish fails with the Redis error if Redis is down. The backplane is checked by the Native AOT smoke test.

See [Live props at scale](https://inertia-dotnet.temtem.dev/docs/live-props-at-scale).

## Frequent full clears

Set `o.IndexKindTags = true` in `AddInertiaRedisCache` to clear props or renders through Redis sets in batches of 256. This avoids scanning unrelated keys but adds writes and memory for each entry. Prefer ordinary application tags for subsets. Leave the option off for occasional full clears.

Use Redis with `noeviction`. Evicting a set or reverse index independently can leave entries outside a clear until their TTL expires. Enable or disable this option on all hosts together. Indexed hosts use `{KeyPrefix}v2-indexed:` for entries and coordination, so changing modes starts cold. Invalidate both namespaces during a mixed rollout and use a fresh prefix on rollback to avoid reusing stale entries.
