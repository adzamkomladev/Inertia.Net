# Performance plan: SSR, caching, props, live props and the core (research, 2026-12-10)

Status: shipped in **1.13.3**, except the backlog and dropped items (see [Progress](#progress)). Base is `main` at `7e859c7` (v1.13.2).

This plan follows [plan-performance-and-features-2026-12.md](plan-performance-and-features-2026-12.md). Nothing here repeats an item that plan shipped or dropped, unless new measurements say otherwise. Its two open experiments are settled here: P6 becomes R1, and P8 is closed.

## Method

Five areas were profiled in parallel, from scratch, on an 8-core EPYC box: SSR, caching, props, live props and the core request path. Each idea got a trial patch and a before/after measurement. The patches and the raw findings are in [evidence/perf-2026-12/](evidence/perf-2026-12/), and they apply to `7e859c7`.

The investigations ran at the same time, so the box was loaded (load average 15–47) and wall-clock timings were unreliable. The ranking therefore rests on numbers that load does not change:

- user-mode instructions per operation (`perf stat -e instructions:u`, tiered JIT off where noted; repeat runs agree within 1–3%);
- exact allocated bytes;
- send, round-trip and statement counts;
- RSS and binary size.

Wall-clock gains are estimates until an item is measured again on a quiet machine.

Size: S means hours, M means a day or two, and L means a week or more.

## Summary of the biggest wins

| Area | Item | Gain |
|---|---|---|
| SSR | S1 fast parser for the render response | −76% .NET instructions per SSR render over HTTP; −34% per embedded V8 Svelte render |
| Core | G1 remember a valid XSRF token pair (Lazy mode) | −65% instructions and −2 KB per HTML page load with antiforgery |
| Caching | C1 Postgres auto-prepare and no reset on close | −50 to −67% Postgres CPU per cache hit |
| Caching | C2 memory store skips the implied kind tag | Untagged write 1.78 → 0.49 µs; kept memory per entry roughly halved |
| Props | R1 leaf fast path (P6 and more) | −15 to −17% instructions on wide pages; −19% wall on Nested2000 |
| Live | L2 spread SignalR resync | 1,000 clients reconnecting within 30 ms → spread over 10 s |
| Live | L1 SSE client handover | Spurious live-prop reloads per navigation 1 → 0 |
| Core | G2 load the Data Protection key ring lazily | −5 MB RSS (JIT and AOT; AOT 35.1 → 30.1 MB) |

## SSR

### S1. Fast parser for the SSR render response (S)
`ParseRender` reads `{"head": [...], "body": "..."}` with `Utf8JsonReader` and `CopyString` (`src/Inertia.Net/SsrGateway.cs:759`, `:816`). The stock `@inertiajs/core` server escapes every attribute quote as `\"`, about once per 15 bytes, and that makes the reader path about 76% of the .NET instructions of an SSR render. The fix is a fast path for exactly that shape, with a Vector128 unescape loop. Any other input (other keys, `\u` surrogates, control characters, bad escapes, trailing data) falls back to the existing reader.
Measured: parse of todos-25 (24 KB) 714k → 113k instructions, todos-100 2.71M → 423k. Gateway render over loopback HTTP is about 790k → 188k (−76%). Embedded V8 drops 34% for Svelte and 14% for React.
Verified: output byte-identical on 9 fixture responses; 195 SSR unit tests (net10.0 and net11.0) and 49 QuickJS golden tests pass.
Fallback: S1a uses `IndexOfAny(SearchValues)` instead of the vector loop. It is simpler and gives half the gain (−60%).
Patch: `ssr-fast-parse.patch`. Risk: low; no API, protocol or AOT impact.

### S2. Non-JSON result contract for embedded engines (L, backlog)
`JSON.stringify` in the bundle plus the .NET unescape is 5–20% of an embedded render (V8 Svelte about 20%, QuickJS Svelte about 10%). Removing it changes the native ABI and the documented `renderInertiaPage` contract. It only pays off if uncached V8 throughput becomes a goal. Not trialled.

### S3. Thread hand-offs per embedded render (M, dropped)
Each embedded render passes `BlockingCollection` → worker thread → TCS: 43k (V8) or 60k (QuickJS) instructions and 2–3 context switches for a trivial bundle. That matters only for low-concurrency latency, which the loaded box could not measure. Re-measure on a quiet machine before any work.

### SSR: looked at and left alone
- Caching the `HttpClient` instead of `CreateClient` per render: under 1%.
- QuickJS `RecycleAfterRenders` default (1000): about 0.1%.
- Engine startup: 120–205 ms, not on the request path.
- Chunked response buffer growth and the root-view splice: under 1%, no copy to remove.
- SSR cache key cost: see C3.

## Caching

### C1. Postgres store: auto-prepare and no reset on close (S, on by default)
The data source the store builds itself (`src/Inertia.Net.Postgres/PostgresInertiaCacheStore.cs:120`) prepares nothing and resets each connection before every command. The server log showed 27,672 resets for 27,700 executes. Set `MaxAutoPrepare=16` (unless the connection string sets it) and `NoResetOnClose=true` on that data source only. For a data source the app registers, document the two settings instead.
Measured: Postgres CPU per GET hit 561–758 → 229–373 µs (−50 to −67%). Wall 1.68–1.88 → 1.22–1.63 ms.
Risk: PgBouncer in transaction mode needs 1.21 or later with prepared-statement support; `Max Auto Prepare=0` opts out. Document this. Patch: `cache-pg-autoprepare.patch`.

### C2. Memory store: stop indexing the implied kind tag (M)
`MemoryInertiaCacheStore.SetAsync` (`src/Inertia.Net/MemoryInertiaCacheStore.cs:45-81`) takes a global lock, indexes every tag and registers an eviction callback for every write. That includes the implied `inertia:props`/`inertia:ssr` kind tag that every entry carries. Write entries without another tag lock-free and without the index. Clearing a kind walks `MemoryCache.Keys` instead.
Measured: untagged write 388 → 146 B and 1.78 → 0.49 µs. Kept memory per entry: props 405 → 189 B, SSR about 340 → 113 B. Throughput at 8 threads with 10% writes rose from 0.42–0.45 to 0.76–1.56 Mops/s (noisy, higher in both pairs).
Risk: clearing a kind on a cache shared with the app walks all of its keys. A custom `IMemoryCache` keeps today's indexing. Patch: `cache-memory-noindex.patch`.

### C3. SSR cache key: XxHash128 with a stored-JSON check (M, rejected)
**Decision:** keep SHA-256. A cache hit is already about 100× cheaper than a render, which doesn't justify a new core dependency and larger entries. Only the side item below ships.
`SsrKey` (`src/Inertia.Net/InertiaCache.cs:230-248`) hashes the whole page JSON with SHA-256 on every SSR request. That is about 70% of a cache hit: 3.7–4 µs for 5.7 KB, 51 µs for 89 KB. XxHash128 takes 2 µs for 89 KB, so a 64 KiB SSR hit goes from 52–83 to 14–38 µs. XxHash128 is not collision-resistant, though, so each entry must also store the page JSON and compare it on read. Without that check, crafted page data could poison the cache with another page's HTML.
Costs: the first package dependency in core (`System.IO.Hashing`), entries grow by the size of their page JSON, and old entries become misses.
The trial patch (`cache-ssrkey-xxhash128.patch`) has no comparison and must not ship as is.
**C3a (S, ships):** `SsrKey` calls `UTF8.GetBytes(mount)` on every hit for named mounts; use a stackalloc.

### C4. Postgres table: lz4 for large values (S)
Switch the value column's TOAST compression to lz4, once, from a guarded `DO` block (PostgreSQL 14+; `PostgresInertiaCacheStore.cs:47-59`).
Measured: writing a 72 KB value used 1.75–1.84 → 0.52–0.58 ms of Postgres time; reading it back 210 → 145 µs. Stored size +2%. Only new rows change. Patch: `cache-pg-lz4.patch`.

### C5. Zero-copy Redis bulk reads (S)
The internal bulk read returns `ReadOnlyMemory<byte>`, so Redis MGET slices the reply instead of copying every value again (`InertiaCache.cs:41, 310-352, 693`; `RedisInertiaCacheStore.cs:210-245`).
Measured: 16 × 4 KiB read 138,152 → 71,984 B (−48%). Internal interface only; three test fixtures change.
Patch: `cache-redis-keys-plus-bulk-zerocopy.patch` (C5 and C6 together, with the fixtures).

### C6. Redis key strings built once (S)
Build the key prefix once and each key with one `string.Concat` (`RedisInertiaCacheStore.cs:194, 204, 214`). GET 849 → 730 B, miss 719 → 592 B, about −120 B per key on writes and MGET. Same key strings.

### C7. Redis Brotli quality 4 → 2 (one line)
`RedisInertiaCacheStore.cs:300`. Encoding 64 KiB takes 735 → 388 µs for 0.6% larger output; 4 KiB takes 64 → 20 µs for 5.6% larger output. Write path only; stored format unchanged.

### Caching: looked at and left alone
- Miss coalescing works: 64 concurrent misses gave 1 load, and 64 SSR requests gave 1 render.
- The memory hit path is already cheap: 0.17–0.22 µs and 24 B.
- Brotli window size: no difference.
- Brotli decode on Redis SSR hits (about 110 µs per 64 KiB) is a CPU-for-network trade, already switchable with `CompressionThreshold = null`.
- Redis single GET and Postgres `GetManyAsync` already make one copy per value.

## Props

All props trials produced byte-identical output on `--check`, `--props-probe check`, `--hot-check` and `--feature-probe check`. Instructions per render are the minimum of 7 runs, with a spread of 1% or less.

### R1. Leaf fast path (S; closes P6)
P6's primitive-leaf path alone gives −3.6%. Most of the gain comes from two additions:

- cache the `JsonTypeInfo` for string, int, bool, long and double in `TypeEntry`;
- skip `Push`/`Decide` when the render is not partial and nothing is captured (`PropsWriter.cs:634, 909`; `InertiaPageWriter.cs:389`).

Measured: flat100 130k → 111k (−15%), flat1000 1.16M → 958k (−17%), the r-json row −2.4%, and paired wall clock on Nested2000 −19% (interquartile range −30% to −9%).
The fast path steps aside for custom converters and `WriteAsString`, so output and AOT are unchanged.

### R2. Run sync loaders without an async state machine (S)
`InertiaProp<T>.ResolveCoreAsync` and `ResolveUntimedAsync` (`InertiaProp.cs:407`; `PropsWriter.cs:1080`). x-lazy20 52.1k → 46.6k (−10.5%); r-json −2.3%.

### R3. Move rarely used `InertiaProp` fields into a lazy `Extras` object (S–M)
`InertiaProp.cs:18-39` stores once, merge, scroll and match-on fields on every prop. Moving them out takes a prop from 144 to 80 B; 20 small props go from 8,104 to 6,824 B. Internal only.

### R4. Store Task loaders without the `Wrap` adapter (S)
`Inertia.cs:267`: −88 B per prop; x-sync4 2,120 → 1,768 B.
Known bug in the naive version: delegate covariance makes `Func<Task<object>>` match `Func<object>`, which broke `CachedPropsTests.Cache_serialization_errors_are_not_rescued_and_release_the_claim`. Use an exact type check, as the combined patch does.

### R5. Pool the per-request async frames (S)
Seven methods in `PropsWriter.cs` and `InertiaPageWriter.cs:199`: −559 B per request that suspends (x-yield4 3,442 → 2,883 B); sync renders unchanged. The trade-off is the same one accepted in `0e7d959`.

### R6. `only` reloads skip unrequested lazy props (S)
`InertiaPageWriter.cs:637`, one line: a non-Always lazy `InertiaProp` that the `only` list does not name is left out of the list, as plain values already are. r-partial 53.7k → 50.3k (−6.5%).
Needs regression tests for deferred, once and live props before shipping.

### R7. Drop the shared-key scan for pages with many shared props (S)
In `InertiaPageWriter.cs:606-659`, the 64-bit mask saturates once there are a few dozen shared keys. After that, every page key scans every shared entry, and the `sharedPositions` dictionary only kicks in at 32 shared keys and 200 page props. The change removes `sharedPositions` and replaces the scan.
Measured: 30 shared keys −16 to −24%; 64 shared keys −42 to −47%; 10 or fewer, no change.

### Props combined
Instructions: r-json −3.7%, r-partial −6.3%, flat100 −14.6%, x-shared30 −26%. Allocations: x-yield4 3,441 → 2,272 B, x-sync4 2,120 → 1,512 B.
The solution builds with `-warnaserror`. Five `SsrNodeProcessTests` timing tests failed on the second run on the loaded box; they passed on the first run and are unrelated. Patch: `props-combined.patch`; each change is also in its own `props-*.patch`.

### Props: looked at and left alone
- Raising `MaxOnlySkipKeys` to 64: sparse lists −32%, dense lists +7%.
- The parallel planner costs 1.57× the instructions for tiny props; parallel props stay opt-in.
- Paired wall-clock on small pages: no result outside the noise.

## Live props

Baseline: server-side SSE fan-out is already tight. A publish to 1,000 subscribers allocates 0.7–0.9 KB in total, and 64% of server CPU is the kernel's loopback TCP. SignalR allocates 1.5–2.0 MB per publish to 1,000 subscribers. That is all inside SignalR's WebSocket pipes and out of reach. Idle connections cost 21–26 KB on SignalR against 14–16 KB on SSE. Recommend SSE for large audiences in the docs.

### L1. SSE client keeps the old stream until the new one connects (S)
The client helper (`inertia-sse.ts:67-75` in the samples and the template) reports "disconnected" when the channel set changes or drops to zero. That reloads every live prop after certain navigations. Keeping the old stream until the new one sends `connected` takes list → detail → list from 2 unneeded reloads to 0. A real dropped stream still forces exactly one.
Client only, no wire change; events on kept channels can arrive twice during the switch, which is harmless. Needs the Playwright `tests/e2e/specs/live.spec.ts` run. Patch: `live-sse-client-handover.patch`.

### L2. Spread SignalR resync like SSE's P10 (S)
`SignalRLiveTransport.ResyncAsync` (`src/Inertia.Net.Live.SignalR/SignalRLiveTransport.cs:47-51`) aborts every connection at once after a backplane gap. The SignalR client's first retry is immediate, so every client reconnects and reloads together. Abort each connection after a random 0–10 s delay.
Measured with 1,000 clients: all within 30 ms before; after, p50 5.1 s, p100 10 s, and 10 in the first 100 ms. No API or wire change. Patch: `live-signalr-resync-spread.patch`.

### L3. Docs: protect widely watched channels from reload herds (S)
A publish without values makes every subscriber reload. With 1,000 subscribers, a 16-connection DB pool and a 2 ms query, that is 1,000 loader runs, p50 120 ms / p99 254 ms. With `Cache()` plus `RemovePropAsync` before the publish, the existing fill coalescing runs the loader once: p50 7.5 ms / p99 69 ms. Publishing values costs no requests at all. Add this to the live-props section of `README.md` (around line 1779) and the docs site.

### L4. Size the live wire and SSE buffers from the payload (S)
`LiveWire.Write` and the SSE `Event()` both start an `ArrayBufferWriter` at 256 bytes (`src/Inertia.Net/LiveBackplane.cs:80`; `src/Inertia.Net.Live.Sse/SseLiveConnections.cs:89`). Nearly every message with values passes 256 bytes and grows by about 4 KB. Size them from the payload length, write the payload with `WriteRawValue`, and use `ValueEquals` in `Validate` (`LiveBackplane.cs:223`).
Measured: `LiveWire.Write` small message 5,176 → 904 B; with 2 KB of values 7,192 → 4,936 B. Backplane bytes unchanged; 28/28 SSE, backplane and wire tests pass. Patch: `live-wire-presize.patch`.

### L5. SSE writes straight to the response body (M)
Replace `SseFormatter` with direct writes to `Response.BodyWriter` (`src/Inertia.Net.Live.Sse/InertiaLiveSseExtensions.cs:135-136`). Payload copies per subscriber 3 → 1; heap per idle stream 14.8 → 13.7 KB (−7.5%); 10-event bursts −5%. CPU within noise. Same wire bytes; 20/20 SSE tests pass. Patch: `live-sse-direct-writer.patch`.

### Live: looked at and left alone
- Synchronous continuations on the SSE queue: no CPU gain, and last-subscriber p99 worse (76–90 → 126–172 ms).
- One flush per batch: Kestrel already merges sends (0.29–0.31 sends per delivery).
- Reading backplane messages without `Clone()`: worse (1,016 → 1,216 B).
- Skipping the parse when no subscriber is on the channel: 2–5 µs per message, under 0.5% of a core at 1,000 messages/s.
- Merging heartbeat timers: 10,000 idle streams cost 2–3% of a core, and that is the sends themselves.
- Client-side jitter on publishes without values: p99 254 → 71 ms, but still 1,000 loader runs. L3 is better.
- Not measured against real Redis or Postgres backplanes; in-memory backplanes ran the same encode, decode and relay code.

## Core request path

Measured on a real Kestrel server with a raw-socket client in another process. The older `--hot-*` probe builds a new `DefaultHttpContext` per request, so it cannot show these deltas; `core-probes.patch` adds a probe that can.

### G1. Lazy XSRF refresh: remember a validated token pair (M)
With `XsrfCookieRefresh.Lazy`, every page load still runs a full `ValidateRequestAsync` on the cookie pair (`src/Inertia.Net/InertiaAntiforgery.cs:170-199`). Remember a successful check, keyed by:

- the antiforgery cookie;
- the XSRF cookie;
- the user identity (auth type, name, `sub`, NameIdentifier).

The memo is bounded and needs a TTL. Skip it when a non-default `IAntiforgeryAdditionalDataProvider` is registered.
Measured: Lazy HTML page load with valid cookies 344k → 121k instructions (−65%), 4,809 → 2,835 B.
Security: the memo only decides whether to re-issue the readable cookie. Unsafe requests are still fully validated, so it cannot bypass CSRF. A stale "valid" entry (after a key revocation) means one 419 until the TTL expires. Patch: `core-af-lazy-memo.patch` (includes G3).

### G1b. Recommend Lazy in the docs (S)
**Decision:** `Always` stays the default; the docs recommend Lazy as the faster choice once G1 ships.
The default `Always` mode costs 357k instructions and about 5.8 KB per page load, against 88k and 672 B for the same page without antiforgery: roughly 4× a small page. Making Lazy the default removes `Set-Cookie` and `Cache-Control: no-store` from every page, which is a behavior change.

### G2. Load the Data Protection key ring lazily (S)
`AddInertia` calls `services.AddDataProtection()` (`src/Inertia.Net/InertiaServiceCollectionExtensions.cs:106`), which registers the hosted service that loads the key ring and XML stack at startup. Leave that hosted service out unless Data Protection was registered before `AddInertia`. A later `AddDataProtection()` (cookie auth, antiforgery, the app) adds it back; that was verified.
Measured: JIT RSS at rest 90.1 → 84.9 MB; Native AOT 35.1 → 30.1 MB (−14%).
Cost: the key ring loads on the first flash instead (not measured; measure before shipping). Patch: `core-lazy-dp-keyring.patch`.

### G3. Mark only form-binding endpoints as antiforgery-handled (S)
`MarkHandled` (`InertiaAntiforgery.cs:148-154`) puts the routing key in `HttpContext.Items` for every safe request with an endpoint. Set it only when the endpoint's metadata says `RequiresValidation: true`. GET `/healthz` 288 → 24 B; page load 5,931 → 5,717 B.
Check that `EndpointMiddleware` reads the key only for such endpoints, on .NET 10 and 11. Patch: `core-af-items.patch`.

### G4. AOT feature switch for SSR over HTTP (M, backlog)
Inertia doubles a minimal AOT binary (9.49 → 18.36 MB). Data Protection adds 5.9 MB and HttpClient for SSR adds 3.1 MB; Inertia.Net's own code is about 0.4 MB. A trimming feature switch (on by default) for the HTTP SSR transport would save about 3 MB for apps on embedded SSR or no SSR. It needs the gateway's transport split out. Not trialled.

### Core: looked at and left alone
- **P8 (Content-Length on HTML): closed.** HTML responses average 1.007 sends against 1.000 for JSON; Kestrel already merges the final flush with the chunk terminator.
- Middleware cost on non-Inertia requests: about 3.9k instructions (about 1 µs). Inertia.Net code is 1–5% of server instructions on page requests.
- HTML and JSON visits cost the same; 409 and 303 responses are cheap.
- Flash/errors round trip: 215k instructions on the consuming request, about 70% of it Data Protection key derivation. No cheap fix.
- MVC costs 7% more than Minimal API, all in MVC's action invoker; the FastEndpoints wrapper is a pass-through.
- Metrics with no listener and DevTools when off: negligible.

## Decisions

Settled on 2026-12-10:

1. **C3:** keep SHA-256 for the SSR cache key. Only the mount stackalloc fix (C3a) ships.
2. **G1b:** `Always` stays the default XSRF refresh mode. G1 ships, and the docs recommend Lazy.
3. **C1:** auto-prepare and `NoResetOnClose` are on by default for the data source the Postgres store builds itself, unless the connection string sets `Max Auto Prepare`. The PgBouncer caveat and the opt-out go in the docs. App-registered data sources are only documented.
4. **S2 and G4:** first deferred, then shipped in 1.13.3 on request. S2 keeps the JSON text contract working alongside the object.

## Order of work

| Phase | Items | Why together |
|---|---|---|
| 1 | S1, R1, R2, R7, C5, C6, C7, L4, G3, C3a | Small, no API or behavior change, patches ready |
| 2 | R3, R4, R5, R6, C2, L5, L2 | Internal restructuring; R6 needs new tests |
| 3 | G1, G2, C1, C4 | Antiforgery, startup and Postgres changes that need extra tests or docs |
| 4 | L1, L3, G1b docs, SSE-for-large-audiences docs | Client helpers (Playwright) and documentation |
| 5 | S3 | Only if a quiet-machine measurement shows a latency gain |
| 6 | S2, G4 | Deferred at first, then done before the release |
| Rejected | C3 | Keep SHA-256 |

Every item ships with:

- a regression test;
- a CHANGELOG entry;
- README and docs-site updates where behavior or guidance changes;
- its before and after numbers, measured again on a quiet machine;
- a row in `tests/Inertia.Net.Benchmarks/RESULTS.md`.

Before each release, run the full verification: the `-warnaserror` build and full test suite on net10.0 and net11.0, `eng/aot-smoke.sh`, and the Playwright suites. None of these ran against the combined patches during this research.

## Progress

| ID | Status | Shipped as | Numbers |
|---|---|---|---|
| S1 | Shipped | Vectorized fast path in `ParseRender` | Parse 714k → 113k instr (todos-25); gateway render −76% |
| S2 | Shipped | Bundles may return the `{head, body}` object; the bridges write HTML as 0x00, head length, head, body. JSON text still accepted; V8 ABI 2 | Not measured locally; run the SSR benchmark workflow on GitHub |
| S3 | Dropped | — | Quiet machine: a trivial embedded render, hand-off included, takes 3–4 µs at p50 against 226 µs (V8) and 995 µs (QuickJS) for a Svelte page |
| C1 | Shipped | `MaxAutoPrepare=16` and `NoResetOnClose` on the store's own pool, unless the connection string names them | PG CPU per hit −50 to −67% |
| C2 | Shipped | Kind-only entries skip the tag index; kind clears list the cache's keys | Untagged write 1.78 → 0.49 µs |
| C3 | Rejected | — | — |
| C3a | Shipped | Mount name hashed from a stack buffer | — |
| C4 | Shipped | lz4 TOAST compression on PostgreSQL 14+ | 72 KB write 1.8 → 0.55 ms |
| C5, C6 | Shipped | Zero-copy Redis MGET, keys built once | 16 × 4 KiB read −48% |
| C7 | Shipped | Brotli quality 2 | 64 KiB encode 735 → 388 µs |
| R1–R7 | Shipped | As planned; R4 with the exact-type check | See the props section; small pages unchanged within noise |
| L1 | Shipped, revised | Handover on channel-set changes only. Playwright found that a page swap can drop every subscription for a moment; that case still reports a disconnect, and only a connected stream drains | Playwright live suite stable on React, Vue and Svelte |
| L2 | Shipped | Aborts spread over 10 s, on the app's `TimeProvider` | — |
| L3 | Shipped (docs) | — | — |
| L4 | Shipped, revised | Buffers sized from the payload; SSE keeps `WriteTo` so an indented payload never puts a newline in a `data:` line | `LiveWire.Write` 5,176 → 904 B |
| L5 | Shipped | SSE written to `BodyWriter`; byte-identical to `SseFormatter` (tested) | — |
| G1 | Shipped | Memo of validated pairs, 1 minute, 4,096 entries | −65% CPU per Lazy page load |
| G1b | Shipped (docs) | Lazy recommended; `Always` stays the default | — |
| G2 | Shipped | Key-ring warm-up left out unless the app registered Data Protection | −5 MB RSS |
| G3 | Shipped | Routing key only for form-binding endpoints | 288 → 24 B |
| G4 | Shipped, revised | `InertiaSsrHttp=false` feature switch | Minimal AOT app 18.47 → 18.18 MB. The planned 3 MB was wrong: Data Protection's X509 chain code keeps `HttpClient` anyway |
