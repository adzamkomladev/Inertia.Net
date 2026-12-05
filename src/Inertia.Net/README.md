# Inertia.Net

Use `WithInertiaLazyShare("sidebar", ctx => ...)` for a pure route-group share that should skip unrelated partial reloads. `WithInertiaShare` still runs an eager factory. A skipped share keeps its key in `sharedProps`.

The default mount's `Ssr.Cache.RefreshMaxPendingBytes` limits pending SSR refresh input copies across mounts (32 MiB by default). Inertia still serves the stale render when it cannot admit a refresh.

For CI, `dotnet run -- --inertia-types --check` reports missing or outdated contracts without writing. For localized head tags, `head.Alternate("fr", "/fr")` sets the `alternate:fr` entry.

On the `Inertia.Net` meter, `inertia.output_cache.bypasses` reports adapter vetoes by stage and reason. DevTools entries include `propValueBytes` for captured top-level values that do not contain redacted fields.

The core of Inertia.Net, a .NET 10 and .NET 11 server adapter for the [Inertia.js](https://inertiajs.com) **v3** protocol. It works with Minimal APIs (this package), MVC (`Inertia.Net.Mvc`) and FastEndpoints (`Inertia.Net.FastEndpoints`), with the React, Vue and Svelte clients, and is Native AOT and trim compatible.

```sh
dotnet add package Inertia.Net
```

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInertia(o => o.Share("appName", "Demo"));
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();
app.UseInertiaAntiforgery();   // XSRF-TOKEN cookie for the client; 419 for mutations without a valid token

app.MapGet("/users", () => Render("Users/Index", new InertiaProps
{
    ["users"] = users,
    ["stats"] = Defer(ct => statsService.GetAsync(ct), group: "sidebar"),
    ["plans"] = Once(ct => plans.AllAsync(ct)).Until(TimeSpan.FromHours(1)),
    ["online"] = Live(ct => presence.CountAsync(ct), new LiveEvent("PresenceChanged", LiveChannel.Public("presence"))),
}));

app.Run();
```

```html
<!-- app.html, in the content root -->
<!DOCTYPE html>
<html>
<head>@viteReactRefresh @vite("resources/js/app.tsx") @inertiaHead</head>
<body>@inertia</body>
</html>
```

`Render`, `Defer`, `Back()` and `Location(...)` are called unqualified: the package adds `global using Inertia.Net;` and `global using static Inertia.Net.Inertia;` when `ImplicitUsings` is enabled (`Inertia.Render` does not compile outside the `Inertia.Net` namespace). Opt out with `<InertiaNetImplicitUsings>false</InertiaNetImplicitUsings>`.

`o.State.RememberPreviousUrl = true` lets `Back()` use the last successful page URL when `Referer` is missing; read it with `context.Inertia().PreviousUrl`.

What is in the package: prop factories (lazy, optional, deferred, always, merge, once, scroll, live) with opt-in parallel loaders and cached props, partial reloads, shared data, flash, history encryption, asset versioning, Vite manifest and dev-server tags, SSR (several servers, a supervised Node process pool, circuit breakers, render slots, per-response modes, metrics and a health check), validation and Precognition for Minimal APIs (`WithInertiaValidation()`, `WithInertiaPrecognition()`, with a `422` for `useHttp` requests), loader timeouts (`.Timeout(TimeSpan)`), CSRF protection (`UseInertiaAntiforgery()`), an encrypted-cookie state store, an SSR response cache with render-behind and prewarm, Vite chunk prefetching and CSP nonces, `MapInertia` page endpoints, TypeScript declarations from your C# page types, the Inertia DevTools recorder (`AddInertiaDevTools()`, with a duration per prop), an opt-in Vite dev server started with the app in Development (`o.Vite.StartDevServer`), and analyzers for page components, loader pitfalls and paging mistakes (INERTIA001 to INERTIA007).

`AddInertiaErrorPages()` and `UseInertiaErrorPages()` render production error pages with shared props for Inertia requests and HTML navigations; see [Error pages](https://github.com/adzamkomladev/Inertia.Net#error-pages).

Documentation: <https://github.com/adzamkomladev/Inertia.Net#readme>
- [Quick start](https://github.com/adzamkomladev/Inertia.Net#quick-start) and [client setup](https://github.com/adzamkomladev/Inertia.Net#client-setup)
- [Props reference](https://github.com/adzamkomladev/Inertia.Net#props-reference)
- [Live props](https://github.com/adzamkomladev/Inertia.Net#live-props)
- [Native AOT](https://github.com/adzamkomladev/Inertia.Net#native-aot)
- [Configuration reference](https://github.com/adzamkomladev/Inertia.Net#configuration-reference)

## Pagination

`PageRequest` and `CursorRequest` bind pagination query parameters in Minimal API handlers. `Pagination.Paginate(posts, request)` pages an in-memory list; `Pagination.PaginateAsync` accepts delegates for other data sources, with an optional count for numbered pages.

Pass the resulting `Page<T>` or `CursorPage<T>` to `Scroll(...)` for infinite scroll, or use `Page<T>` directly for a classic pager. Cursor values are opaque and not tamper-proof. Register closed page types in your JSON context for Native AOT. See [Pagination](https://github.com/adzamkomladev/Inertia.Net#pagination).

Malformed or foreign nonempty cursors fall back to the first page and log at Debug when the request has a logger; cursor values and exception details are omitted. Minimal API binding and `CursorRequest.From(HttpContext)` use configured options and supply a logger when a logger factory is available. For query-only or non-HTTP requests, set `Logger` explicitly, for example `CursorRequest.From(query) with { Logger = logger }`. See [Pagination](https://github.com/adzamkomladev/Inertia.Net#cursors).

## Live props

`Prop(...).Live(event)` (or `Live(() => ..., event)`) lists the prop in the page's `liveProps`: the client subscribes to the event's
channel and reloads the prop, or applies the broadcast values, when the event arrives. It combines with deferred, optional, once,
always and shared props; merge and scroll props cannot be live. `.Throttle(window)` spaces out reloads.

`services.AddInertiaLive()` registers `IInertiaLive`, which publishes an event with or without values (`exceptSocketId` leaves the
caller's own connection out, from `HttpContext.InertiaRequest().SocketId`). A transport delivers it: `Inertia.Net.Live.SignalR`, `Inertia.Net.Live.Sse` (one
app instance), or your own `IInertiaLiveBroadcaster`. Needs the Inertia client 3.11.0 or later. See [Live props](https://github.com/adzamkomladev/Inertia.Net#live-props).

## Performance

v1.5.2 allocates less per render than v1.5.1: a JSON page with 20 props drops from 2,152 to 1,736 bytes, a partial reload from 984 to
568 bytes, and a render with 20 parallel loaders from 6,496 to 3,992 bytes. Pages without parallel props also skip the parallel
planning walk.

Compared with published v1.5.0, v1.5.1 measured 43.3% faster 1 KiB cache writes, 56.5% faster 1 MiB cache writes, 8.1% faster
integer-key dictionary rendering, and 87.0% faster 32-request cold-cache bursts in controlled fixtures. Ordinary JSON, HTML and
partial rendering showed no statistically clear slowdown. JSON render allocations fell from 2,760 to 2,152 bytes; partial reload
allocations fell from 1,592 to 984 bytes. These are fixture measurements, not production throughput guarantees.

See [benchmark results and confidence intervals](https://github.com/adzamkomladev/Inertia.Net/blob/main/tests/Inertia.Net.Benchmarks/RESULTS.md)
for package hashes, raw samples and the distinction between the published-release comparison and earlier incremental GC/RSS experiments.
