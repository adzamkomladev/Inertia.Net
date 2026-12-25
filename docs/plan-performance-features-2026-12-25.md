# Inertia.Net speed and feature plan, 25 December 2026

**Status: all five shipped in 1.14.5.** Names and details changed while building them. Changed rows no longer need an ID and are not limited to appended rows, and a client file rebuilds complete props instead of relying on merge metadata. The [docs](Inertia.Net.Docs/content/docs/smaller-reloads.mdx) and [protocol notes](protocol.md) describe what shipped. The measurements below come from the trials, not from the release.

Researched against `main` at `c6ad098` (v1.14.4). Earlier plans were read first, so shipped and rejected items are not repeated.

## Summary

The server code has little left to give: the page writer allocates about 184 bytes per render at 20 to 100 props. The time and memory still being spent are in **requests and data that did not need to be sent**. Five proposals target that:

| # | Proposal | What the trial showed | Size |
|---|---|---|---|
| 1 | [Keep open pages updating after a deploy](#1-keep-open-pages-updating-after-a-deploy) | Today polls and live reloads stop silently. With the change they continue. | Small |
| 2 | [Send deferred data at once when it is cached](#2-send-deferred-data-at-once-when-it-is-cached) | Removes a whole request per deferred group | Small |
| 3 | [Fetch deferred data before the app's JavaScript loads](#3-fetch-deferred-data-before-the-apps-javascript-loads) | Data visible after 363 ms instead of 518 ms | Medium |
| 4 | [Do not resend what the browser already has](#4-do-not-resend-what-the-browser-already-has) | 43 KB per poll becomes 0.7 KB | Medium |
| 5 | [Cached props that know which tables they read](#5-cached-props-that-know-which-tables-they-read) | Found every table in 10 test queries | Large |

**Recommendation:** build 1 and 2 first, then 3 and the first half of 4. Treat the second half of 4 and all of 5 as separate decisions.

I found no Inertia adapter that does any of these. Some ideas exist elsewhere, and each section says where. A search cannot prove that something is new.

## 1. Keep open pages updating after a deploy

**Problem.** After a deploy, every Inertia GET from an open tab gets a `409`, including polls, live reloads, deferred props and infinite scroll. Since client v3.6 a `409` on a background request is deliberately ignored, so that users do not lose unsaved work. The result is a page that looks alive but no longer updates until someone navigates. A wall-mounted dashboard stays stale for good.

**Reproduced** in Chromium with a page polling every 150 ms:

| | Poll responses after the deploy | Data on screen |
|---|---|---|
| Today | `409`, 8 of 8 | Frozen |
| Trial | `200`, 8 of 8 | Keeps updating |

In the trial, the user's next visit still got its `409` and loaded the new assets. [Another team](https://github.com/EveryInc/compound-stack-rails/pull/80) confirmed the same client behaviour with the Rails adapter.

**Change.** Add an option, for example `AnswerReloadsFromOldVersions`. When it is on:

- A partial reload with an old version runs normally, and the page keeps the old version string. The next full visit therefore still reloads.
- If the handler renders a different component from the one the client named, the answer is still `409`. The old JavaScript may not have that page.
- Full visits and prefetches do not change.

**Risk.** An old page can receive a prop whose shape changed in the deploy. That is why I suggest making it opt-in and turning it on in the starter templates.

**Touches.** `InertiaMiddleware.cs:66`, `VersionProvider.cs`, the version written at `InertiaPageWriter.cs:266`, the output cache key (`InertiaOutputCachePolicy.cs:210`), and `protocol.md` as a new deliberate deviation.

**Until then,** an app can get most of this with `VersionResolver`: return the request's own `X-Inertia-Version` when `X-Inertia-Partial-Component` is present. That is how the trial worked. It lacks the component check.

## 2. Send deferred data at once when it is cached

**Problem.** `Defer(...).Cache(...)` always leaves the value out of the first response, even when it is already in the cache. The browser then makes a second request that goes through routing, authentication and middleware to fetch a value the server had all along. **Reproduced:** the loader ran once, but the second visit still listed the prop under `deferredProps`.

**Change.** Add an opt-in method, for example `Defer(...).Cache(...).SendWhenCached()`. On a full visit the server looks in the cache. A hit is sent with the page, and a miss is deferred as today.

- Fewer requests, no loading placeholder on a hit, and the data is present in server-rendered HTML.
- No client change. The stock `<Deferred>` component shows its content straight away when the prop is present, which the grace-period trial below confirmed.
- The lookup joins the existing bulk read, so a page with several cached props still makes one trip to Redis or PostgreSQL. A page with no other cached props pays for one lookup it does not make today.

It is opt-in because apps have tests that expect the prop to be deferred.

**Touches.** `InertiaProp.cs`, and in `PropsWriter.cs` the lookup plan (`:428`) and the inclusion rule (`:1489`, `:1517`).

## 3. Fetch deferred data before the app's JavaScript loads

**Problem.** On a first page load the browser downloads and starts the JavaScript, renders the page, and only then asks for deferred data.

**Change.** The server already knows which groups are deferred, so it can write a small inline script that requests them while the JavaScript is still downloading. A short client helper hands the finished response to Inertia when it asks.

**Measured** in Chromium with a 112 KB (gzip) React bundle. Times are medians from navigation until the deferred data is visible:

| Network | Loader | Today | Early fetch |
|---|---:|---:|---:|
| 80 ms latency, 10 Mbit/s (7 runs) | 10 ms | 444 ms | 365 ms |
| 80 ms latency, 10 Mbit/s (7 runs) | 150 ms | 518 ms | 363 ms |
| 150 ms, 1.6 Mbit/s, 4× slower CPU (3 runs) | 10 ms | 1,479 ms | 1,346 ms |
| 150 ms, 1.6 Mbit/s, 4× slower CPU (3 runs) | 150 ms | 1,504 ms | 1,338 ms |

The number of requests stays the same. The gain applies to first page loads only, not to later visits.

**Details to get right**

- Place the script before the stylesheets, because an inline script waits for any stylesheet above it.
- Give it the CSP nonce, and send the same headers as the client.
- Skip it when the browser goes back or forward, since the client then restores the page from history.
- If the early request fails, fall back to the normal one.
- Projects without the helper must not get the script, or each group would load twice.

Fetching data early from an inline script is a known technique. What would be new is the adapter doing it automatically.

**Touches.** `RootTemplateView.cs`, `ViteAssets.cs`, and one helper file beside `inertia-sse.ts` in the templates and samples.

## 4. Do not resend what the browser already has

**Problem.** A poll or live reload that returns the same data is still compressed, sent, parsed and compared in full.

**Change, step A: unchanged props.** For props that opt in, the server sends a short fingerprint in a response header. The helper sends it back on the next reload. If the new value has the same fingerprint, the server leaves the prop out. No protocol change is needed, because the client already keeps props that a partial response omits.

**Change, step B: changed rows.** If a list has a key such as `id` and only some rows changed, send those rows using Inertia's existing `mergeProps` and `matchPropsOn` metadata. Every v3 client already applies these by replacing matching rows. If rows were removed or reordered, send the full list.

**Measured** in Chromium with the stock React client, 1,000 rows, averages of 30 reloads:

| Reload | Bytes | Browser main thread | Rows re-rendered |
|---|---:|---:|---:|
| Nothing changed, today | 43,152 | 18.3 ms | 0 |
| Nothing changed, step A | 666 | 16.1 ms | 0 |
| One row updated, today | 43,163 | 26.1 ms | 1,000 |
| One row updated, step B | 900 | 22.9 ms | 2 |

After 40 reloads with changing rows, the page held the right data every time. Browser time falls only about 12%, so this is mainly a bandwidth saving. The loader still runs.

**Server cost** for 1,000 rows: fingerprinting the whole value takes 78 µs and saves a compression of about 313 µs. Fingerprinting each row takes 563 µs, so step B spends extra CPU to save bandwidth. It also needs a size-limited store of row fingerprints on the server.

**Main risk, step B only.** Two overlapping reloads can finish out of order, and a row change computed against an older list would then leave the page wrong. The helper must detect this and ask for the full list. Step B should not ship without a test that forces the race. Step A does not have this problem.

**Also required**

- Send a fingerprint only while the page still holds the exact value it belongs to. Optimistic updates and broadcast values replace it.
- `Live` props currently refuse `Merge`, so the writer has to produce the metadata itself.

Phoenix LiveView sends row-level changes, and HTTP has ETags for whole responses. I found no Inertia adapter that does either per prop.

## 5. Cached props that know which tables they read

**Problem.** A cached prop is only right if every place that changes its data remembers to clear it. Forgetting one leaves old data on screen until the cache expires.

**Change.** With an opt-in such as `.Cache("orders", duration).TrackTables()`, an EF Core interceptor notes which tables the loader reads. When a request later writes to one of them, the cached value is cleared after the commit. The same information could later make props live without naming events.

**Trial** on SQLite. Expected tables were found in all 10 cases: six reads (joins, a many-to-many include, a subquery, raw SQL and a second context) and four writes, including `ExecuteUpdate`, `ExecuteDelete` and raw SQL. Those last three are missed by today's `PublishLiveEvents`, which only sees `SaveChanges`. The overhead was about 6 KB of allocation per context with one query, and no clear time difference.

**Why it needs its own design first**

- **A race on the first load.** The tables are unknown until the loader has run, so a write during that first run could be missed. The safe rule is to store a value only when its tables were already known before it loaded.
- **Whole tables are coarse.** One busy table would clear the cache constantly.
- **Some reads and writes are invisible:** views, stored procedures, triggers and other applications. The cache duration has to remain the safety limit.

Clearing cached queries by table exists in [EFCoreSecondLevelCacheInterceptor](https://www.nuget.org/packages/EFCoreSecondLevelCacheInterceptor), and [Convex](https://docs.convex.dev/understanding/) tracks what each query reads. The new part would be linking that to page props.

## Tested and not recommended

| Idea | Result | Decision |
|---|---|---|
| Wait briefly for a deferred prop before deferring it | With a 10 ms loader it saved the second request. With a 150 ms loader it held the HTML back 50 ms, and my version ran the loader twice. | Item 2 gives the same benefit without a timer. |
| Compression dictionaries built from C# types | 8% smaller at 25 rows, 2% larger at 1,000 rows | Drop |
| Compressing against the previous response | A one-row change took 55 bytes. Only Chromium browsers support it, and the server would have to keep each visitor's last response. | Item 4 gets most of the saving in every browser. |
| Cheaper response compression | On warm pages of 200 and 1,000 rows, gzip added 8–28% server CPU, Brotli 24–45% and Zstandard 29–53%. Zstandard was the smallest. | The app's choice of format. Nothing for the library to change. |
| Changing the garbage collector settings | After a burst on 2 CPUs, workstation GC held 102 MB against 111 MB for the default. | One run is not enough to change the guidance. Repeat it before editing the performance page. |

I found no memory waste worth fixing. The memory savings here come from doing less work per page.

## Order and release checks

1. **Next minor release:** items 1 and 2. They are independent and need no client code.
2. **The release after:** item 3 and step A of item 4, which can share one client helper file.
3. **Separate decisions:** step B of item 4, once the race test exists, and item 5, after a short design.

Every item needs regression tests on Minimal API, MVC and FastEndpoints, on .NET 10 and 11, plus the commands in `AGENTS.md` and the Native AOT smoke test. Items 1, 3 and 4 also need Playwright tests with React, Vue and Svelte. Item 2 needs the Redis and PostgreSQL suites.

## Decisions for you

1. Item 1: opt-in with the templates turning it on (my suggestion), or on for everyone?
2. Items 3 and 4 need a small client file, copied into projects like `inertia-sse.ts`. Is that acceptable, or do you want an npm package?
3. Should item 5 get a design now, or wait until someone asks for it?

## How this was tested

- Everything ran on one shared 8-core machine, with the browser and server on the same host. Treat times as indicative. Byte counts, request counts and status codes are firm.
- Browser trials used Chromium, React and Inertia client 3.11.0. Vue, Svelte, Firefox, Safari and client 3.12 were not tried.
- The prototypes are in [evidence/ideas-2026-12-25](evidence/ideas-2026-12-25/README.md). They used the library's public API, and no library code was changed. The test suite was not run.
- PostgreSQL, Redis, SSR and real mobile devices were not measured this time.

## Sources

- [Inertia asset versioning](https://inertiajs.com/docs/v3/advanced/asset-versioning) and [protocol](https://inertiajs.com/docs/v3/core-concepts/the-protocol), plus the 3.11.0 client source
- [Report of stopped background reloads, Rails](https://github.com/EveryInc/compound-stack-rails/pull/80)
- [Requesting data before the DOM is ready, Shopify](https://shopify.dev/docs/storefronts/themes/best-practices/performance/request-critical-data-before-dom-ready)
- [Compression Dictionary Transport, RFC 9842](https://www.rfc-editor.org/rfc/rfc9842) and [browser support](https://caniuse.com/wf-compression-dictionary-transport)
- [Convex: how queries are tracked](https://docs.convex.dev/understanding/)
- [EFCoreSecondLevelCacheInterceptor](https://www.nuget.org/packages/EFCoreSecondLevelCacheInterceptor)
