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

Limits are local to the application service provider and reset on restart. Register `IPushDailyBudget` with an atomic store to also enforce the daily allowance across replicas and restarts. A shared store error stops delivery. Keep limits on stored devices, pending jobs and per-account usage in your own transactions. Calls sent directly to a provider bypass the sender.

See the [guide](https://inertia-dotnet.temtem.dev/docs/pwa) and [shared sample](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples/Pwa) for the HTTP contract, supported providers and recovery tests.
