# Inertia.Net.Pwa

Add installation, offline views and Web Push to an ASP.NET Core app on .NET 10 or 11. The companion is optional. Its only package dependency is Lib.Net.Http.WebPush. No sender runs until you configure push.

```sh
dotnet add package Inertia.Net.Pwa --version 1.15.1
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

See the [guide](https://inertia-dotnet.temtem.dev/docs/pwa) and [shared sample](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples/Pwa) for the HTTP contract, supported providers and recovery tests.
