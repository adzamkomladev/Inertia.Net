# Inertia.Net.Postgres

A PostgreSQL backplane for [Inertia.Net](https://inertia-dotnet.temtem.dev/) [live props](https://inertia-dotnet.temtem.dev/docs/live-props).
It carries every published event to every app instance and worker over `LISTEN`/`NOTIFY`, so you can run several instances with
the database you already have. It can publish inside your transaction, so clients hear about a change only once it commits.
Native AOT compatible.

```sh
dotnet add package Inertia.Net.Postgres --version 1.15.6
```

## Cache store

The package also keeps [cached props](https://github.com/adzamkomladev/Inertia.Net#cached-props) and SSR renders in a PostgreSQL
table, so a deployment that already has PostgreSQL needs no Redis:

```csharp
builder.Services.AddInertiaPostgresCache(o => o.ConnectionString = builder.Configuration.GetConnectionString("Db"));
```

- With `o.LimitPropReads = true` the store applies each prop recipe's byte limit in SQL. A value larger than the limit stays available to other readers. A batch uses the largest requested limit for a shared key and each consumer checks its own limit. An unrestricted lookup retains its usual query.
  This option defaults to false. Bounded reads skip in-flight read sharing. Compare query counts, `inertia.cache.read.over_budget`, `inertia.cache.transferred` and p95 under concurrency before enabling it across replicas. No schema change is needed.
- One `UNLOGGED` table (default `inertia_cache`) holds a row per entry with its expiry and tags (`text[]`, GIN index). Do not partition it: the
  background sweeps delete by row version (`ctid`), which is unique only within one physical table.
- Upgrading from 1.12.0 or earlier adds the partial index `{table}_ssr_expires_at_idx` on first use (with `AutoCreateTable`), which
  blocks writes to the table while it builds. On a large table, create it first with `CREATE INDEX CONCURRENTLY IF NOT EXISTS
  inertia_cache_ssr_expires_at_idx ON inertia_cache (expires_at) WHERE starts_with(key, 'inertia:ssr:');` (with your table name).
  Eligible reads for several cached prop keys on the same page use one statement; expired rows are never read.
- A page's cache writes run beside its render, each on its own pooled connection: a page with 64 missing cached props can use 65
  connections at once. Size `Maximum Pool Size` for your busiest cold page.
- When the store builds its own pool from `ConnectionString`, it prepares its statements (`Max Auto Prepare=16`) and skips the
  per-command connection reset (`No Reset On Close=true`). That halves PostgreSQL CPU per cache read. Through PgBouncer in transaction
  mode, use PgBouncer 1.21 or later with `max_prepared_statements` set, or add `Max Auto Prepare=0` to the connection string. A setting
  the connection string names always wins. A registered `NpgsqlDataSource` is used as it is; consider the same two settings for it.
- On PostgreSQL 14 and later, the table stores large values with lz4 compression, which writes them about 3x faster than the default.
- The table is created on first use. With `AutoCreateTable = false`, run `InertiaPostgresCacheOptions.CreateTableSql()` from a migration.
- SSR cache keys include the page URL with its query string, so every query string makes a row. `MaxSsrEntries` (default 10,000; `null` for no
  cap) limits them: the background sweep (on the first write, then every 1,024) deletes SSR rows past the cap, closest to expiring first, so the table can
  hold up to 1,024 more per app instance until the next sweep or until they expire. The sweep runs when `AutoRemoveExpired` or `MaxSsrEntries` is set.
- A failing store is logged while a page renders, which then renders without the cache; `IInertiaCache` calls throw.

With `AddInertiaPostgresCache`, the first write and every 1,024 successful writes after it signal a coalesced background sweep of at most 4,096 expired rows. Replicas use a nonblocking advisory lock on the table; writes do not wait for cleanup. If maintenance is handled separately, set `AutoRemoveExpired = false`. Reads still ignore expired rows.

### Coordinate SSR renewal across replicas

With the PostgreSQL cache registered, add `builder.Services.AddInertiaDistributedPrewarm()` to coordinate scheduled visits. The cache table also holds the leases and freshness records; no extra table or live backplane is required. The default lease lasts 30 seconds. A worker that loses its lease cannot publish its render under that lease.

Configure `o.Ssr.Cache.PrewarmPaths` and set `o.Ssr.Cache.AutoPrewarm = true` for recurring renewal. Use the same public `PrewarmOrigin` and `RenderRevision` across replicas of a build. See [SSR caching](https://inertia-dotnet.temtem.dev/docs/ssr-cache).

## Live backplane setup

```csharp
// Web app: a transport, then the backplane.
builder.Services.AddInertiaLive().AddSse().AddPostgresBackplane(o =>
    o.ConnectionString = builder.Configuration.GetConnectionString("Db"));

// Worker that only publishes: no transport.
builder.Services.AddInertiaLive().AddPostgresBackplane(o => o.ConnectionString = connectionString);
```

`.AddSignalR()` works the same way. Leave `ConnectionString` unset to use a registered `NpgsqlDataSource`; the `LISTEN`
connection then stays rented from its pool, so allow one extra connection, and enable `Keepalive` there.

## Publish on commit

```csharp
await using var tx = await db.Database.BeginTransactionAsync(ct);
order.Status = OrderStatus.Shipped;
await db.SaveChangesAsync(ct);
await postgres.PublishAsync(live.CreateMessage(OrderEvents.Updated(order.Id)), db.Database.GetDbConnection(), tx.GetDbTransaction(), ct);
await tx.CommitAsync(ct);
```

`postgres` is the `PostgresLiveBackplane` singleton. PostgreSQL delivers the notification when the transaction commits, and drops it
on rollback, and each message carries a unique id so PostgreSQL never folds two of them. The connection must be an
`NpgsqlConnection` and the transaction an active `NpgsqlTransaction` of it; a closed connection is opened and closed for the call.

## Options

| Option | Default | Meaning |
|---|---|---|
| `ConnectionString` | none | Used for publishing and, unless `ListenConnectionString` is set, for listening |
| `ListenConnectionString` | `ConnectionString` | A direct connection for `LISTEN`. Use it when `ConnectionString` goes through PgBouncer in transaction mode, which does not support `LISTEN` |
| `Channel` | `inertia_live` | The `NOTIFY` channel. Apps sharing a database need different channels |
| `LargeMessages` | `Table` | Over the 7900-byte `NOTIFY` limit: `Table` stores the message in a table and notifies a reference; `Reload` sends it without values, so clients reload |
| `TableName` | `inertia_live_messages` | The large-message table, optionally schema-qualified |
| `AutoCreateTable` | `true` | Create the table at startup. Set `false` and run `PostgresLiveBackplane.CreateTableSql()` in a migration when the app user cannot create tables |
| `DurableLargeMessages` | `false` | `false` creates an `UNLOGGED` table, which is faster and empty after a crash |
| `LargeMessageRetention` | 5 minutes | Rows older than this are deleted by a sweep every minute |
| `ReconnectDelayMax` | 30 seconds | The longest wait between attempts to reconnect the listening connection |

## Failures

- If PostgreSQL is down, `PublishAsync` throws. Retry from a job if it matters.
- The listening connection reconnects with backoff, and has a TCP keepalive so a half-open connection is noticed. Notifications
  sent while it was down are lost, so after it reconnects (once the messages received before are delivered) every instance closes
  its live connections, and the clients reconnect and reload their live props.
- A large message whose row was already swept is delivered without values.
- `LISTEN` has no permissions: any role that can connect to the database receives inline values. Treat the database as the
  trust boundary, or publish without values. The write side is open too: any role that can connect can `NOTIFY` on the channel and
  make every instance deliver or reload a prop. Restrict who can connect to the database.

See [Live props at scale](https://inertia-dotnet.temtem.dev/docs/live-props-at-scale) for the permissions, metrics and troubleshooting.
