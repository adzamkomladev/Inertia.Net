# Inertia.Net.Pwa

Add installation, offline views and Web Push to an ASP.NET Core app on .NET 10 or 11. The companion is optional. Its only package dependency is Lib.Net.Http.WebPush. No sender runs until you configure push.

```sh
dotnet add package Inertia.Net.Pwa --version 1.15.7
```

## Installable app

```csharp
using Inertia.Net.Pwa;

builder.Services.AddInertiaPwa(o => o.Name = "Field Notes");
// After builder.Build(), replace the equivalent page middleware calls.
app.UseStaticFiles();
app.UseRouting();
app.UseWhen(c => !c.IsInertiaPwaRequest(), pages =>
{
    pages.UseInertiaErrorPages();
    pages.UseInertia();
    pages.UseInertiaAntiforgery();
});
app.MapInertiaPwa();
```

Serve 192 and 512 pixel PNGs in wwwroot/icons. Link the mount-relative manifest.webmanifest from your root view. Use HTTPS or localhost. Set PathBase before routing and keep authentication, authorization and rate limiting on the API branch. With sign-in, authenticate before validating antiforgery tokens. Keep page middleware off the companion paths so background requests cannot consume pending flash.

## Saved work and alerts

- Register only the views an app can safely save with `o.EnableOffline("inspections")`. Supply an `IOfflineStore` and resolve `o.Partition` from the authenticated tenant, user and login generation. A fresh login must use a fresh partition. Read only authorized fields.
- Enable writes with `o.EnableBackgroundSync()` and `IOfflineCommandStore`. Match receipts before checking the revision and persist each operation and receipt atomically. Keep receipts beyond the seven-day retry window. Reauthorize at commit.
- Register a durable `IPushSubscriptionStore` and configure `o.EnablePushNotifications(...)` with stable VAPID credentials. Use the scoped `IInboxPushSender` from an authorized job processor. Revoke the login and its devices on logout. Limit devices, queue size and daily send attempts across workers. Protect subscription capabilities and payloads from logs and restrict egress.
- Serve a single same-origin worker at sw.js and revalidate it on update. The [client package](https://github.com/adzamkomladev/Inertia.Net/tree/main/packages/client) includes registration, offline and push helpers.

## Updating an existing app

Update the server first, then rebuild the client and worker. Subscription GETs return a credential fingerprint and a strong registration ETag. Implement `IPushSubscriptionRefreshStore` to support conditional PUTs to `/pwa/subscriptions/{installation}/refresh`. Validate the expected registration and preserve the stored preference inside the same transaction. Return null if the binding is gone or changed. The [starter implementation](https://github.com/adzamkomladev/Inertia.Net/blob/main/src/Inertia.Net.Templates/content/push/DeviceStore.cs) does this with SQLite. With a basic store, a credential mismatch requires explicit re-enrollment.

Saved views support `If-None-Match` after authorization. Supply strong ETags that change with every visible revision. A 304 preserves the local draft and its original precondition.

## Spending limits

The built-in sender applies these defaults even with a custom subscription store and job queue. Set overrides in the existing `EnablePushNotifications` callback.

| Setting on `PushOptions` | Default |
| --- | --- |
| `MaxAttemptsPerDay` | 1,000 across all partitions per UTC day |
| `MaxAttemptsPerDelivery` | 5 per event and installation, including retries |
| `MaxDevicesPerEvent` | 10 across all partitions |
| `MaxEventsPerPartitionPerMinute` | 10 new events per rolling minute |
| `MaxDeliveryLifetime` | 5 minutes from first reservation, capped by the original expiry |
| `MaxConcurrentSends` | 8 active calls |
| `MaxQueuedSends` | 100 waiting calls, set to 0 for immediate refusal |
| `MaxEnrollmentWritesPerPartitionPerMinute` | 30 subscription PUTs per minute |
| `MaxNewInstallationsPerPartitionPerDay` | 10 new installation attempts per fixed 24-hour window |

Set `InertiaPwaOptions.MaxSyncWritesPerPartitionPerMinute` to change the default of 120 sync PUTs. The built-in sync limit returns 429 with `Retry-After` and `X-Pwa-Limit: sync-partition`. Enable `respectPartitionRetryAfter` in every writable workspace, including the worker, to pause writes across views for that login. Reads and revocations stay available.

Use stable event IDs and expiry times. Check `PushResult.Limit` for policy refusals. Retry only transient results within the original expiry, respecting `RetryAfter`. A reservation counts even when delivery fails.

### Share limits across workers

Version 1.15.4 adds built-in stores for the daily cap, per-installation retries, fan-out, event deadline and rate, sync writes, subscription writes and new installations. Choose **one** registration for every app and worker. Use the same stable scope, limits and persistent database. No custom budget code is needed.

**PostgreSQL** with an existing NpgsqlDataSource

```csharp
builder.Services.AddInertiaPwaPostgresLimits(
    sp => sp.GetRequiredService<Npgsql.NpgsqlDataSource>().CreateConnection(), "orders-prod");
```

**SQLite** on a single machine with Microsoft.Data.Sqlite

```csharp
builder.Services.AddInertiaPwaSqliteLimits(
    _ => new Microsoft.Data.Sqlite.SqliteConnection("Data Source=limits.db"), "orders-prod");
```

**Redis** with Inertia.Net.Pwa.Redis and a registered IConnectionMultiplexer

```csharp
builder.Services.AddInertiaPwaRedisLimits("orders-prod");
```

SQL creates the table and expiry index on first use. To use migrations, apply `InertiaPwaSqlLimits.CreateTableSql` and set `autoCreateTable: false`. Use a new closed connection per reservation. The push starter uses its persistent SQLite device file automatically. Use PostgreSQL or [persistent Redis](https://github.com/adzamkomladev/Inertia.Net/tree/main/src/Inertia.Net.Pwa.Redis) for multiple machines.

The local write limiter runs first to bound requests to the shared store. Storage errors stop sends and protected writes. Active and queued sender slots remain per process. Without a shared store, limits reset on application restart. The 1.15.2 `IPushDailyBudget` extension point still supports a custom daily cap instead of the built-in stores. Enforce stored device count, pending job capacity and account limits in your own transactions. Direct provider calls bypass the sender.

See the [guide](https://inertia-dotnet.temtem.dev/docs/pwa) and [shared sample](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples/Pwa) for the HTTP contract, supported providers and recovery tests.

## Monitor daily usage

Resolve `IPwaBudgetMonitor` in a trusted service. The package does not expose a public status route. Reading the counter never reserves a permit. The initial SQL read can provision the schema when automatic creation is enabled.

```csharp
var monitor = app.Services.GetRequiredService<IPwaBudgetMonitor>();
var usage = await monitor.ReadAsync(cancellationToken);
if (usage is not null)
{
    var remaining = Math.Max(0, usage.Limit - usage.Used);
    logger.LogInformation("Push permits remaining {Remaining} until {Reset}", remaining, usage.ResetsAt);
}
```

`ObservedAt` comes from the store clock, or the process clock in local mode. The snapshot reports reservations, including provider failures. Treat it as informational. Concurrent workers can spend permits immediately after a read. A disabled sender or custom `IPushDailyBudget` returns null. A failed store read throws. Never treat missing data as a full allowance.

To detect configuration differences, record `monitor.PolicyId` from a known-good configuration. Deploy that value independently to every worker and set `o.ExpectedLimitPolicy = builder.Configuration["Pwa:ExpectedLimitPolicy"]` inside `AddInertiaPwa`. A mismatch stops the host at startup. The ID covers the built-in provider, application scope and spending settings. It excludes credentials, connection details, local concurrency and queue lengths. Verify the database destination separately. Changing a cap does not clear recorded usage. Drain older workers before changing the expected ID and policy together.

Subscribe to the `Inertia.Net.Pwa` meter. `inertia.pwa.limits.decisions` counts completed shared write and delivery checks. `inertia.pwa.limits.duration` measures seconds. Both use bounded `provider`, `operation` and `outcome` tags. Outcomes are `allowed`, `denied`, `cancelled` or `error`. `inertia.pwa.limits.retries` counts Redis comparisons that need another attempt. The earlier `inertia.pwa.push.attempts` and `inertia.pwa.push.refusals` counters still describe sender results. A locally rejected request never reaches the shared store.

## Verify shared storage

Resolve `IPwaLimitStoreProbe` from trusted application code on workers using the built-in SQLite, PostgreSQL or Redis store. Run one coordinated deployment check per scope.

```csharp
var marker = await firstWorker.GetRequiredService<IPwaLimitStoreProbe>().MarkAsync(ct);
if (!await secondWorker.GetRequiredService<IPwaLimitStoreProbe>().MatchesAsync(marker, ct))
    throw new InvalidOperationException("The workers did not see the same PWA limit marker.");
```

Pass the marker to each replica through your deployment tooling. Only one marker per scope is retained. It expires after ten minutes and another check replaces it. Check in both directions when workers can use different write endpoints. A missing, replaced or expired marker returns false. Store errors propagate. Keep these operations off public routes. They do not consume permits or authorize delivery. Pin the policy separately.

## Return a snapshot during sync

To avoid the follow-up GET after a successful edit, set `o.ReturnSyncSnapshot = true` in `AddInertiaPwa` and `returnSnapshot: true` in every writable `openWorkspace` call, including the worker. Keep the same `respectPartitionRetryAfter` setting in all contexts.

The client requests `Prefer: return=representation`. After the command store accepts the operation or recognizes a receipt, the server reads the current authorized projection again through `IOfflineStore`. A 200 response includes `X-Operation-Id` and a JSON object with `schema`, `revision` and `data`. The revision is a strong tag for the saved view. The server omits the HTTP ETag on a transformed PUT. Keep projections small and return only fields the current login may read.

The client commits a valid snapshot and matching receipt in one IndexedDB transaction. It retains the original operation ID after an ambiguous acknowledgement. A 204 or unusable snapshot with a matching receipt triggers the original refresh flow. A failed refresh remains pending. Older clients and servers continue using 204 plus GET. Conflict, session, CSRF, revision and retry checks remain in effect.
