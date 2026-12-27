# Inertia.Net.Pwa

Add installation, offline views and Web Push to an ASP.NET Core app on .NET 10 or 11. The companion is optional. Its only package dependency is Lib.Net.Http.WebPush. No sender runs until you configure push.

```sh
dotnet add package Inertia.Net.Pwa --version 1.15.3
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

The next release adds built-in stores for the daily cap, per-installation retries, fan-out, event deadline and rate, sync writes, subscription writes and new installations. Choose **one** registration for every app and worker. Use the same stable scope, limits and persistent database. No custom budget code is needed.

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
