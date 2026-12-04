# Performance research: Inertia.Net 1.11.0, whole library

**Summary.** No single change makes every request much faster, because the adapter's own share of a request is already small: an Inertia JSON visit costs about 21% more instructions than a plain ASP.NET JSON endpoint returning the same data. Eleven trial patches together cut that request by 5%, halve its allocations, and produce byte-identical output. The large gains are in specific workloads, and they are large: a cold dashboard on a remote cache store (52 ms → 2.6 ms), partial reloads on wide pages (−43% to −64%), mixed large and small pages (−31% allocation), multi-tenant Vite tags (4 KB → 0), startup memory (−10 MB), live fan-out (2.7 MB → 4 KB per publish at 10,000 subscribers), and server-side rendering (3.4× throughput from configuration alone).

Researched 4 December 2026 against `main` at `3bbe479`. **Nothing in `src/` was changed on any branch.** Every change below is a trial patch saved under [`benchmarks/perf-research/`](../benchmarks/perf-research/). This document covers the request path, props, caching and stores, startup and memory, live updates, the wrappers, and the six items of [`performance-review-main-2026-12-04.md`](performance-review-main-2026-12-04.md) (section 7, in full). Server-side rendering and the QuickJS decision are summarized in section 8; the detail is in [`performance-and-embedded-ssr-research-2026-12-04.md`](performance-and-embedded-ssr-research-2026-12-04.md).

**Read this first about the numbers.**

- The machine (8 logical CPUs) was shared and busy for most of the day (load average 5–38). Wall-clock times are shown only where the difference is far outside the noise. The reliable measures are **allocated bytes** (exact), **user-space instructions** (`perf stat -e instructions:u`, repeatable to about ±1%), and command or statement counts.
- Each area was first measured by a separate research run. After a machine restart I applied all the kept patches to one fresh checkout and **re-measured the headline numbers myself** on base/patched/patched/base order. Tables marked "re-measured" are from that pass; the rest are from the area's own run, with raw output in the linked folder.
- A saving per call is not a saving per application. Each row says which workload it applies to.

## 1. Everything, ranked

Ranked by size of gain × how many applications see it × how safe the change is. "Patch" paths are under `benchmarks/perf-research/`.

| # | Change | Who benefits | Measured | State | Patch |
|---|---|---|---|---|---|
| 1 | Run more than one SSR sidecar; turn the render cache on for public pages | Every SSR app | 1 → 4 Node instances: 1,344 → 4,537 renders/s (React, 25 rows) | Available today, configuration only | none (section 8) |
| 2 | Do not make the response wait for cache-store writes on a miss | Apps with a Redis or Postgres cache store and several cached props per page | 16 missed props: p50 52–55 → 2.6 ms (Redis), 56 → 3.3–3.8 ms (Postgres). 4 missed props: 12–13 → 1.6–1.9 ms | **Trial fails one existing Redis test.** Needs a design choice (section 5) | `cache/trial-remote-miss-write-behind.patch` |
| 3 | Per-request allocations and lookups (reuse metadata lists, skip cookie parsing, skip clock reads and feature lookups, write primitives directly, shared-key mask) | Every request, including requests that are not Inertia | JSON visit 1,792 → 856 B and −3.8% instructions; through the pipeline −5.1%; a pass-through request −12%, with cookies 4,520 → 1,976 B and −26% | Verified, byte-identical output | `hot/ALL-ABCD.patch`, `props/T1`, `props/T6` |
| 4 | Skip unrequested plain props on `only` partial reloads | Partial reloads of 1–3 props on pages with many props | 1 of 100: −50% instructions; 1 of 1,000: −64%; 3 of 100: −43% | Verified, with one regression: `only` 50 of 100 costs +7–12% | `props/T3b-buildprops-skip-unrequested.patch` |
| 5 | Delay the oversized page buffer (plan item 2) | Components that return megabytes on some visits and little on others | After a 2.1 MB page, the next three small pages allocate 5.48 MB → 168 B. `LSLSLSLS` 3.85 → 2.66 MB/render | Verified. No all-small penalty. RSS did not improve | `plan/patches/item2-deferred-oversized-page-buffer.patch` |
| 6 | Vite tag cache key with a fixed CDN (plan item 1) | Many path bases (tenants) with one `AssetBaseUrl` | 4,072 → 0 B per HTML visit; 3.4–5.7 → 0.13–0.18 µs | Verified | `plan/patches/item1-vite-cdn-tag-key.patch` |
| 7 | Do not load the data-protection key ring at startup | Apps that do not otherwise use cookie auth, antiforgery or session | RSS 78.8 → 68.8 MB; CPU to started 375–380 → 340 ms | Verified. The cost moves to the first request that reads or writes the state cookie | `start/t1-lazy-dataprotection-keyring.patch` |
| 8 | SSE stream loop without per-event allocations | Live updates over SSE with many subscribers | 272 → under 14 B per delivered event; 2.72 MB → 4 KB per publish at 10,000 subscribers; idle memory per subscriber −0.78 KB | Verified | `start/l1-sse-stream-loop-no-per-event-alloc.patch` |
| 9 | One `MGET` for a page's cached props (plan item 5) | Redis store, several cached props per page | 16 `GET` → 1 `MGET`; client allocation 31.2 → 19.9 KB per page. Latency unchanged | Verified on a single Redis. Cluster not tested | `cache/trial-redis-mget-lease.patch` |
| 10 | Write long strings in segments | Props holding a string near or above 1 MB | 1 MB string: 4.33 → 1.18 MB allocated per render | Verified. Costs +1% instructions (ASCII) to +4–11% (emoji) | `props/T5-long-string-segments.patch` |
| 11 | Pooled async builders on the prop resolve path | Async props that really suspend (database, HTTP) | Allocation −38% to −47% on yielding async props | Allocation verified; CPU effect not measurable (see section 4) | `props/T2-pooling-async-builders.patch` |
| 12 | Memory store: no index entry for an entry's own kind tag | In-memory cache with frequent invalidation | Untagged entries, 10% writes: roughly 2–4× throughput; lock contention gone on one thread | Direction is clear, size is not (very noisy run) | `cache/trial-memory-store-kind-tag.patch` |
| 13 | SSR cache key without per-call allocations | SSR render-cache hits | 1,136 → 848 B per hit; −4.5% instructions at 1.5 KB | Verified | `cache/trial-ssrkey-alloc.patch` |
| 14 | Broadcast props: parse once (plan item 4) | `BroadcastPropsAsync` callers | −72 B per call; −3% to −12% instructions on medium and large payloads | Verified | `plan/patches/item4-broadcast-jsonelement-parse.patch` |
| 15 | `Vary`: no closure on the empty path (plan item 3) | Every page response | 24 → 0 B per page | Verified. The one-pass merge was closed | `plan/patches/item3-vary-closure-only-on-slow-path.patch` |
| 16 | DevTools recording without clones (plan item 6) | Developers recording large pages | −7% allocation while recording | Verified. The real cost is elsewhere (section 7) | `plan/patches/item6-devtools-nonmutating-redacted-write.patch` |

Rows 3–16 except row 2 are the "11 kept" set of section 9. Row 1 and the QuickJS renderer are separate work.

## 2. Where a request's time goes

Re-measured on one thread, in-process, Release JIT on .NET 10. `r-` rows call the page writer directly with a reusable context and `Stream.Null`. `p-` rows run the whole middleware pipeline.

| Scenario | Allocated B, main → 11 patches | Instructions, main → patched | Change |
|---|---:|---:|---:|
| Raw `System.Text.Json` of the same 20 props (floor) | 312 → 312 | 93.4k → 93.4k | 0% |
| JSON visit, 20 mixed props (`r-json`) | 1,792 → **856** | 112.3k → 108.0k | −3.8% |
| Typed page object (`r-poco`) | 1,608 → **832** | 81.7k → 79.0k | −3.4% |
| Partial reload, 2 of 20 (`r-partial`) | 624 → 600 | 57.8k → 53.6k | −7.3% |
| HTML page with Vite tags (`r-html`) | 1,856 → **920** | 120.3k → 115.5k | −4.0% |
| Plain ASP.NET JSON endpoint, pipeline | 2,672 → 2,616 | 111.3k → 108.6k | −2.3% |
| Inertia JSON visit, pipeline | 4,224 → **3,232** | 135.1k → 128.2k | −5.1% |
| Inertia HTML visit, pipeline | 4,056 → **3,064** | 138.9k → 131.6k | −5.2% |
| Partial reload, pipeline | 3,336 → 3,256 | 81.2k → 74.5k | −8.3% |
| Version mismatch (409) | 1,632 → 1,608 | 11.8k → 10.6k | −10.0% |
| Redirect | 2,016 → 1,960 | 19.4k → 18.2k | −6.2% |
| Non-Inertia request through `UseInertia` | 1,992 → 1,936 | 14.5k → 12.8k | −12.3% |
| Same, with ordinary cookies on the request | 4,520 → **1,976** | 20.4k → 15.0k | **−26.5%** |
| Same request without `UseInertia` (control) | 1,912 → 1,912 | 10.5k → 10.5k | 0% |

What this says:

- The page writer costs 20% more instructions than raw `System.Text.Json` on 20 props. The patches bring that to 16%. There is no hidden 2× here to find.
- `UseInertia` adds about 4,000 instructions to a request that is not an Inertia request (a health check, an API call, a static file behind it). On `main`, if that request carries any cookie, Inertia parses all of them to look for its own, which costs 2.5 KB and 6,000 instructions. The cookie pre-check removes that.
- After the patches, about 620 B of the remaining 856 B on a JSON visit is `System.Text.Json`'s own `WriteStackFrame[]`, allocated when a nested object prop is serialized. That is the floor without a change in how props are handed to the serializer.
- A profile of the JSON visit shows no single hot spot: the largest symbol is `System.Text.Json`'s object converter at 6%, and the adapter's own methods are each under 6% ([`hot/raw/r-json.prof.txt`](../benchmarks/perf-research/hot/raw/r-json.prof.txt)).

**No requests-per-second claim is made.** A Kestrel run with a raw-socket load client was tried, and the same build differed from itself by more than the patches could move it ([`hot/raw/e2e1.txt`](../benchmarks/perf-research/hot/raw/e2e1.txt)). Expect roughly the instruction change, 4–8%, on a quiet host.

## 3. Request hot path

Evidence: [`benchmarks/perf-research/hot/`](../benchmarks/perf-research/hot/). Four patches, each measured alone and together.

| Patch | What it does | Effect |
|---|---|---|
| A. Metadata reuse | The props writer keeps its `deferredProps`, `onceProps` and merge lists between renders of the pooled writer (cleared, dropped when large) instead of allocating dictionaries and lists per page. The path string of a top-level key reuses the key | JSON visit 1,792 → 880 B; −1.2% to −2.2% instructions |
| B. Cookie pre-check | Before touching `Request.Cookies` (which parses every cookie), check whether the raw `Cookie` header can contain the state or session cookie name | Requests with other cookies: 4,520 → 1,976 B, −23% instructions |
| C. File cache fast path | A loaded manifest or template that is never reloaded outside Development is returned without reading the clock; the manifest hash is remembered | −0.7% on HTML, −9% on the 409 path |
| D. Middleware lookups | A request that is neither Inertia nor recorded by DevTools gets no tracker and skips its feature lookups | −4% to −8% on pass-through requests |

All 20 probe scenarios produce the same response hash on `main` and on the patched build.

## 4. Props pipeline

Evidence: [`benchmarks/perf-research/props/`](../benchmarks/perf-research/props/). Instructions per render, one thread.

| Patch | Rows that moved | Rows that did not |
|---|---|---|
| T1. Strings, integers and booleans written directly instead of through `JsonSerializer.Serialize` | Flat props: −3% (5 props), −6% (20), −8% (100), −9% (1,000). Dictionary rows 30 KB: −7.5% | Lists, typed pages, anything dominated by one large value: 0% |
| T3b. On an `only` reload, a plain value whose top-level key is not requested is not listed at all | only 1 of 100: 64.1k → 32.2k (−50%). only 3 of 100: −42%. only 1 of 1,000: −67%. Nested only 1: −43% | `except` reloads: 0% to +3%. **only 50 of 100: +7% to +12%** |
| T6. Shared-prop keys matched with a bit mask instead of repeated lookups | 10 shared + 20 page props: −11.5%. 30 shared + 100 page props: −25% | 3 shared props: −4% |
| T2. Pooled async method builders on four resolve methods | Async props that suspend: 6,264 → 3,848 B (5 props), 103 KB → 54 KB (100 props) | Synchronous and already-completed async props: 0% |
| T5. A string longer than about 170 KB is written in segments, so the writer never asks for the worst-case escaped size in one span | 1 MB string: 4.33 → 1.18 MB allocated. Non-ASCII: 5.88 → 1.96 MB. Emoji: 12.1 → 3.4 MB | 20 KB and 100 KB strings: unchanged. Instructions +1% (ASCII), +4% to +11% (emoji) |

Limits of this area:

- Instruction counts are per thread, so they are **meaningless for props that suspend** and resume on another thread. T2's allocation numbers are exact; its CPU effect is unknown.
- In the combined run two rows moved the wrong way against their single-patch results: "20 shared + 1,000 page props" (+8.4% combined, −6.7% with T6 alone) and "64 shared + 100 page props" (+2.7% against −17%). The probe's source files were lost in the machine restart before I could re-run those rows. Treat wide pages with many shared props as **not verified** for the combined set.
- The T3b regression at `only` 50 of 100 is real and repeatable. A cut-over on the number of requested keys would remove it; that was not trialled.

Things that are already fine and need no change: a typed page, a `List<T>`, a lazy list and a plain list all cost the same at 1 KB, 30 KB, 300 KB and 3 MB (within 0.3%). Types not registered in the source-generated context cost 47% more at 30 KB, which is `System.Text.Json`'s reflection path, not the adapter. The compiled EF pager uses 20% fewer instructions and 21% less memory than `ToPageAsync` (534k against 667k instructions with a count), and `ToPageAsync` is within 4% of the hand-written query.

## 5. Caching, state and stores

Evidence: [`benchmarks/perf-research/cache/`](../benchmarks/perf-research/cache/) and [`verify/`](../benchmarks/perf-research/verify/).

### A cache miss on a remote store holds the response for every store write

This is the largest latency finding outside SSR. On `main`, when a cached prop misses, the page writer reads the key again, runs the loader, then **awaits the store** (for Redis: one script, a `SET`, an `UNLINK` and an `SMEMBERS`) before moving to the next prop. Props resolve one after another, so a page with N missed props waits for about 5N round trips before the response is written.

Re-measured against Redis 7 and PostgreSQL 18 in local containers, a dashboard of N cached props, every prop missing:

| Store, props | Commands per page, main → trial | Page p50, main | Page p50, trial |
|---|---|---:|---:|
| Redis, 4 | 8 `GET` + 16 writes → 1 `MGET` + 16 writes | 12.2–12.9 ms | **1.6–1.9 ms** |
| Redis, 16 | 32 `GET` + 64 writes → 1 `MGET` + 64 writes | 52.5–54.9 ms | **2.6 ms** |
| Postgres, 4 | 9 statements → 5 | 13.0–14.1 ms | **2.3–2.4 ms** |
| Postgres, 16 | 33 statements → 17 | 55.8–56.7 ms | **3.3–3.8 ms** |

The milliseconds belong to this machine (containers behind Docker's proxy; Postgres syncing each write). What transfers is the shape: time grows linearly with missed props on `main` and stays nearly flat in the trial. With a 1 ms network round trip to the store, 16 cold props would cost about 80 ms of waiting.

The trial ([`trial-remote-miss-write-behind.patch`](../benchmarks/perf-research/cache/trial-remote-miss-write-behind.patch)) skips the second read on remote stores and starts the store without awaiting it. **It fails one existing test**, `A_server_that_cannot_be_reached_renders_without_the_cache_and_fails_invalidation`: with Redis down, a second request that arrives while the first one's store is still timing out now joins that fill and gets the first request's value, where `main` loads again. I confirmed the failure is caused by this patch alone (it passes with the patch removed, fails every time with it). Without this patch the miss times are unchanged from `main`, so the gain is entirely here.

Three ways forward, none trialled beyond the first:

1. Keep write-behind and change the test's expectation. The response can then finish before the value is stored; a request that follows at once may load again.
2. Start each prop's store as it is loaded, and await them all together at the end of the render. The response waits for the slowest store instead of the sum. This keeps today's semantics and should pass the failing test.
3. Batch a page's stores into one pipeline or one statement.

Option 2 is the one to try first.

### Hits

| Path | Instructions | Allocated |
|---|---:|---:|
| JSON visit, no cache | 35.5k | 537 B |
| One cached prop, hit | 40.4k | 768 B |
| One cached prop with tags, hit | 56.1k | 897 B |
| 16 cached props, hit | 80.9k | 5,952 B |
| HTML, no SSR, 1.5 KB page | 47.6k | 632 B |
| SSR render-cache hit, 1.5 KB page | 61.4k | 1,141 B |
| SSR render-cache hit, 22 KB page | 141.1k | 1,156 B |
| SSR render-cache hit, 87 KB page | 374.6k | 1,139 B |
| SSR render through the gateway, 1.5 KB (the .NET side only) | 1,128k | 2,424 B |

- A cached-prop hit costs about 5,000 instructions over no cache. Tags add 16,000 per hit, which is worth knowing before tagging everything.
- **On a large page an SSR cache hit is mostly SHA-256.** The key is a hash of the whole page JSON: 2.4 µs at 1.5 KB, 12 µs at 22 KB, 48 µs at 89 KB, 546 µs at 1 MB. At 87 KB the hit costs three times a client-rendered HTML response. `XxHash128` is 25 times faster at that size, but it is not collision-resistant, and page JSON contains user-controlled text, so a crafted collision could serve one page's HTML for another. I do not recommend switching the hash. The trial only removes the key's allocations (1,136 → 848 B, −4.5% instructions).
- Redis hits: `MGET` replaces N `GET`s and cuts client allocation by 19% (4 props) to 36% (16 props). Latency did not change, because the `GET`s were already pipelined.

### Other measurements

- **Stampedes are handled.** 64 concurrent misses on one key run 1 loader and 1 SSR render. With `StaleFor`, an expiry herd runs 0 blocking loads.
- **Memory per entry:** 405 B of overhead for an untagged prop entry, 518 B with two tags, 255 B for an SSR entry, on top of the key and value.
- **At `Ssr.Cache.MaxBytes` the cache thrashes.** With a 4 MiB cap and 64 KiB entries, 1,320 of 2,000 writes were refused or evicted immediately. An app at its cap renders, stores and discards. No change was trialled; size the cap for the working set.
- **In-memory store under invalidation.** Read-only hits scale to 5–15 million per second. With 10% invalidations on uniformly spread keys, throughput falls to 0.1–0.4 million per second with visible lock contention. The kind-tag trial raised untagged throughput to 0.2–1.5 million. The run was too noisy to give a ratio.
- **Redis tag removal** is linear: 1,000 keys with 3 tags in 19 ms, 100,000 keys in 2.7 s.
- **State and antiforgery cost more than rendering.** In a TestServer pipeline: a plain request 128k instructions; reading a state cookie (flash or errors after a redirect) 239k; antiforgery 325k–344k. The extra 111k for the state cookie is ASP.NET data protection decrypting it, about the cost of rendering a 20-prop page. It applies only to the request after a redirect that carried flash data. No trial; the cost is in the framework.

## 6. Startup, memory at rest, live updates, wrappers

Evidence: [`benchmarks/perf-research/start/`](../benchmarks/perf-research/start/). Fresh processes, 20 interleaved runs, JIT, server GC.

| | Plain ASP.NET | Inertia, main | With T1 | main + ReadyToRun |
|---|---:|---:|---:|---:|
| RSS, MB | 64.7 | 78.8 | **68.8** | 79.5 |
| Private dirty, MB | 18.6 | 22.3 | 20.5 | 22.1 |
| CPU to `ApplicationStarted`, ms | 260 | 375–380 | **340** | 360 |
| Methods JIT-compiled at started | 234 | 488 | 459 | 328 |
| Assemblies loaded | 83 | 95 | 92 | 95 |
| Timers / threads at rest | 0 / 27 | 0 / 27 | 0 / 27 | |

- **About 9.5 MB of the library's 14 MB at rest is the data-protection key ring**, loaded at startup by a hosted service: OpenSSL's `libcrypto` 3.6 MB, `System.Private.Xml` 3.1 MB, cryptography 0.9 MB. Inertia needs it only when a state cookie is read or written. T1 removes that hosted service when `AddInertia` is the one that added data protection. Apps that use cookie authentication, antiforgery or session add it back and gain nothing.
- Smaller items, not patched: `AddHttpClient` loads `System.Net.Http` even with SSR off (about 1.2 MB); `ViteDevServer.StartAsync` loads `System.Diagnostics.Process` even when it starts nothing; the first HTML render builds an `SsrEndpoint` with a rate limiter even with SSR off.
- ReadyToRun compiles fewer methods at startup and saves no memory. Native AOT: Inertia adds 8.7 MB to the binary, 6.0 MB of it framework dependencies.
- The library starts no timers and no threads at rest.

**Live updates (SSE).** Publishing to N subscribers of one channel through the real stream loop:

| Subscribers | Allocated per publish, main → L1 | Per delivered event | CPU per delivered event |
|---:|---:|---:|---:|
| 100 | 28.6 KB → 1.3 KB | 286 → 13 B | 5.9–12.8 → 3.1–11.0 µs |
| 1,000 | 273 KB → 1.4 KB | 273 → 1.4 B | 10.9–16.8 → 6.6–10.4 µs |
| 10,000 | 2.72 MB → 1.6–4.3 KB | 272 → 0.4 B | 7.9–10.1 → 4.9–7.0 µs |

The allocation on `main` comes from `Task.WhenAny`, `AsTask` and a cancellation registration per wait. L1 sends the idle ping through the queue so the loop waits on the queue alone. One `PeriodicTimer` per connection remains (10,000 timers at 10,000 subscribers). Publishing to another channel is O(1). SignalR fan-out and SSE over real sockets were not measured.

**Wrappers.** The same page through Minimal API, MVC and FastEndpoints costs 161k, 172k and 166k instructions per request. A plain JSON endpoint in each framework costs 141k, 152k and 147k. So Inertia adds about 20k in all three, and the wrappers add under 50 B of their own; the difference between them is the host framework. A Razor root view instead of the default template adds 6.4 KB and 16% instructions per HTML render.

## 7. The six-item review, with results

The review's text is in [`performance-review-main-2026-12-04.md`](performance-review-main-2026-12-04.md). Each item below restates what it asked for and reports what was measured against its acceptance criteria. Evidence: [`benchmarks/perf-research/plan/`](../benchmarks/perf-research/plan/); item 5 is in `cache/`.

### Item 1. Reuse CDN-backed Vite tags across request paths: keep

*The review:* `ViteAssets.RenderTagsUtf8` keys its tag cache on `(entries, pathBase, pageModule)`. With a fixed `AssetBaseUrl` the path base does not change the HTML, yet it changes the key, and the cache stops admitting after 256 combinations. A later tenant then pays the miss on every HTML visit. Use an empty path-base component in the key when `AssetBaseUrl` is set.

*Experiment, as specified:* one production manifest, one JS entry and its CSS, no nonce; warm `/t0`–`/t319`; call for `/t300`; fresh process per variant; base/trial/trial/base; three blocks of 200,000 calls.

| `/t300` after warming 320 paths | main | trial |
|---|---:|---:|
| Fixed CDN, B per call | 4,072 | **0** |
| Fixed CDN, CPU µs per call (re-measured) | 3.4–5.7 | **0.13–0.18** |
| Fixed CDN, instructions per call | 24.7k–32.9k | **1.9k** |
| No CDN, B per call | 3,728 | 3,728 |
| Single path, warm hit, instructions | 2,150 | 2,165–2,298 |

*Acceptance:* tag output hash identical in each mode; no-CDN paths still produce distinct, correct URLs for all 320 bases; page modules, SRI/CSS, prefetch, two distinct nonces (never cached) and Development manifest reload all covered by four new tests in `ViteAssetsTests`, 62 of 62 passing on net10 and net11. The single-path warm hit is inside its own run-to-run spread. The change is one line of source.

### Item 2. Delay oversized page-buffer allocation: keep

*The review:* after one multi-megabyte full render, `InertiaPageWriter` allocates for that size before writing the next page, and the hint shrinks by a quarter per render. Start with a pooled 4 KiB buffer when the hint exceeds the pooling limit and remember the hint for the first growth. Do not clamp the hint (that made alternating pages worse: 3.85 → 4.33 MB per render). Prefer a design with no all-small penalty.

*Result:* the review's trial added an `int` field and cost +8 B on every render. The kept variant stores the deferred hint in the sign bit of an existing field, so **all-small renders stay at 56 B**.

| Sequence (`L` = 2.10 MB, `S` = 160 B), re-measured | main, B/render | trial, B/render |
|---|---:|---:|
| Three small pages after one large | 2.37 MB, 1.78 MB, 1.33 MB | **56, 56, 56** |
| `LSLSLSLS` | 3,848,400–3,849,700 | **2,663,800–2,665,100** |
| `LSSSSSSL` | 1,767,300–1,768,200 | **1,082,300–1,082,500** |
| `SSSSSSSS` | 56 | 56 |
| `LLLLLLLL` | 2,367,000–2,368,300 | 2,366,500–2,367,000 |
| Stable page just under 1 MiB | 4.29 MB | **3.12 MB** |
| Stable page just over 1 MiB | 4.60 MB | **3.34 MB** |

The last two rows are a gain the review did not predict: the up-front allocation was wasted because the JSON writer's worst-case request for one huge string forces a larger buffer anyway.

*Acceptance:*

- Byte equality: 20 pages, JSON and HTML-safe, including `</script>`, U+2028, control characters, non-ASCII, emoji, one 2.4 MB string against 300,000 small strings. Every hash identical.
- Converter exception and cancellation with an oversized hint: no bytes written, next render correct. `PageWriterTests` 50 of 50; the new allocation test fails on `main` as it should.
- Stable 4 KiB and 64 KiB pages: identical to `main`.
- Kestrel replay, 1 and 32 clients, `LSSSSSSL`: allocation per request 3.16 → 2.42–2.45 MB (1 client) and 3.09–3.22 → 2.50–2.53 MB (32 clients); gen2 collections per 1,000 requests 87–88 → 63 and 25–26 → 18–20.
- **Not met:** RSS did not improve (peak and settled within noise). Fixed-rate p95/p99 was not run; the replay was closed-loop only, at load average 15–38. All-small CPU in that replay was 294–298 µs against 275–289 µs, while instruction counts show no difference. Re-run that one row on a quiet host before shipping.
- Break-even: there is no allocation loss case. A large page pays one extra 4 KiB rent and a copy of at most 4 KiB.

### Item 3. Merge existing `Vary` headers without repeated scans: one-pass merge closed; a smaller fix kept

*The review:* first count the initial-header shapes in a representative pipeline; trial a one-pass merge only if justified; keep the empty path cheap.

*Shape count* over six Kestrel pipelines (none; response compression before and after `UseInertia`; output caching; CORS with two origins; an app setting `Vary` before the action): the header was **empty when Inertia saw it in five of six**. Compression and CORS add their values when the response starts, after Inertia. Only the app that set `Vary` itself produced a non-empty shape. The review's `Accept-Encoding` and already-complete shapes never occurred.

*One-pass mask trial:* 312 → 40 B and 6.1k → 2.9k instructions on the `Accept-Encoding` shape, repeatable, for a shape that does not occur. **Closed.**

*Found instead:* the empty path allocates 24 B per page on `main`. It is not the header setter, as the review assumed, but the closure of the LINQ lambda, allocated at method entry. Moving the LINQ into a helper makes the empty path allocation-free with identical output. Kept; it is 24 B per page.

### Item 4. Remove one DOM clone when resolving live props for a broadcast: keep

*The review:* `WriteBroadcastAsync` parses a `JsonDocument`, clones the root and disposes the document. Use `JsonElement.Parse` as `LiveEnvelope.Build` does. Run the public entry point with flat dotted keys, rescued values, async loaders and cancellation, and read the element after another broadcast has reused the pool.

*Result through `Inertia.BroadcastPropsAsync`:* raw JSON hash identical; the element reads correctly after a second broadcast reused the pool; cancellation throws on both builds. Allocation 424 → 352 B (small), 3,328 → 3,256 B (2,965-byte payload). Instructions neutral on small, 26.8k–27.3k → 23.4k–24.1k on medium, 196k–201k → 187k–191k on 100 KB. One assertion added to `AdapterParityTests`.

### Item 5. Redis multi-key reads against the existing pipeline: keep, small

*The review:* compare overlapped `GET`s with a same-slot `MGET` for 1, 4, 16 and 64 props, with all hits and 50% misses; if the pipeline is as fast at fixed load, stop.

*Result:* commands per page fall from N to 1. Client allocation falls 19% at 4 props, 36% at 16, 41% at 64 (128 → 75 KB). **Page latency did not change** in any run; the `GET`s already overlap, as the review expected. Single-key reads keep one `GET` and now read into a pooled lease. By the review's own rule this is a stop on latency and a keep on allocation and command count. Not done: Redis CPU, network bytes, a large value among small ones, concurrent dashboards, and **Redis Cluster** (the patch relies on the documented hash-tag `KeyPrefix`). The Redis suite passes with the patch on a single server.

The larger Redis finding is not the read. It is the miss path in section 5.

### Item 6. Reduce duplicate JSON trees during DevTools detail recording: keep, with a caveat

*The review:* profile recording off and on for 1, 32 and 128 KiB pages, with and without redacted fields; trial a non-mutating redacting write; the off path must have no new work.

| Recording on, allocated per render + record | main | trial |
|---|---:|---:|
| 1 KiB | 314 KB | 293 KB |
| 32 KiB (21.9 KB page) | 6.69 MB | 6.24 MB |
| 128 KiB (88.8 KB page) | 26.9 MB | 25.1 MB |
| 128 KiB with redacted fields | 21.5 MB | 20.0 MB |
| Recording off, any size | 240 B | 240 B |

The stored entry is identical on both builds apart from timings; no secret appeared in any entry; a prop with a nested sensitive field still has its size omitted. CPU per record overlaps. **The clones were 7% of the cost.** Recording an 88 KB page allocates 26.9 MB and takes about 60 ms, 300 times the page. The rest is elsewhere in `Write` and `WriteProps` and was not profiled. That, not the clones, is the real item, and it affects only developers with recording on.

### Where existing features already pay off

The review's table, with what this research measured for each row.

| If profiling shows… | What to use or check before changing the library | Measured here |
|---|---|---|
| A small partial reload spends most of its time loading other data | Deferred and optional props, lazy endpoint shares; `SkipUnrequestedSharedFactories` is opt-in because factories can have side effects. A selector index for very wide lists needs evidence; keep the common 1–3 selector case fast | The evidence now exists: skipping unrequested plain props halves a 1-of-100 reload and costs 7–12% at 50 of 100 (section 4, T3b). Plain values are skipped; shared props and `InertiaProp`s are not, so no loader behavior changes |
| First visits are slow but later JSON visits are fast | Split SSR cache hits, misses and direct renderer calls; check hit rate, page size and renderer CPU before optimizing C# transport | A 25-row React render: 0.40 ms in Node with no HTTP, 0.66 ms inside the sidecar process, 1.30 ms of total CPU with one sidecar. The .NET side of a render is about 1.1 million instructions. A hit on a large page is dominated by hashing the page (section 5) |
| List pages are database-bound | Separate page fetch from exact count; capped or no-total paging; compiled EF pager | Compiled pager: −20% instructions and −21% memory against `ToPageAsync`; skipping the count saves another 10–14% (SQLite, in memory) |
| Memory rises on large HTML pages | The default template slices bodies at 32 KiB; Razor uses a different writer; measure under slow clients | Item 2 removes the repeat allocation after a large page. A Razor root view adds 6.4 KB per render. Slow clients were not measured |
| CPU rises with many live subscribers | SSE encodes once per publish and has a bounded queue; profile encoding, queue writes and delivery separately | Encoding is once per publish, as stated. The per-subscriber cost was the wait, not the payload: 272 B per delivered event, removed by L1 (section 6) |

### Baseline and handoff

The review's stock `--render-probe` baseline reproduced exactly, and here is the same table after the 11 kept patches:

| Stock workload | Allocated B/render, main (review) | main (this research) | 11 patches |
|---|---:|---:|---:|
| JSON visit, 20 mixed props | 1,792 | 1,792 | **856** |
| Typed page object | 1,608 | 1,608 | **832** |
| Partial reload, 2 of 20 | 624 | 624 | 600 |
| HTML page with Vite tags, 20 mixed props | 1,856 | 1,856 | **920** |

The review's implementation handoff and test handoff stand as written: item 1 as one change and item 2 as a separate one, with each reproducer in the existing benchmark or test project; every fixture run on unchanged `main` first, A/A noise established, then baseline/candidate/candidate/baseline, with status, headers and complete response bytes verified before performance is compared. This research followed that protocol for allocations, instructions and output hashes. It did **not** meet these parts of it: fixed-rate p95/p99 at the same offered rate, idle/peak/settled RSS under a quiet host, CPU affinity for every run, and probes on the net11.0 target. The reproducers are in [`plan/reproducer/`](../benchmarks/perf-research/plan/reproducer/) as a probe for `tests/Inertia.Net.Benchmarks` that runs on both revisions.

The review's verification commands are unchanged:

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror
dotnet test --solution Inertia.Net.slnx -c Release --no-build
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --check
bash eng/hosting-probe.sh artifacts/hosting-perf-review.md \
  --suite hosting --builds jit --warmup 8 --seconds 12 --repeat 5 --rates 1000,4000
bash eng/aot-smoke.sh
```

## 8. Server-side rendering and the embedded QuickJS renderer

Full detail, tables and the harness: [`performance-and-embedded-ssr-research-2026-12-04.md`](performance-and-embedded-ssr-research-2026-12-04.md) and [`benchmarks/ssr-engines/`](../benchmarks/ssr-engines/RUNBOOK.md).

**Decision already taken (4 December 2026):** QuickJS will be added as an opt-in SSR renderer. The Node/Bun sidecar stays the default. The new renderer's docs will carry the render-cache guidance.

| React, 25-row page | CPU per render | Renders/s |
|---|---:|---:|
| Node, no HTTP (floor) | 0.40 ms | |
| Node sidecar, 1 instance (today's default) | 1.30 ms | 1,344 |
| Node sidecar, 4 instances | 0.99 ms | 4,537 |
| Bun sidecar, 1 instance | 1.56 ms | |
| QuickJS, reused context, 8 workers | 8.4 ms | 754 |
| quickjs-ng, reused context | 12.1 ms | |
| Jint | 69 ms | |

- SSR is where the largest absolute cost is: a server-rendered first load costs 20 to 70 times a client-rendered one. `Instances` defaults to 1, which caps SSR at one core. Four instances gave 3.4× the throughput with no code change.
- QuickJS costs about 21× Node on React and about 2× the sidecar process on Vue (2.6 against 1.11 ms) and Svelte (1.2 against 0.56 ms). On Svelte, 8 QuickJS workers outran one Node sidecar (5,435 against 1,697 renders/s). It uses 59–107 MiB where four Node instances use about 534 MiB, and it starts in 231 ms against 312 ms.
- React on QuickJS needs a render-cache hit ratio of about 88% to match an uncached Node sidecar. That is reachable for public pages and not for per-user pages, because the key is the whole page JSON.
- Two gaps in `main` limit the cache: it is off by default, and a miss waits for the render. "Render behind" (answer a miss with the client-rendered page and render in the background) and a prewarm API are the two cheap additions; neither was built or measured.
- Bellard's QuickJS leaks 43 KB per render with Vue in a reused context; quickjs-ng does not. Embedded V8 (ClearScript) and Jint are not worth building.

## 9. Combined verification

All twelve source patches apply together on `main` at `3bbe479` without conflicts.

| Check | Result |
|---|---|
| `dotnet build Inertia.Net.slnx -c Release -warnaserror`, 12 patches | 0 warnings, 0 errors |
| `dotnet test --solution Inertia.Net.slnx -c Release --no-build`, 12 patches, no store services | 4,479 total, 4,330 passed, 149 skipped, 0 failed |
| Redis suite with a live Redis, 12 patches | 1 failed (the write-behind patch, section 5) |
| Postgres suite with a live PostgreSQL, 12 patches | 49 passed, 0 failed |
| Redis suite, 11 patches (write-behind removed) | 25 passed, 1 skipped (cluster), 0 failed on net10.0 |
| Full solution with live Redis and PostgreSQL, 11 patches | 4,479 total, 4,429 passed, 50 skipped, 0 failed |
| Response hashes, 20 hot-path scenarios, main against patched | identical |
| Native AOT smoke (`eng/aot-smoke.sh`) | Passed on the 11-patch build, no trim or AOT warnings (net10.0, linux-x64) |

The 11-patch set is saved as one diff: [`verify/combined-11-kept.patch`](../benchmarks/perf-research/verify/combined-11-kept.patch). It includes 12 new test cases (six tests on each of the two target frameworks) from the review's items. MongoDB tests and the Redis Cluster test were skipped (no service).

## 10. Not measured, and limits

- **Throughput and latency on a quiet host.** Nothing here is a requests-per-second or p99 claim except the SSR engine tables, which carry their own noise caveat.
- **net11.0.** Tests ran on both targets; every probe ran on net10.0 only.
- **Wide pages with many shared props** under the combined patch set (section 4).
- **Redis Cluster** for `MGET`; Redis server CPU and network bytes.
- **SignalR fan-out** and SSE over real sockets.
- **Startup wall time and time to first byte.** CPU time and memory were measured; wall time was too noisy.
- **MongoDB** paging and the EF pager on a real database server.
- **DevTools recording**: where the other 93% of its cost goes.
- **Windows and macOS.** Everything ran on Linux x64.
- The props probe source and the written notes of the hot-path and props runs were lost in a machine restart. Their patches and raw outputs survived, and the headline rows were re-measured from the patches; the lost rows are named in section 4.

Negative results, so nobody repeats them: the one-pass `Vary` mask (shapes do not occur); the page-buffer variant with an extra field (+8 B per render); clamping the page-buffer hint (worse on alternating pages, from the review); ReadyToRun for memory (none saved); a faster non-cryptographic hash for the SSR key (unsafe for a shared cache); 103 Early Hints (ASP.NET Core 10 and 11 expose no API); the wrappers (they add nothing to find).

## 11. Suggested order of work

1. **Ship as small separate changes, each with its test:** plan item 1 (Vite key), the cookie pre-check (B), metadata reuse (A), the SSE loop (L1), plan item 4 and the `Vary` closure. These are small, verified and behavior-neutral.
2. **Plan item 2 (page buffer)** after one quiet-host re-run of the all-small CPU row.
3. **The cache-miss store wait:** build option 2 from section 5 (await the page's stores together), then measure against the write-behind numbers here.
4. **T3b (partial reloads)** with a cut-over so `only` lists of many keys keep today's path.
5. **T1 lazy key ring**, with a release note: the first flash or error after startup pays the key-ring load.
6. **Document today's SSR levers:** `Instances`, the render cache, `StaleFor`. Then render-behind and prewarm, then the opt-in QuickJS package.
7. **Conditional:** T1/T6 props patches after re-running the two unverified rows; T5 and T2 for apps that have those workloads; Redis `MGET` after a Cluster test; the memory-store trial after a quiet-host run; plan item 6 only together with a profile of the rest of DevTools recording.

## 12. Reproduce

Each area's folder holds its probe source, scripts, raw output and patches:

| Area | Folder | Probe entry points (in `tests/Inertia.Net.Benchmarks`) |
|---|---|---|
| Request hot path | [`hot/`](../benchmarks/perf-research/hot/) | `--hot-check`, `--hot-instr <scenario> <n>`, `--hot-loop`, `--hot-types` |
| Props | [`props/`](../benchmarks/perf-research/props/) | Patches and raw output only (probe source lost) |
| Caching and stores | [`cache/`](../benchmarks/perf-research/cache/) | `--perf-cache hit|sha|scale1|stampede|memory`, `--perf-store redis|pg <conn> page`, `--perf-state <case> <n>` |
| Startup, live, wrappers | [`start/`](../benchmarks/perf-research/start/) | `probes/StartupProbe`, `probes/LiveProbe`, `probes/WrapperProbe` |
| Six-item review | [`plan/`](../benchmarks/perf-research/plan/) | `--perf-review vite|page|pagebytes|kestrel|vary|vary-shapes|broadcast|devtools` |
| Combined re-measurement | [`verify/`](../benchmarks/perf-research/verify/) | Outputs of the runs in sections 2, 5 and 7 |

To rebuild the combined check: create a worktree of `3bbe479`, apply `verify/combined-11-kept.patch`, copy `hot/HotProbe.cs`, `plan/reproducer/PerfReviewProbe.cs` and `cache/probes/Perf*Probe.cs` into `tests/Inertia.Net.Benchmarks`, add the three dispatch lines from each area's wiring patch to `Program.cs`, and build. Run the same probes from an unpatched worktree for the baseline. For the store rows, start Redis and PostgreSQL and set `REDIS_URL` and `POSTGRES_URL`.
