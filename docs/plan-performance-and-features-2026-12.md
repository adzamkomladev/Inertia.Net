# Performance and features plan for 1.11 (research, December 2026)

Status: done on `feature/1.11-perf-and-features`, which branched from `main` at v1.10.2 (51ea417), and released as **1.10.3** (the plan's working title was 1.11). The [Progress](#progress) table records every item's outcome. F13 (a localization helper) was left out of this release.

This plan follows [plan-performance-and-dx.md](plan-performance-and-dx.md). Most of that plan's gaps have shipped since: CSP nonce, `MapInertia`, DevTools, TypeScript types and typed routes, templates, cached props, the SSR cache, chunk prefetch, lazy XSRF refresh and previous-URL storage. Nothing here repeats work that plan marks as done or rejected.

## Method

Three reviews of `main` at v1.10.2:

1. The core request path in `src/Inertia.Net`: page writer, root template, Vite tags, state, SSR gateway and transport.
2. The other packages: live props (SSE, SignalR, backplanes), the Redis and Postgres stores, and EF Core and MongoDB paging, templates, testing and analyzers.
3. A feature comparison with inertia-laravel 3.x, inertia-rails 3.x and the Inertia.js v3 client.

The claims every recommendation depends on were checked against the source before writing this:

- the SSR handler lifetime;
- the JSON encoder default;
- shared factories that run during partial reloads;
- the single flush of HTML documents;
- the missing 413, `OnVersionChange`/`OnEmptyResponse` and SRI support.

Gains are estimates until an item records its measured numbers. Size: S means hours, M means a day or two, and L means a week or more.

## Performance: core package

### P1. Write large HTML documents in slices (S)
`RootTemplateView` writes the whole document into `Response.BodyWriter` and flushes once at the end. The JSON path in `InertiaResult` already writes in 32 KB slices with a flush after each. That change cut peak memory from 288 MB to 209 MB for a 2.2 MB page with 32 clients. Apply the same slicing to the page-JSON or SSR body segment of the HTML document.
Measure: peak working set on `/large` with an HTML mode of `--load`.
Risk: low.
**Status:** see [Progress](#progress).

### P2. Keep non-ASCII text as-is in JSON responses (S)
When the app sets no encoder, `InertiaPageWriter` passes System.Text.Json's default encoder to JSON responses. That encoder escapes every character outside basic ASCII as `\uXXXX`. HTML pages and cached props already use an encoder that keeps those characters. Give JSON responses an encoder that allows all of Unicode but escapes the same ASCII characters as before, so ASCII output stays byte-identical.
Gain: strings 2× smaller for CJK and 3× smaller for Cyrillic and Greek, before compression.
Measure: a non-Latin row in `--payload-probe`.
Risk: the bytes change but parse to the same JSON. Documented in [protocol.md](protocol.md).
**Status:** see [Progress](#progress).

### P3. Skip shared factories that a partial reload filters out (M, opt-in)
Every `o.Share(key, ctx => ...)` factory runs before partial filtering, including on deferred loads, polling and infinite scroll. Laravel only calls a shared closure when its key is part of the response. Factories can have side effects, such as adding request shares or errors, so this ships as an option that is off by default.
Measure: a counting factory in `PartialSelectorBenchmarks`.
**Status:** see [Progress](#progress).

### P4. Remove allocations when unpacking dotted keys (S–M)
`UnpackDotProps` allocates a list, a dictionary, a set, a `Split` array and object copies on every render that has a dotted key such as `auth.user`. Use pooled or linear structures and split on spans.
Measure: a `--render-probe` row with two dotted shared keys, plus byte-identical `--check` output.
**Status:** see [Progress](#progress).

### P5. Keep the SSR connection pool alive (S)
The named SSR `HttpClient` uses the default 2-minute handler lifetime, while `SsrHttpTransport` already sets `PooledConnectionLifetime`. The factory therefore rebuilds the transport every 2 minutes, and in-flight renders reconnect together. Microsoft's guidance in this case is `SetHandlerLifetime(Timeout.InfiniteTimeSpan)`.
Measure: tail latency of `inertia.ssr.duration`.
Risk: an app that supplies its own primary handler without `PooledConnectionLifetime` loses DNS refresh. This is documented.
**Status:** see [Progress](#progress).

### P6. Primitive-leaf fast path in the props writer (M, experiment)
This is item 8 of section 3b.3 in the earlier plan, still open. It is the largest CPU gap left on ordinary renders. It is kept only if `--render-probe` and BenchmarkDotNet show a gain.
**Status:** see [Progress](#progress).

### P7. Small SSR and render allocations (S)
- Cache the parsed SSR render `Uri` on the endpoint.
- Reuse the deadline source on each SSR cache miss.
- Drop a redundant `GetService<InertiaMetrics>()` from `InertiaResult`.
- Cache `PageModule(component)` per component in `ViteAssets`.

Measure: `--cache-probe` (ssr render) and `--render-probe` (html).
**Status:** see [Progress](#progress).

### P8. Content-Length on HTML responses (S–M, experiment)
HTML responses are chunked today, even though every segment's length is known before writing. Set Content-Length unless DevTools appends its tag. This is kept only if strace or a packet capture shows one fewer send per response.
**Status:** see [Progress](#progress).

## Performance: other packages

### P9. SSE: turn each event into bytes once (M)
Today an event goes from JSON bytes to a `string`, then back to UTF-8 for every subscriber. Queue the bytes instead and write them with `SseFormatter`. Reuse each connection's cancellation source with `TryReset()` instead of creating a linked source and timer on every wait.
Gain: removes work that grows with payload size × subscribers. A 2 KB event to 10,000 streams converts about 20 MB per publish.
**Status:** see [Progress](#progress).

### P10. SSE: spread reconnects after a backplane gap (S)
After a gap, every stream closes at once, and browsers reconnect after the same default delay. Send a jittered `retry:` value before closing, so the reload burst after a Redis or Postgres failover spreads over several seconds.
**Status:** see [Progress](#progress).

### P11. Redis cache: fewer commands per write (M)
Every entry carries the built-in `props` or `ssr` kind tag, so even an untagged write runs about 10 commands inside the Lua script, and one set holds every key. Handle the kind tags separately and clear them with `SCAN` + `UNLINK`, a rare admin operation. Untagged writes become a plain `SET PX`.
Risk: the key version is bumped, so entries from older instances are ignored during a rolling deploy.
**Status:** see [Progress](#progress).

### P12. Redis cache: compress large values (M)
Compress values above a size threshold, with a 1-byte format marker. This is expected to give 4–10× less Redis memory and traffic for SSR HTML and large props. Ships with the P11 key version.
**Status:** see [Progress](#progress).

### P13. EF Core: a compiled pager (M, profile first)
In the framework benchmark, EF Core client-side navigation runs at 6,155 req/s, against 9,789 for raw Npgsql. `ToPageAsync` builds the query inside the library, so EF's compiled-query fast path never applies. Add a pager that takes a query factory and compiles the page and count queries once. Profile the JIT build first.
**Status:** see [Progress](#progress).

### P14. Capped page totals (M)
Add a `countLimit` for EF Core (`Take(n).LongCountAsync()`) and MongoDB (`CountOptions.Limit`), and mark the total in `Page<T>` as a lower bound ("1,000+"). Middle pages of large tables then stop paying for a full count.
**Status:** see [Progress](#progress).

## Features

| ID | Feature | Who has it | Size |
|---|---|---|---|
| F1 | Inertia settings per route group or controller: shared props, history encryption, SSR off, root view; MVC attributes | Laravel route middleware, Rails `inertia_share only:` | S–M |
| F2 | `OnVersionChange` and `OnEmptyResponse` hooks | Laravel | S |
| F3 | Output-cache policy for anonymous pages, varying on the Inertia headers | spatie/responsecache | M |
| F4 | A request that is too large (413) becomes a validation redirect back, or a 422 for Precognition | Laravel (exception only) | S |
| F5 | Razor Pages: page filter for redirect-back with errors, `PageModel` helpers | .NET-specific | S |
| F6 | Authorization abilities as a lazy shared prop, with TS types | Laravel starter kits, Pundit | S–M |
| F7 | Testing: redirect and location assertions, `FollowRedirectAsync`, merge/once/rescue/history assertions, `LiveRecorder` | Rails, Laravel | S |
| F8 | Subresource integrity on Vite tags | Laravel Vite, gonertia | S–M |
| F9 | Analyzer rules for paging mistakes that only throw at runtime | — | S–M |
| F10 | Template options `--ssr`, `--live sse\|signalr`, `--aot` | Laravel starter kits | M |
| F11 | Cursor paging with mixed directions and more than two keys (EF Core, MongoDB) | Laravel `cursorPaginate` | M |
| F12 | Aspire hosting package | .NET-specific | M |
| F14 | OpenAPI hygiene for page endpoints | .NET-specific | S |
| F15 | Postgres cache store for props and SSR, so no Redis is needed | Laravel database cache | M |
| F16 | CRUD scaffold `dotnet new inertia-crud` | Rails generators | M–L |

Each feature's status, with the shipped API name, is recorded in [Progress](#progress).

## Order of work

| Phase | Items |
|---|---|
| 1 | P1, P2, P4, P5, P7 |
| 2 | F2, F4, F5, F7, F14 |
| 3 | F1, F3, F6, F8, P3 |
| 4 | P9, P10, P11, P12 |
| 5 | P13, P14, F9, F11, F15 |
| 6 | F10, F12, F16 |
| 7 | P6, P8 (experiments), docs regeneration |

An independent code review checks each phase before the next one starts. Every item ships with:

- a regression test;
- a CHANGELOG entry;
- README and docs-site updates;
- for performance items, its before and after numbers.

## Progress

| ID | Status | Shipped as | Numbers |
|---|---|---|---|
| P1 | Shipped | HTML page JSON or SSR body written in flushed 32 KB slices | Same slicing as the JSON path (288 → 209 MB peak there); no HTML-specific probe run |
| P2 | Dropped | — | ASP.NET Core's JSON default already uses `UnsafeRelaxedJsonEscaping`, so non-ASCII text was not escaped |
| P3 | Shipped (opt-in) | `o.Props.SkipUnrequestedSharedFactories` | Saves each skipped factory's own cost |
| P4 | Shipped | Linear dotted-key unpacking (pages up to 16 props) | 1,840 → 1,376 B and 3.5 → 2.6 µs per render (render probe) |
| P5 | Shipped | `SetHandlerLifetime(Timeout.InfiniteTimeSpan)` on the SSR client | No reconnect burst every 2 minutes; not load-tested |
| P6 | Not shipped | — | Experiment not run in this release; still open |
| P7 | Shipped | Cached SSR render URIs, mount metrics reused | Small per-render allocations; not separately measured |
| P8 | Not shipped | — | Experiment not run in this release; still open |
| P9 | Shipped | SSE events encoded once; heartbeat timer reused | Removes payload × subscribers of encoding work per publish |
| P10 | Shipped | Random `retry:` of 1–10 s before a resync closes SSE streams | — |
| P11 | Shipped | Redis `v2:` keys; kind tags not stored as sets | Untagged write: 1 script with 3 commands instead of about 10 |
| P12 | Shipped | Brotli above `CompressionThreshold` (1 KB) | — |
| P13 | Shipped | `InertiaCompiledPager.Create(...)` | SQLite probe: 336 → 228 µs, 64.6 → 47.8 KB per page |
| P14 | Shipped | `ToCappedPageAsync(request, countLimit)`, `Page<T>.TotalIsLowerBound` | Count stops at `countLimit + 1` rows |
| F1 | Shipped | `WithInertiaShare`, `WithInertiaHistoryEncryption`, `WithInertiaSsr`, `WithInertiaRootView` and MVC attributes | — |
| F2 | Shipped | `o.OnVersionChange`, `o.OnEmptyResponse` | — |
| F3 | Shipped | `CacheInertiaOutput()` | — |
| F4 | Shipped | `RequestTooLargeErrorKey`, `RequestTooLargeMessage` | — |
| F5 | Shipped | Razor Pages filter, `PageModel.InertiaView` and `Inertia` | — |
| F6 | Shipped | `o.ShareAbilities(...)` | — |
| F7 | Shipped | Testing assertions, `FollowRedirectAsync`, `LiveRecorder` | — |
| F8 | Shipped | `o.Vite.Integrity` | — |
| F9 | Shipped | Analyzers INERTIA005–INERTIA007 | — |
| F10 | Shipped | `dotnet new inertia --ssr`, `--live sse\|signalr`, `--aot` | — |
| F11 | Shipped | `CursorOrder<T>` for EF Core and MongoDB | — |
| F12 | Shipped | `Inertia.Net.Aspire.Hosting`: `WithInertiaVite()`; config key `Inertia:Vite:DevServerUrl` | — |
| F13 | Not in this release | — | Left out by decision |
| F14 | Shipped | `ExcludeInertiaPagesFromDescription()` | — |
| F15 | Shipped | `AddInertiaPostgresCache()` | — |
| F16 | Shipped | `dotnet new inertia-crud --entity <Name>` | — |
