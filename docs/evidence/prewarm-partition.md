# Distributed prewarm: partition and reconnect (R6)

`Partitioned_prewarm_owner_is_fenced_after_reconnect` routes only the owner's
connections through [loopback TCP listeners](../../tests/StorePartition.cs).
Redis uses a tunnel for every endpoint, including nodes discovered after
connecting. The peer connects directly. Each run uses its own Redis hash tag
or PostgreSQL table. A failed store read proves the cut; a successful read
through the same client proves recovery before the old owner resumes.

- [Store contract](../../tests/CacheCoordinationContract.cs): the peer first
  loses contention, then acquires the expired lease without a clear. While
  that lease is held, the reconnected owner's stale publish, release and
  completion cannot replace the peer's bytes, unlock its lease or change the
  next attempt.
- [Host contract](../../tests/PrewarmHostContract.cs): suspend the owner in
  the renderer, disconnect it and wait for the other host to store a render.
  Reconnect before returning the suspended response. Its result must be
  `unconfirmed`. A new host must report `fresh` with the peer's deadline and
  serve the peer's HTML without another render.

## Reproduce

Set `REDIS_URL`, `REDIS_CLUSTER_URL` (reachable advertised nodes) and
`POSTGRES_URL` (single TCP host and port). Missing stores skip their cases.
After a Release build, run from the repository root:

```sh
dotnet test --project tests/Inertia.Net.Redis.Tests -c Release --no-build -- --filter-method '*Partitioned_prewarm*' --filter-method '*Shared_coordination*'
dotnet test --project tests/Inertia.Net.Postgres.Tests -c Release --no-build -- --filter-method '*Partitioned_prewarm*' --filter-method '*Shared_coordination*'
```

Local Linux x64 run with dedicated Redis 7.0.15 standalone, three Redis
7.0.15 Cluster primaries and PostgreSQL 18. Counts include the existing
clear and takeover contract alongside the new partition test.

| Project | net10.0 passed | net11.0 passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Redis (standalone and Cluster) | 4 | 4 | 0 | 0 |
| PostgreSQL | 2 | 2 | 0 | 0 |
