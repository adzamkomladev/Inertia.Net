# Inertia.Net

Build React, Vue or Svelte pages with ASP.NET Core and [Inertia.js v3](https://inertiajs.com). Your C# endpoint chooses a page component and supplies its data as props. Inertia returns HTML for the first visit and JSON for subsequent Inertia visits. ASP.NET Core handles routing, authentication and validation.

[Documentation](https://inertia-dotnet.temtem.dev/) · [First 10 minutes](https://inertia-dotnet.temtem.dev/docs/first-10-minutes) · [Samples](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples) · [Changelog](https://github.com/adzamkomladev/Inertia.Net/blob/main/CHANGELOG.md)

Current release: **Inertia.Net 1.15.7** for **Inertia.js 3.12.0**. Keep the adapter packages at the same version.

Before enabling optional cache policies, compare the [measured tradeoffs](https://inertia-dotnet.temtem.dev/docs/performance#measured-tradeoffs) for repeated reads, failed loads and one-off URLs.

## Start a new app

With the .NET 10 SDK and Node.js 22.12 or later, run the following commands to create a working React app.

```sh
dotnet new install Inertia.Net.Templates@1.15.7
dotnet new inertia -n MyApp --framework react
cd MyApp
npm install
dotnet watch
```

Open [the Todos page](http://localhost:5180/todos). The app starts Vite for you. Use `--framework vue` or `--framework svelte` to change the client. For .NET 11, install the .NET 11 SDK and add `--tfm net11.0` to `dotnet new inertia`.

## Add Inertia to an existing app

Install the core package in your .NET 10 or .NET 11 ASP.NET Core project. Minimal APIs are included. For controllers, add [Inertia.Net.Mvc](https://www.nuget.org/packages/Inertia.Net.Mvc). For FastEndpoints, add [Inertia.Net.FastEndpoints](https://www.nuget.org/packages/Inertia.Net.FastEndpoints).

```sh
dotnet add package Inertia.Net --version 1.15.7
```

In a Minimal API project, register the middleware and return a page from an endpoint in `Program.cs`.

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInertia();
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();
app.UseInertiaAntiforgery();

app.MapGet("/", () => Render("Home", new InertiaProps
{
    ["message"] = "Hello from ASP.NET Core"
}));

app.Run();
```

With implicit usings enabled, the package imports `Inertia.Net` and the static methods of `Inertia.Net.Inertia`. Otherwise add `using Inertia.Net;` and `using static Inertia.Net.Inertia;`.

To display this page, follow the [quick start](https://inertia-dotnet.temtem.dev/docs/quick-start) to create the `app.html` root template and [configure your client](https://inertia-dotnet.temtem.dev/docs/client-setup) to resolve `Home`. The component receives `message` as a prop.

## Choose your next step

| Goal | Guide |
| --- | --- |
| Load only the data a visit needs | [Partial reloads](https://inertia-dotnet.temtem.dev/docs/partial-reloads), [deferred props](https://inertia-dotnet.temtem.dev/docs/deferred-props) and [cached props](https://inertia-dotnet.temtem.dev/docs/props#cached-props) |
| Build forms | [Validation](https://inertia-dotnet.temtem.dev/docs/validation-and-errors), [Precognition](https://inertia-dotnet.temtem.dev/docs/precognition) and [flash data](https://inertia-dotnet.temtem.dev/docs/flash-data) |
| Update pages in real time | [Live props over SSE or SignalR](https://inertia-dotnet.temtem.dev/docs/live-props) |
| Render on the server | [Server-side rendering](https://inertia-dotnet.temtem.dev/docs/server-side-rendering) and [embedded QuickJS or V8](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) |
| Check a page contract | [TypeScript generation](https://inertia-dotnet.temtem.dev/docs/typescript) and [response assertions](https://inertia-dotnet.temtem.dev/docs/testing) |
| Prepare for production | [Native AOT](https://inertia-dotnet.temtem.dev/docs/native-aot), [performance](https://inertia-dotnet.temtem.dev/docs/performance) and [deployment](https://inertia-dotnet.temtem.dev/docs/deploying) |

See the [package guide](https://inertia-dotnet.temtem.dev/docs/installation) for optional integrations, including EF Core, MongoDB, Redis, PostgreSQL and Aspire.

## Reduce work on repeat visits

- Put queries inside `Prop(...)` or `Scroll(...)` loaders so a partial reload skips unrequested data. The `INERTIA008` diagnostic flags eager EF reads alongside reloadable props. Set `o.TypeScript.ReloadPaths = true` to generate `ReloadPath<'Users/Index'>` for `only`, `except` and `reset` on a registered page.
- In Development, set `FullPageBudgetBytes` and `PartialPageBudgetBytes` in the DevTools options. In tests, `Inertia.Net.Testing` can measure the initial response and all deferred groups together with `page.MeasureVisitAsync(client)`.
- For built Vite assets, use `o.Vite.PrefetchEntriesForPage` to choose likely next pages and `o.Vite.PrefetchMaxFiles` to cap the number of files. `o.Vite.PreloadPageImports` preloads static JavaScript imports of the current `PageModule`.

- On pages that poll or use live props, `.SkipUnchanged()` leaves out a prop the browser already has, and `.SendChangedRows()` sends only the changed rows of a list. `o.FetchDeferredPropsEarly` requests deferred props before the JavaScript has loaded. All three need the [`inertia-props.ts` client file](https://inertia-dotnet.temtem.dev/docs/smaller-reloads).
- `Defer(...).Cache(...).SendWhenCached()` sends a deferred prop with the page when its value is cached.
- `o.AnswerReloadsFromOldVersions = true` keeps polls and live props working in [tabs opened before a deploy](https://inertia-dotnet.temtem.dev/docs/asset-versioning#keep-old-tabs-updating).

### Cache data or a whole public response

Use an `InertiaPropCache` to share a key, lifetime and tags between `.Cache(recipe)`, `cache.SetPropAsync(recipe, value)` and `cache.RemovePropAsync(recipe)`. Include every input that changes the result in `InertiaPropCache.ScopedKey(...)`, including tenant and permissions. Pass a factory such as `.Cache(() => BuildRecipe())` to construct the key only when the visit includes the prop.

After `.Cache(...)`, `.RefreshAhead(TimeSpan.FromSeconds(30))` lets a hit near expiry queue a refresh after the response. Choose a window shorter than the fresh lifetime. `.RefreshIfChanged(...)` can renew the cached JSON when its revision still matches. Background loaders must work without request state.

For pages identical for all anonymous visitors, `.CacheCompressedInertiaOutput()` caches the negotiated representation. Register output caching and response compression, then call `UseInertia()`, `UseOutputCache()` and `UseResponseCompression()` in that order. Requests with cookies or ranges bypass this policy.

For both ordinary and compressed output, include every application header listed in `Vary` in the output cache key with `SetVaryByHeader`. A missing header or `Vary: *` prevents storage and reports `unkeyed-vary` on `inertia.output_cache.bypasses`.

To refresh related data together, register `builder.Services.AddInertiaCacheDependency("plans", "/pricing")` with output caching enabled. Tag cached props with `plans` and add `.WithInertiaCacheDependency("plans")` to the output-cached endpoint. After committing a change, call `await dependencies.InvalidateAsync("plans")` on `IInertiaCacheDependencies`. Check the returned dictionary for failed steps. Queuing `/pricing` for SSR does not guarantee a successful render.

## Server-side rendering

| Where JavaScript runs | New app | Inside `AddInertia(o => { ... })` |
|---|---|---|
| [Managed Node.js or Bun](https://inertia-dotnet.temtem.dev/docs/ssr-node#managed-process) | `--ssr` | `o.Ssr.UseNodeProcess()` (Node by default) |
| [External HTTP renderer](https://inertia-dotnet.temtem.dev/docs/ssr-node#external-servers) | Adapt `--ssr` | Replace `UseNodeProcess()` with `Mode` and `Urls` |
| [QuickJS in process](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) | `--ssr-engine quickjs` | `o.Ssr.UseQuickJs()` with `Inertia.Net.Ssr.QuickJs` |
| [V8 in process](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) | `--ssr-engine v8` | `o.Ssr.UseV8()` with `Inertia.Net.Ssr.V8` |

Choose one renderer. Build the browser assets and the matching server bundle together. Stop Vite and [verify a full page load](https://inertia-dotnet.temtem.dev/docs/server-side-rendering#verify-the-production-renderer) before enabling [caching and prewarming](https://inertia-dotnet.temtem.dev/docs/ssr-cache). The SSR templates already cache identical renders for one minute.

Start with [Preferred mode](https://inertia-dotnet.temtem.dev/docs/ssr-modes) for browser fallback. If a page must return server HTML, use `.WithSsr(SsrMode.Required)` with SSR enabled. See [failures and monitoring](https://inertia-dotnet.temtem.dev/docs/ssr-diagnostics) to tell a fallback from a successful render.

**Who waits when there’s no saved HTML?** With ordinary caching, the first visitor to `/pricing` waits for the server to build the pricing cards. With [render-behind](https://inertia-dotnet.temtem.dev/docs/render-behind), their browser gets the plan data and draws the cards. After sending the response, the server builds HTML for later visitors with matching data.

```csharp
return Render("Pricing", props).WithSsrCache(
    duration: TimeSpan.FromMinutes(10),
    staleFor: TimeSpan.Zero,
    renderBehind: true);
```

Anyone arriving before that work finishes also renders in the browser. This can shorten server response time, but a slow device may take longer to show the price. Leave render-behind off for pages where the first visitor needs HTML. `Required` and prewarm requests wait on a miss even if `o.Ssr.Cache.RenderBehind` is on. A usable stale copy is served immediately in either mode.

### Renew public pages before expiry

With a renderer configured, add this inside `AddInertia(o => { ... })` for a public route that accepts anonymous requests:

```csharp
var cache = o.Ssr.Cache;
cache.Duration = TimeSpan.FromMinutes(10);
cache.PrewarmPaths.Add("/pricing");
cache.PrewarmOrigin = new Uri("https://example.com"); // use your public origin
cache.AutoPrewarm = true;
cache.RefreshAhead = TimeSpan.FromMinutes(1);
cache.RefreshJitter = TimeSpan.FromSeconds(15);
cache.RewarmAfterClear = true;
```

By default, configured paths warm only at startup. `AutoPrewarm` renews them even without traffic. Inspect `IInertiaSsrPrewarmDiagnostics.GetStatus()` for the last result and next attempt. With Redis or PostgreSQL, `builder.Services.AddInertiaDistributedPrewarm()` coordinates scheduled visits across replicas. Use the same `RenderRevision` for replicas of one build and change it when the renderer changes.

To exercise each new managed process or embedded worker without saving HTML, set `o.Ssr.WorkerWarmupPath` to an anonymous route. To render a particular response without using the render cache, return `Render(...).WithoutSsrCache()`.

Review [authorization](https://inertia-dotnet.temtem.dev/docs/authorization) before sharing data. When enabling early requests use `setupInertiaProps({ reuseEarly: true })` only with compatible clients. See [the upgrade instructions](https://inertia-dotnet.temtem.dev/docs/smaller-reloads).

## Background requests and diagnostics

Use `WithoutInertiaState()` on a background endpoint or `[InertiaIgnoreState]` on an MVC action to leave pending redirect state untouched. For large recorded pages, `MaxPropPaths` limits DevTools path details independently of `MaxResponseBytes`. See the [flash guide](https://inertia-dotnet.temtem.dev/docs/flash-data#background-endpoints) and [recorder settings](https://inertia-dotnet.temtem.dev/docs/devtools#limit-recorded-paths).
