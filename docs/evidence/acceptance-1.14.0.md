# Inertia.Net 1.14.0 acceptance audit

The consolidated roadmap has 49 IDs. This records the engineering criteria, including the eight scheduler proofs, without assuming which seven preceded the remaining 42. The criteria are transcribed from the working plan; the links point to the [merged tree](https://github.com/adzamkomladev/Inertia.Net/tree/5c4291f5d8912bf0edff6a292237aad67b365e04), not a working branch. Each primary source and regression or build anchor was also checked at [implementation](https://github.com/adzamkomladev/Inertia.Net/commit/d979f26) and [release](https://github.com/adzamkomladev/Inertia.Net/commit/f325a9316d2fd0ac3faed26c4f81a73aea683017). Links identify representative checks, not a coverage percentage.

**Disposition:** 47 implementation or build items (including experimental W4), one test-only ownership prototype (K4) and one explicit decision to preserve behavior (K8). These are not 49 production features.

| Area | IDs | Count | Outcome |
|---|---|---:|---|
| Correctness | C1–C5 | 5 | Implemented |
| Diagnostics | D1–D3 | 3 | Implemented |
| SPA and developer experience | P1–P10 | 10 | Implemented |
| Cache ownership and capacity | K1–K8 | 8 | Six implemented, K4 prototype only, K8 retain existing behavior |
| Invalidation | I1–I4 | 4 | Implemented |
| Automatic SSR refresh | R1–R8 | 8 | Implemented |
| Renderer workers | W1–W4 | 4 | Three implemented, W4 experimental and opt-in |
| Output caching and renewal | O1–O4 | 4 | Implemented |
| Live delivery and supply chain | L1–L3 | 3 | Implemented |

**Verification:** [release PR](https://github.com/adzamkomladev/Inertia.Net/pull/128) · [post-follow-up CI](https://github.com/adzamkomladev/Inertia.Net/actions/runs/50291687961) · [CodeQL](https://github.com/adzamkomladev/Inertia.Net/actions/runs/50291687950). Hosted jobs use different store configurations; a green workflow does not imply every test ran in every job.

The focused K4/K8 run at `5c4291f` passed 167 cases on each of .NET 10 and 11 (334 total, zero failed or skipped). This includes the surrounding suites, not 334 distinct requirements.

```sh
dotnet build tests/Inertia.Net.Tests -c Release -warnaserror
dotnet test --project tests/Inertia.Net.Tests -c Release --no-build -- \
  --filter-class '*CacheThroughputTests' --filter-class '*SsrCacheTests' \
  --filter-class '*PooledBufferWriterTests' --filter-class '*LiveBackplaneTests' \
  --filter-class '*SsrGatewayTests'
```

After adding the final-writer regression in [0fa7cc8](https://github.com/adzamkomladev/Inertia.Net/commit/0fa7cc8adbca974a1f568df50936b02fd05ce0c5), the Release solution build with warnings as errors passed. The new test passed independently on both runtimes. The full local solution run had 5,414 passes, zero failures and 327 skips: QuickJS 114, Redis 86, PostgreSQL 69, MongoDB 48, core 6 and EF 4. The separate [real-store partition checks](prewarm-partition.md) ran with the services configured.

**Limits:** K6 measures aggregate managed contention rather than exclusive lock hold time. R5 accepted 100 foreground arrivals/s, not 600. W4's five-second growth windows are observations; use the separate fixed-offer sweeps for load comparisons. The browser prefetch result assumes a correct prediction.

### C1 · Temporary output

Distinguish an intentional SPA from a render-behind shell, a transient fallback and an internal warmup. Bypass output lookup **and** storage for internal visits; veto temporary and stale responses before a complete HTTP entry can be committed. Respect ASP.NET Core's first-write header snapshot. Test a cold anonymous visit, a second visit while rendering, a confirmed inner write, then an HTML hit without manually evicting output. Cover failed renders, ordinary SPA/JSON, `Required`, stale props and a previously cached complete output.

[InertiaOutputCachePolicy.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaOutputCachePolicy.cs#L193) · [Only complete public renders are stored](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrOutputCacheTests.cs#L18)

### C2 · Nested cached prop

In `PropsWriter` resolve inclusion and wrapper metadata first; route the returned `Defer(...).Cache(...)` through the same cached writer as a direct deferred prop. Never cache the outer wrapper. Three matching visits must run one successful loader. Cover omitted initial data, rescue, once, scroll, parallel loads, failed fill, stale refresh, tag removal and concurrent callers.

[PropsWriter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PropsWriter.cs#L879) · [Only the included inner value is cached](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedCachedPropsTests.cs#L12) · [A failed inner fill can be retried](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedCachedPropsTests.cs#L55) · [Nested scroll hits keep paging metadata](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedCachedPropsTests.cs#L86) · [Concurrent parallel wrappers share the inner fill](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedCachedPropsTests.cs#L103) · [A stale hit refreshes only the inner loader after completion](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedCachedPropsTests.cs#L134)

### C3 · Tag identity

Verify canonical tag identity before local admission. A read without `tenant:7` must not keep a locally visible value after that tag is removed. Test opposite ordering, duplicates, replacement, batch, legacy data, two instances and lost backplane messages. If identity cannot be verified, skip the local copy. Version any format change and plan mixed-reader rollout.

[InertiaLocalCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaLocalCache.cs#L88) · [Reading without the writers tag cannot outlive its removal](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/InertiaLocalCacheTests.cs#L66) · [Batch admission checks the stored tag set even when duplicate readers agree](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CachedPropsTests.cs#L1470)

### C4 · Narrow clears

Clear only local entries of the affected kind on the caller and peers. With a warm prop and render, clearing either must leave the other a zero-store-read hit. Keep a conservative full flush on a backplane gap. After release benchmark scans vs per-kind indexes at high occupancy.

[InertiaLocalCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaLocalCache.cs#L158) · [Clearing one kind preserves the other locally and on peers](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/InertiaLocalCacheTests.cs#L211)

The local scan removes only the exact entry it observed. A replacement during the scan must survive. A [backplane gap](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/InertiaLocalCacheTests.cs#L170) is different: the subscriber cannot determine which mutations it missed and clears both kinds.

The [direct local-tier comparison](../../benchmarks/clear-matched/local/README.md) covered 46,448 cycles in 12 fresh processes. With 4,096 props among 100,000 entries, a per-kind index cut median clear time from 8.69 to 0.84 ms. With 100,000 props it raised clear time from 42.38 to 49.54 ms and refill-plus-clear from 118.66 to 165.78 ms. The prototype uses extra memory and assumes implied tags only. It is not a drop-in replacement for the shipping scan.

The [memory store](../../benchmarks/clear-matched/README.md) is a separate layer. Its indexed path also helped sparse clears (13.35 to 1.43 ms), but increased median refill time from 0.78 to 7.23 ms. When every entry matched, median clear time rose from 50.67 to 106.35 ms.

### C5 · Partial store failure

Preserve still-fresh local slots after an unrelated remote batch fails. Recheck generation and time after awaiting; only failed slots become errors/misses. A local `42` stays `42`, its loader returning `71` runs zero times. Test duplicates, out-of-order results, cancellation, expiry, replacement and the throwing explicit `IInertiaCache` API.

[InertiaCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaCache.cs#L543) · [A mixed batch rechecks local slots when the store fails](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CachedPropsTests.cs#L1631) · [A failed remote read preserves duplicate local hits without running their loader](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CachedPropsTests.cs#L1593)

### D1 · Development inspection

The recorder tracks UTF-8 bytes, inclusion or skip reason, loader executions, durations and cache outcomes for up to 512 paths of 256 characters. The work report needs neither extra getter calls nor a retained page body.

[DevToolsWork.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/DevToolsWork.cs#L10) · [Wide skipped input has bounded paths and records](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DevToolsRecorderTests.cs#L107) · [Poll and live refresh explain filtered work even without a body](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DevToolsRecorderTests.cs#L15) · [Cached loader and initial skips are measured without private cache identity](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DevToolsRecorderTests.cs#L52) · [Each loader records its duration](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DevToolsRecorderTests.cs#L154)

### D2 · Work counters

Store attempts, admission, transfer, eviction, waiter, retry, queue, worker and fallback instruments use bounded labels. The disabled instrument test measures zero allocations.

[InertiaMetrics.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaMetrics.cs#L100) · [Disabled work instruments do not allocate](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/WorkMetricsTests.cs#L179) · [Queue lag and active workers follow the clock and balance on failure](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/WorkMetricsTests.cs#L11) · [Prop measurements work without devtools and omit names](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/WorkMetricsTests.cs#L40) · [Store admission rejection retention and joins have only bounded dimensions](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/WorkMetricsTests.cs#L130)

### D3 · Budgets

`MeasureVisitAsync` counts initial and deferred JSON, repeated props and optional query/loader totals. `PageJsonAtMost` and `PropJsonAtMost` check the combined visit. Development warnings have independent full and partial thresholds.

[InertiaVisitReport.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Testing/InertiaVisitReport.cs#L14) · [Moving data to deferred groups cannot hide a total payload regression](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Testing.Tests/NewAssertionTests.cs#L9) · [Poll and live refresh explain filtered work even without a body](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DevToolsRecorderTests.cs#L15)

### P1 · Lazy starter

The non-live starter uses `Prop(todos.All)` with typed metadata and generated `todos?: Todo[]`. Browser test passed on React, Vue and Svelte. List calls were **1/0/1** on initial/stats-only/list-only visits on both runtimes. P10 covers the live sample scroll loaders.

[Program.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Templates/content/common/Program.cs#L170) · [Deferred stats skip the list loader](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/e2e/template/todos.spec.ts#L3) · [spa-matched](../../benchmarks/spa-matched/README.md)

### P2 · Eager-read analyzer

`INERTIA008` suggests cancellation-aware loaders for direct EF `ToListAsync` and `ToArrayAsync` reads beside reloadable siblings. No automatic movement across authorization, side effects, transactions or scoped lifetimes. Analyzer coverage.

[LoaderAnalyzer.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Analyzers/LoaderAnalyzer.cs#L98) · [Only direct eager EF reads beside reloadable props suggest a loader](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/AnalyzerTests.cs#L327)

### P3 · Typed reloads

`TypeScript.ReloadPaths` generates `ReloadPath<'Todos/Index'>` from `InertiaPages` and known shared JSON names for `only`, `except`, `reset`. Three levels, atomic arrays and an explicit `DynamicReloadPath` escape. Contract tests; positive and misspelled paths compiled against all three clients.

[InertiaTypeScript.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaTypeScript.cs#L341) · [Reload paths compile against the sample router](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/InertiaTypeScriptTests.cs#L34)

### P4 · Partial planner

`InertiaPageWriter.BuildProps` reserves for selected/shared keys on narrow requests, then grows. The 1,024-entry retention ceiling remains. Page writer tests cover 1,000/1,024/2,048 **keys**, shared overrides, `Always`, dotted keys and wide selections. After release compare the previous ~32,888/65,656 B cliffs at 1,024/2,048 with a warm small-page control.

[InertiaPageWriter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaPageWriter.cs#L713) · [Narrow reload of a large page keeps overrides and extra entries](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/PageWriterTests.cs#L57) · [spa-matched](../../benchmarks/spa-matched/README.md)

### P5 · Nested selectors

The planner and writer use sorted spans for sustained wide selection, with a linear path for small lists. Grouped-reference checks cover both selectors, 50 of 1,000 children and 5–20 prop controls.

[PropsWriter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PropsWriter.cs#L1703) · [Sorted paths and short scans emit identical values and metadata](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/NestedSelectorTests.cs#L97) · [spa-matched](../../benchmarks/spa-matched/README.md)

### P6 · Large text

`SegmentLargeStrings` is opt-in. Parity tests cover 256/350/512 KiB and 1 MiB, the pool ceiling, split surrogates, escapes, custom converters/encoders, compact mode and concurrent slow writes. Compare CPU, allocation and retained buffers after release before considering a default change.

[PropsWriter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PropsWriter.cs#L1147) · [Segments and page strings match one contiguous write](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/LargeTextWriterTests.cs#L17) · [http-retention](../../benchmarks/http-retention/README.md)

### P7 · Current-screen preload

`PreloadPageImports` traverses static JS imports only, with bounded traversal and deduplication against existing hints. Vite tests and cold/warm Chromium checks on all three starters.

[ViteAssets.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/ViteAssets.cs#L232) · [Page import walk is bounded even on a deep chain and skips unsplit builds](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ViteAssetsTests.cs#L226) · [browser-matched](../../benchmarks/browser-matched/README.md)

### P8 · Next-screen prefetch

`PrefetchEntriesForPage` and `PrefetchMaxFiles` limit speculative downloads alongside existing concurrency. Prefetch tests and browser checks with and without data saver. Measure request count, compressed bytes, first paint and subsequent navigation after release.

[ViteAssets.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/ViteAssets.cs#L239) · [Prefetch budget counts styles but not current page preloads](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CspAndPrefetchTests.cs#L185) · [browser-matched/prefetch](../../benchmarks/browser-matched/prefetch/README.md)

### P9 · Precognition

`InertiaPrecognition.ShouldValidate` resolves aliases, nested indexes and declared cross-field dependencies. Authorization, full submits and undeclared cross-field checks remain complete. Pipeline tests.

[InertiaPrecognition.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaPrecognition.cs#L39) · [Selection resolves aliases indices and dependencies only on marked endpoints](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/PrecognitionTests.cs#L216)

### P10 · Feeds

Compiled EF cursor paging supports mixed directions, next/previous, tenant parameters and cancellation. EF tests and PostgreSQL coverage. Live sample lists now load lazily. Repeat provider comparisons and query plan analysis after release.

[CompiledCursorPager.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.EntityFrameworkCore/CompiledCursorPager.cs#L66) · [Compiled cursor matches mixed order across ties directions and filters](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.EntityFrameworkCore.Tests/PaginationTests.cs#L42) · [Composite pages seek to a deep boundary with a tenant filter](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.EntityFrameworkCore.Tests/PostgresCursorTests.cs#L14) · [cursor-matched](../../benchmarks/cursor-matched/README.md)

### K1 · Scoped recipes and lazy keys

`InertiaPropCache` shares key, tags, TTL, stale window, entry limit and local policy across reads and mutations. `ScopedKey` preserves component boundaries. An included prop resolves its factory once before planning.

[InertiaPropCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaPropCache.cs#L20) · [Recipes evaluate only after selection and reuse set and remove identity](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L33)

### K2 · Share overlapping reads

`SharePendingCacheReads` tracks at most 1,024 joinable slots per store, splits overlapping batches and cancels abandoned operations. Synchronous private memory reads bypass it.

[PendingCacheReads.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PendingCacheReads.cs#L49) · [Singles and overlapping batches share only pending slots and cancel individually](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L99) · [cache-controls](../../benchmarks/cache-controls/README.md)

### K3 · Producer failure

The 64-caller probes motivated `Props.ShareCacheRecovery` and `Ssr.Cache.ShareRecovery`. One replacement per claim uses jittered backoff and the original deadline. Independent retries remain the default.

[CacheRecovery.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/CacheRecovery.cs#L17) · [A failed producer elects one replacement and bounds rescued retries](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L174) · [Shared ssr recovery preserves mode and waiter cancellation](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L389) · [cache-controls](../../benchmarks/cache-controls/README.md)

### K4 · Leased large reads — prototype only

Concurrent writes, cancellation, pool return and clearing are tested. Hold transport integration until serial, concurrent, local-copy and idle-heap comparisons are available.

[DecodedCacheLease.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/DecodedCacheLease.cs#L25) · [Leased decode clears after the last async writer even if another is cancelled](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L339)

**Scope:** the consolidated criterion explicitly says “prototype only.” The earlier cache proposal also asks for a real Redis comparison and a local-copy control. A completed reply is decoded before borrowing begins. The last writer clears the entire rental, including on cancellation; a longer-lived consumer takes a copy. No shipping transport references this class.

The [additional fault-path test](../../tests/Inertia.Net.Tests/CacheThroughputTests.cs#L339) closes the response while the last asynchronous writer still has a borrow. Disposal must reject new borrows immediately but defer clearing and returning the array until that writer exits, even on an I/O failure.

The [completed-reply comparison](../../benchmarks/lease-matched/README.md) validated 1,821,641 writes across 18 trials. At 16 workers borrowing reduced median allocation from 137,437 to 11,260 B/write, but idle live large-object heap grew from 0.56 to 3.68 MiB. Taking an owned copy cost 137,552 B/write. The serial ordinary allocation summary excludes one impossible reading. This tests taking a local copy on each GET, not a local hit rate. The higher retention and the need to copy escaping values support keeping the prototype out of the shipping transport.

### K5 · Cached integer mode

`ReuseCachedIntegerJson` reuses a weak decision only for privately owned bytes with a matching writer, mode, depth and slice. The small-ID comparison is an isolated writer result. HTTP and retention measurements showed overlapping CPU and allocation ranges.

[CachedIntegers.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/CachedIntegers.cs#L22) · [Integer decisions match normal page writes and do not survive replacement](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L230) · [http-retention](../../benchmarks/http-retention/README.md)

### K6 · Cost-aware capacity

Private stores support opt-in entry caps and estimated key and index overhead. Expired entries and probationary entries are considered before normal compaction. Compare lock time, churn, hit rate per retained MiB and idle heap after release.

[MemoryInertiaCacheStore.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/MemoryInertiaCacheStore.cs#L30) · [Private capacity charges tag indexes and removes expired entries before live entries](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L200)

**Result:** the cost-aware arm retained less heap but spent more time waiting. The lower-contention hypothesis was not supported. The switch remains opt-in; this is not evidence for changing the default. · [capacity-matched](../../benchmarks/capacity-matched/README.md)

### K7 · Selective admission

`WithoutSsrCache()` bypasses one-offs. `AdmitOnRepeat` enables a bounded aging filter for matching requests. Fingerprints affect storage only. Joined demand, warmup, refresh and render-behind bypass the filter.

[RenderAdmission.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/RenderAdmission.cs#L14) · [Second touch only changes storage and admits joined demand](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/CacheThroughputTests.cs#L452) · [admission-matched](../../benchmarks/admission-matched/README.md)

### K8 · Hold decision

Retain full SHA-256 over mount and page identity. The exact-byte key shortcut had overlapping HTTP ranges and higher sampled peak memory. Keep the large-response pool cap, strict live-wire checks and current SSR parser.

[InertiaCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaCache.cs#L279) · [Ssr keys match known vectors on every thread](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrCacheTests.cs#L102) · [Original hashing and comparison costs](perf-2026-12-16/cache-writer.csv)

**Why hold:** the proposed shortcut retained page bytes for equality checks. In the [original exploratory runs](perf-2026-12-16/cache.csv) (`plus`, SSR, 1,000 rows, `props` vs `props-memo`), throughput ranges overlapped (2,036–3,600 vs 2,897–3,313 requests/s). Median sampled process peak RSS was 143.5 vs 168.0 MiB. These three-second windows do not establish a speedup or isolate the size of the retained page. The key hashes the mount and full page; revision-aware keys also bind the request. The following three guards match the pre-release baseline `b45d5b2` (whole files for the first two, parser section for the third):

- [1 MiB pool ceiling](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PooledBufferWriter.cs#L16) · [Exact unpooled allocation above the ceiling](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/PooledBufferWriterTests.cs#L48)
- [Strict live decoding](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/LiveBackplane.cs#L129) · [Invalid wire messages rejected](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/LiveBackplaneTests.cs#L402)
- [Existing embedded and JSON parsers](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrGateway.cs#L869) · [Malformed renders rejected](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrGatewayTests.cs#L659)

To repeat the baseline comparison in a checkout with both revisions, the two commands below should produce no diff:

```bash
git diff --exit-code b45d5b2 5c4291f -- src/Inertia.Net/{PooledBufferWriter,LiveBackplane}.cs
parser() {
  git show "$1:src/Inertia.Net/SsrGateway.cs" |
    sed -n '/internal static SsrRender? ParseEmbeddedRender/,/private SsrEndpoint\[\] DevEndpoints/p'
}
diff -u <(parser b45d5b2) <(parser 5c4291f)
```

### I1 · Identity and revision

`RenderRevision` isolates HTML and output. Two deployments with identical page JSON share a store without sharing renders. A rollback can still use the previous revision.

[InertiaCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaCache.cs#L279) · [A mixed rollout can restore each render revision without reusing another bundles html](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrCacheTests.cs#L117) · [A shared output store keeps deployments separate and supports rollback](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CacheDependencyTests.cs#L14)

### I2 · Generation fences

Pending reads, fills and refreshes separate on invalidation. Shared conditional writes reject outdated generations. Dependency output checks repair missed local notifications. Physical deletes and Redis scans remain; compare their cost after release.

[InertiaCache.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaCache.cs#L728) · [Peer invalidations and backplane gaps retire fill and refresh claims before reuse](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/InertiaLocalCacheTests.cs#L26)

The [Redis clear path](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Redis/RedisInertiaCacheStore.cs#L547) invalidates the fence before scanning primaries. It also removes explicit memberships in the cleared tag, even on entries of another kind. The [600-entry regression](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Redis.Tests/RedisCacheStoreTests.cs#L383) checks surviving keys and tag indexes across batches. The [mixed-version regression](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Redis.Tests/RedisCacheStoreTests.cs#L591) checks that a deletion by a 1.14.0 peer prevents an older fill from publishing.

With a dedicated loopback Redis instance, the two checks above and [two-instance prop invalidation](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Redis.Tests/RedisCacheStoreTests.cs#L407) passed on both .NET 10 and 11: **6 passed, 0 failed, 0 skipped**. This was a separate run from the solution totals above. To reproduce after the Release build, set `REDIS_URL` to a disposable standalone instance and run:

```sh
dotnet test --project tests/Inertia.Net.Redis.Tests -c Release --no-build -- \
  --filter-method '*Clearing_a_kind_removes_more_than_a_batch_with_their_tags_and_leaves_the_other_kind' \
  --filter-method '*Two_app_instances_share_cached_props_and_invalidation' \
  --filter-method '*Prop_fences_stay_safe_with_1_14_0_peers'
```

The [store trials](../../benchmarks/clear-matched/summary.csv) covered 17,066 cycles across 24 processes, including Redis and the memory store. With 4,096 props, the median Redis kind clear took 31.58 ms in an otherwise empty database and 187.50 ms with 95,904 unrelated keys. Scanning 100,000 unrelated keys without any matching props still took 152.05 ms and 98 `SCAN` calls. Even this no-match control issues one `UNLINK` for the fence.

With the same 4,096 props and 95,904 unrelated keys, maintaining an explicit Redis tag index reduced median clear time to 50.73 ms but raised median refill time from 58.56 to 111.25 ms. The indexed control removes tagged entries, not an entire kind. This is a cost comparison, not a proposal to drop generation fencing or change clear semantics.

### I3 · Optional store contract

`IInertiaCoordinatedCacheStore` adds observed deadlines and versions, conditional writes, acknowledgments and leases. Private memory warms independently. Requiring distributed scheduling without support fails startup.

[CacheCoordination.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/CacheCoordination.cs#L8) · [VerifyAsync](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/CacheCoordinationContract.cs#L50) · [Requiring distributed prewarm on private memory fails startup](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CacheDependencyTests.cs#L57)

### I4 · Dependency groups

`InvalidateAsync` advances the output generation around source invalidation, evicts tagged output and queues deduplicated paths. Failures are reported per step. Standalone SSR clears and output eviction remain independent.

[CacheDependencies.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/CacheDependencies.cs#L15) · [A failed source expiration reports the retryable step and skips warming](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CacheDependencyTests.cs#L145) · [A late output response cannot repopulate the group after a commit](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CacheDependencyTests.cs#L71)

### R1 · Refresh ahead or at expiry

One host scheduler, earliest-deadline wake-up, bounded record per configured mount/origin/exact path and query. Use `TimeProvider`, actual confirmed freshness, per-response overrides and existing hits from peers. Zero lead means at expiry. Two renewals with zero visitor traffic, a pre-existing shared hit and a short override. Manual and arbitrary visitor URLs never grow the schedule. No per-path timer, page body, HTML or `HttpContext` retention.

[SsrPrewarmScheduler.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmScheduler.cs#L46) · [A shared hit sets the real deadline and zero lead ignores jitter](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L51) · [Renews unchanged then changed pages without traffic using actual override and origin](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L22)

### R2 · Rewarm after a successful clear

Fence the previous generation and enqueue one immediate pass asynchronously, independently of recurring mode. Race a clear with an in-flight render; coalesce repeated clears. Failed clear does not report success or schedule a successful-clear pass. Never revive cleared HTML.

[SsrPrewarmScheduler.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmScheduler.cs#L99) · [Failed clear does nothing and two successful clears during render get one new pass](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L72)

### R3 · Execute the endpoint again

Fresh anonymous scope and in-process GET using configured public origin, correct mount and query. An internal feature bypasses output caching; no public header grants refresh authority. Re-evaluate shares and normal prop-cache rules. Force a due render even for unchanged fresh JSON after rechecking the claim. Changed props get a new key. Unchanged bytes still renew. Verify proxy origin, redirect, cookies, disabled caching and no cross-tenant reuse. A manual fresh hit alone must not extend TTL.

[SsrPrewarm.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarm.cs#L141) · [Renews unchanged then changed pages without traffic using actual override and origin](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L22) · [Same path on two mounts uses their own origins and one host limit](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L218)

### R4 · Retain matching stale content and recover

Replace only on confirmed storage. Exponential backoff with jitter, cap and independent target state. Never extend the original hard deadline on failure. Inject endpoint/renderer timeout, refused store, eviction and outage. Old content remains usable only for its original identity and deadline. Differentiate skipped paths from transient failures.

[SsrPrewarmScheduler.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmScheduler.cs#L238) · [Refusal outage and renderer failure preserve the old hard deadline then recover](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L100) · [A stale visitor uses the previous render during renewal and a renderer timeout does not replace it](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L135) · [An endpoint ignoring cancellation releases its scheduler slot at the deadline](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L186)

### R5 · Bound concurrency and memory

One host limit across mounts, default proposal two. Coalesce by target, respect renderer slots, existing pending-byte/queue limits and cancellation. Prioritize visitors, avoid indefinite refresh starvation. Make hundreds of paths due together; measure foreground p95/p99, queue lag, dropped jobs, cancellation, shutdown and memory after idle. One worker cannot preempt an active render.

[SsrPrewarmScheduler.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmScheduler.cs#L43) · [Hundreds of targets share a host limit and shutdown cancels active visits](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L241) · [Byte pressure drops the visit before renderer dispatch](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L156) · [Same path on two mounts uses their own origins and one host limit](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L218) · [renewal-matched](../../benchmarks/renewal-matched/README.md)

### R6 · Coordinate instances

Lease per namespace, revision, mount, origin and URL before endpoint work. Recheck after acquisition, publish the next deadline, permit takeover. Atomically verify lease token and clear generation at publication. Two hosts on Redis and PostgreSQL; stop an owner, let a peer take over, resume the old owner and reject its late write. Cover partition/reconnect and Redis Cluster. A lease without fencing is insufficient.

[DistributedPrewarm.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/DistributedPrewarm.cs#L48) · [VerifyAsync](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/PrewarmHostContract.cs#L12) · [VerifyPartitionAsync](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/CacheCoordinationContract.cs#L8)

[Partition and reconnect](prewarm-partition.md) extends the release contract: disconnect the owner, allow expiry and peer takeover, then reject stale publication, release and completion.

### R7 · Spread deadlines

Subtract lead and bounded random early jitter from the stored deadline. Clamp for very short lifetimes, disallow negative values and disable early jitter at zero lead. Seed timing tests. A 12:00 fill above is due 12:09:25–12:09:30, fresh to 12:10, usable stale to 12:15 on failure. A 12:09:29 confirmed replacement is fresh to 12:19:29. No tight loops.

[SsrPrewarmScheduler.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmScheduler.cs#L258) · [Seeded lead jitter and retries are bounded](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L274)

### R8 · Expose operations

Attempts, confirmed writes, fresh skips, disabled/redirected targets, failures, retries, contention, active count, duration and lag. Per-target diagnostics show last result and next attempt. Optional readiness distinguishes initial warmup from a later transient failure. Exercise every outcome. No URL/key labels. Verify no scheduler, timers, synthetic traffic or worker warmup for disabled SSR or unconfigured targets.

[SsrPrewarmDiagnostics.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrPrewarmDiagnostics.cs#L45) · [Skips are distinct and a timed out endpoint does not block other targets](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L201) · [Refusal outage and renderer failure preserve the old hard deadline then recover](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L100) · [A contended lease does not invoke the endpoint and a peer deadline reschedules it](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L167) · [No scheduler for disabled or empty configuration](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/SsrAutoPrewarmTests.cs#L263)

### W1 · Target real workers

`WorkerWarmupPath` captures anonymous page JSON once per batch, bypasses HTML caching and targets new isolates or managed instances directly. External load balancers cannot guarantee targeting.

[SsrWorkerWarmup.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrWorkerWarmup.cs#L31) · [Worker warmup targets each instance independently of html warming](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrNodeProcessTests.cs#L178) · [ssr-memory-results/mixed-hit.md](../../benchmarks/ssr-memory-results/mixed-hit.md)

### W2 · Track worker generations

Startup, replacement, reload and scale-out use bounded warmup. Success applies only to the targeted generation. Compare cold visits and bursts with worker and HTML warming independently after release.

[QuickJsEngine.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Ssr.QuickJs/QuickJsEngine.cs#L298) · [Every generation renders once on its own thread with one page per batch](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Ssr.QuickJs.Tests/QuickJsEngineTests.cs#L54) · [ssr-memory-results/mixed-hit.md](../../benchmarks/ssr-memory-results/mixed-hit.md)

### W3 · Fair queue

FIFO within each class, with a background turn after eight foreground grants. Rebuilding workers withdraw their slots. Metrics distinguish worker state, work class, replacement and duration.

[SsrWorkerLimiter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrWorkerLimiter.cs#L129) · [One slot prioritizes visitors but guarantees a refresh turn](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrWorkerTests.cs#L75) · [Rebuilding isolate withdraws its slot before handoff](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrWorkerTests.cs#L103) · [Cancelled waiters leave immediately and shutdown releases the queue](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrWorkerTests.cs#L118) · [ssr-memory-results/worker-sweep.md](../../benchmarks/ssr-memory-results/worker-sweep.md)

### W4 · Adaptive embedded pools — experimental

`ExperimentalAdaptivePool` bounds growth by sustained pressure, CPU and memory headroom, `MaxWorkers` and `MaxActive`. Idle workers above the minimum drain before retirement. Compare throughput, scale oscillation and idle memory at equal offered load after release.

[SsrAdaptivePool.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/SsrAdaptivePool.cs#L72) · [Sustained pressure grows only to max active and retirement drains before cooldown](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrWorkerTests.cs#L37) · [Growth requires both cpu and memory headroom](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/SsrWorkerTests.cs#L134) · [ssr-memory-results/worker-sweep.md](../../benchmarks/ssr-memory-results/worker-sweep.md) · [ssr-memory-results/adaptive.md](../../benchmarks/ssr-memory-results/adaptive.md)

### O1 · Public compressed variants

`CacheCompressedInertiaOutput` negotiates identity, gzip, Brotli and supported .NET 11 encodings with the ASP.NET Core provider. Tests check `Vary`, wildcard, quality, provider order, HTTPS, MIME exclusions, ranges, HEAD, ETags, 304s and decoded bytes. Compare CPU and memory after release.

[InertiaOutputCachePolicy.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaOutputCachePolicy.cs#L50) · [Negotiated variants share only matching public bytes](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CompressedOutputCacheTests.cs#L140) · [Compression rules and wrong order never replay encoded bytes as identity](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CompressedOutputCacheTests.cs#L276) · [http-retention](../../benchmarks/http-retention/README.md)

### O2 · Privacy and identity

Exact URL, mount, host, version, partial, once, purpose and application variation govern reuse. Cookies, authenticated identities, private state, nonces, encrypted history, stale responses and temporary shells bypass storage.

[InertiaOutputCachePolicy.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/InertiaOutputCachePolicy.cs#L157) · [Private responses and unkeyed application variants are never stored](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/CompressedOutputCacheTests.cs#L70)

### O3 · Active prop refresh

`RefreshAhead` queues work only for included near-expiry hits with stable jitter, bounded claims, fair dispatch, fresh scopes, backoff, cancellation and hard-expiry checks.

[PropsWriter.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PropsWriter.cs#L997) · [Only included active hits claim one refresh in a fresh scope](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L41) · [Hard expiry before completion discards the queued refresh](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L112) · [One response cannot hold unbounded claims](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L250) · [A saturated kind shares admission and workers](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L270)

### O4 · Conditional refresh

`RefreshIfChanged` checks the authoritative revision. Unchanged values renew without reserialization; replacements verify the new revision before publication and dependent invalidation. Missing, invalid and timed-out revisions leave freshness unchanged.

[PropRefresh.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net/PropRefresh.cs#L91) · [Unchanged renews without loading or serializing and changed evicts only dependents](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L125) · [Failed confirmation backs off without extending expiration](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L166) · [Confirmation cannot renew a concurrent replacement](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L187) · [Host cancellation during validation leaves the original deadline](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.Tests/ActivePropRefreshTests.cs#L203)

### L1 · SSE replay

The 1,000-event, 256-byte replay fixture now asserts five flushes: handshake, three full batches and one partial batch. These are writer flushes, not network packets.

[InertiaLiveSseExtensions.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Live.Sse/InertiaLiveSseExtensions.cs#L178) · [Replay alone flushes the handshake full batches and a final partial batch before waiting](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L761) · [endurance](../../benchmarks/endurance/README.md)

### L2 · Bounds and reauthorization

`MaxQueuedBytes` complements `MaxQueuedEvents` independently of the replay buffer. Sign-out, lifetime reconnect, replay gaps, slow readers and cross-instance delivery have regression coverage. Anonymous-stream rate-limit guidance follows release.

[SseLiveConnections.cs](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/src/Inertia.Net.Live.Sse/SseLiveConnections.cs#L409) · [The byte limit is per reader and draining releases capacity](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L209) · [A connection that falls behind is closed so its client reconnects](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L145) · [A stream that reconnects with its last event id gets what it missed on its channels](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L238) · [A channel granted later cannot replay its earlier events with an older id](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L460) · [A stream past its lifetime ends with a retry and the reconnect is authorized again](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/tests/Inertia.Net.IntegrationTests/LiveSseTests.cs#L639) · [Public stream limits](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/docs/Inertia.Net.Docs/content/docs/live-props.mdx#L560) · [endurance](../../benchmarks/endurance/README.md)

### L3 · Supply chain

QuickJS build images are pinned by digest, the Windows Rust installer is checked by hash, NuGet sources are mapped and package validation uses 1.13.8. The hosted release passed clean consumption and provenance verification and published all 14 packages.

[quickjs-native.yml](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/.github/workflows/quickjs-native.yml#L22) · [Build clean package consumers](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/eng/test-packages.sh#L17)

[Rust installer digest](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/.github/workflows/v8-native.yml#L80) · [Source mapping](https://github.com/adzamkomladev/Inertia.Net/blob/5c4291f5d8912bf0edff6a292237aad67b365e04/NuGet.Config#L7) · [Release baseline](https://github.com/adzamkomladev/Inertia.Net/blob/f325a9316d2fd0ac3faed26c4f81a73aea683017/src/Directory.Build.props#L21) · [Release workflow](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49915390474). The package baseline subsequently advanced to 1.14.0 for the next release.
