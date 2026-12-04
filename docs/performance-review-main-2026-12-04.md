# Performance review: Inertia.Net 1.11.0

**Decision:** Implement the Vite cache-key fix first. Trial the page-buffer change second, with mixed-size traffic and GC measurements as a release gate. Both improve features already on `main`; neither needs a new option or a protocol change.

Reviewed 4 December 2026 against [`main` at `3bbe479`](https://github.com/adzamkomladev/Inertia.Net/tree/3bbe479350e6eb79ae02dc81117009f273b7ac80), the same commit as remote `main` at review time. Measurements below use the committed adapter, not local hosting-probe experiments. No deployment traffic mix was available, so priorities identify **which deployments benefit**, rather than predicting an average speedup for every application.

| Priority | Workload | Evidence on this revision | Decision |
|---|---|---|---|
| 1. Vite asset tags | Many request base paths, same CDN, same manifest | At the 301st path: 3,840 → 0 B per call; about 4–7 → 0.23–0.28 µs of process CPU | Small, isolated change. Implement first. |
| 2. Page buffers | Full visits to the **same component** sometimes return megabytes and sometimes very little | After one 2.10 MB page, three 105-byte pages allocated 5.48 MB in total. A trial reduced that to 120 B. | Largest memory opportunity found. Validate steady-large CPU and small-page overhead before merging. |
| 3. Response headers | Pages whose response already has `Vary` when rendered | Measured repeated scans/allocations in the header helper; no HTTP-level gain established | Benchmark a one-pass merge if this path is frequent. |
| 4. Live broadcasts | Apps resolving props through `BroadcastPropsAsync` | Direct parsing saved 72 B on small and medium DOM fixtures. Timings did not support a speed claim. | Low-cost cleanup; lower priority than either measured hot path. |
| 5. Redis prop reads | Dashboards reading many distinct cached props | PostgreSQL uses a bulk contract; Redis pipelines individual reads. Relative cost on Redis unmeasured. | Compare on the real server before writing a store implementation. |
| 6. DevTools detail recording | Developers recording large pages | Source shows a full-page clone and further prop clones for redaction | Profile recording specifically. No expected benefit with recording off. |

## 1. Reuse CDN-backed Vite tags across request paths

[`ViteAssets.RenderTagsUtf8`](../src/Inertia.Net/ViteAssets.cs) looks up `(entries, pathBase, pageModule)` in the current manifest's tag cache. On a miss it builds HTML using `AssetBaseUrl` **or**, when that is null, `PathBase` and the build directory. With a fixed `AssetBaseUrl`, changing `/tenant-a` to `/tenant-b` changes the key without changing the generated HTML. The cache admits 256 combinations and then stops admitting new ones. A later tenant can pay the miss cost on **every HTML visit**, even if it is now the busiest tenant. Ordinary JSON visits do not build these tags.

**Implementation:** When `AssetBaseUrl` is non-null, use an empty path-base component in the production tag key and skip `PathBase.ToUriComponent()`. Otherwise retain the current key. Keep the entries and resolved page module in the key; keep each manifest's own cache. Leave nonce substitution in `TagSet.With` **after** the lookup. Raising the 256-entry limit would buy fewer misses at the price of retaining more duplicate strings and byte arrays.

**Experiment.** One production manifest, one JS entry and its CSS, no nonce. Warm `/t0` through `/t319`, then repeatedly call `RenderTagsUtf8` for `/t300`. Fresh process per variant, main/trial/trial/main order; 50,000 warm calls and three blocks of 200,000 calls per configuration. CPU is process CPU time divided by calls; elapsed is wall time. These are measurements of **tag generation**, not the entire HTML response.

| Configuration at `/t300` | Allocated B/call, main → trial | Elapsed µs/call | CPU µs/call |
|---|---:|---:|---:|
| Fixed CDN (`https://cdn.example/build`) | 3,840 → **0** | 4.04–5.60 → **0.23–0.27** | 4.10–6.73 → **0.23–0.28** |
| No CDN; tags must include the tenant path | 3,184 → **3,184** | 3.81–4.58 → 3.65–5.03 | 3.89–4.67 → 3.64–5.11 |

SHA-256 of the entire tag output matched between builds in each configuration. The no-CDN control correctly produced different bytes from the CDN case. An application with one path and an already warm tag cache should not expect the table's gain. With a nonce, the final per-response bytes still need to be produced.

**Acceptance:** Extend [`ViteAssetsTests.cs`](../tests/Inertia.Net.Tests/ViteAssetsTests.cs). On the no-nonce path, verify different base paths reuse the same tag bytes with a fixed CDN, and retain distinct, correct URLs without one. Check different page modules, SRI/CSS, prefetch output, two distinct nonces and manifest reload in Development. Repeat the 320-path fixture; confirm an existing warm single-path hit does not regress. Do not cache a request's nonce.

## 2. Delay oversized page-buffer allocation until the current page needs it

[`InertiaPageWriter.WritePageAsync` and `RecordHints`](../src/Inertia.Net/InertiaPageWriter.cs) learn recent sizes separately for full and partial renders. [`PooledBufferWriter.Rent`](../src/Inertia.Net/PooledBufferWriter.cs) rents up to 1 MiB; above that it allocates an exact-size managed array. On a large-to-small transition **within** the full-render bucket, the constructor allocates for the last large page before writing the first byte. The hint shrinks by only a quarter of the difference per render. The separate partial bucket and the near-1-MiB sizing fix are both useful and should stay.

**Reproduction:** In a Release net10.0 process, reuse one `InertiaPageWriter`, an `X-Inertia: true` context, a fixed version, and prebuilt `InertiaProps`. Warm a component with ten full renders of `{ data: 1 }`; render `{ data: string[2048] }` where every element is the same 1,024-character ASCII string, then render the small props six times. Dispose each returned buffer. Measure `GC.GetAllocatedBytesForCurrentThread()` immediately around the synchronous `WritePageAsync` completion and disposal. No HTTP body, middleware, payload construction or network I/O is included.

| Small full response after the 2,103,401-byte full response | Starting hint on main | Allocated on main | Allocated with delayed allocation |
|---|---:|---:|---:|
| First (105 B on the wire-format page) | 2,366,326 B | 2,366,384 B | 40 B |
| Second | 1,775,769 B | 1,775,832 B | 40 B |
| Third | 1,332,851 B | 1,332,912 B | 40 B |
| Fourth | 1,000,663 B | 32 B | 40 B |

**Trial design:** Only when the page's starting hint exceeds the pooling limit, start with a pooled 4 KiB buffer and remember the oversized hint for the first growth. If the writer needs more space, grow to at least the largest of the hint, the normal growth size and the actual contiguous space requested; copy the written bytes once. Otherwise the large allocation never happens. Preserve the existing growth bounds, full/partial hints, HTML escaping, disposal, and the rule that a failed loader cannot leave half a successful response on the wire.

**Counterexample to a simpler fix.** Clamping a shrinking hint to 1 MiB immediately after seeing a small page reduced waste in a burst, but increased allocation when pages alternated: **3.85 → 4.33 MB/render**. The next large page had to grow again. Do not ship that rule based on the burst result alone.

| Repeating sequence (`L` ≈ 2.10 MB, `S` ≈ 0.10 KB) | Main, allocated B/render | Delayed allocation, B/render |
|---|---:|---:|
| `LLLLLLLL` | ~2,366,400 | ~2,366,400 |
| `LSLSLSLS` | ~3,847,000 | **~2,664,000** |
| `LSSSSSSL` | ~1,766,700 | **~1,082,300** |
| `SSSSSSSS` | **32** | 40 |

One warm sequence, four measured sequences per row; the component name was fixed within the sequence fixture. Total output lengths agreed. These trials measured allocation, not byte-for-byte equivalence, peak resident memory or HTTP latency. The extra field in the trial grew the writer by 8 B even on the all-small control. Starting small also incurs a pool operation and a copy on an actually large page. A medium page that exceeds the trial's first block can still trigger the large allocation.

**Acceptance:** Add the mixed sequence to [`PageWriterTests.cs`](../tests/Inertia.Net.Tests/PageWriterTests.cs) or the render probe, retaining the existing near-limit, oversized, and alternating full/partial cases. Use exact page-byte comparisons for JSON and HTML; include escaped/non-ASCII text, one huge value versus many small values, converter exceptions, and cancellation. Test stable 4 KiB, 64 KiB, near-1-MiB and above-1-MiB pages in addition to the sequences above. On Kestrel replay the same mix with 1 and 32 clients. Record allocation/request, Gen2 collections, peak and post-load RSS, process CPU/request and fixed-rate p95/p99. Prefer a design with no all-small penalty; otherwise report that cost and the measured break-even workload. Reject if mixed traffic saves allocations at the expense of a repeatable common-path CPU or tail regression outside the A/A noise.

## 3. Merge existing `Vary` headers without repeated scans

[`InertiaHeaders.AppendPageVary`](../src/Inertia.Net/InertiaRequest.cs) already assigns a prebuilt string when `Vary` is empty. With existing values it cleans the header, checks for `*`, then calls `Lists` separately for each required protocol header and materializes a LINQ list of missing names. Both [`InertiaResult`](../src/Inertia.Net/InertiaResult.cs) and the middleware's version-mismatch path call this helper. The middleware also calls the simpler `AppendVary`; measure that separately rather than assuming it executes the full merge.

**Evidence:** A 50,000-iteration helper probe that reset the incoming header each iteration measured 24 B/call starting empty, 312 B starting with `Accept-Encoding`, and 168 B starting with the already-complete canonical value. This includes the header setter. It does **not** show that response compression sets this header before rendering in every pipeline.

**Next step:** First count the initial-header shapes in a representative middleware configuration. Trial exact canonical-value recognition and, only if justified, scan existing tokens once into a small mask of missing required headers. Keep the empty path cheap. Preserve existing well-formed formatting, token order and casing, multi-value handling, the cleanup of empty tokens, case-insensitive matches and wildcard behavior described in [the protocol](protocol.md). Use [`ResultTests.cs`](../tests/Inertia.Net.Tests/ResultTests.cs) and the integration tests for middleware composition, output caching, and 409 responses. Keep the change only if mixed-header pages show a repeatable saving and empty-header pages remain within noise.

## 4. Remove one DOM clone when resolving live props for a broadcast

[`Inertia.BroadcastPropsAsync`](../src/Inertia.Net/Inertia.cs) goes through [`WriteBroadcastAsync`](../src/Inertia.Net/InertiaPageWriter.cs), which serializes into a pooled buffer, parses a temporary `JsonDocument`, clones the root, and disposes the document. [`LiveEnvelope.Build`](../src/Inertia.Net/LiveEnvelope.cs) already uses the simpler `JsonElement.Parse(buffer.WrittenMemory.Span)` to return an independently owned element. Apply that pattern at the **broadcast-props** call site. Ordinary `PublishAsync` overloads that never resolve page props do not benefit. SSE already encodes an event once per publish, not once per subscriber.

**Evidence and limit:** Isolating just the parse-and-own step on the same JSON, the old/new methods used 312/240 B for 23 bytes and 12,400/12,328 B for 2,963 bytes. Raw JSON text matched. Results on a 101 KB fixture and elapsed timings varied; do not forecast a large-payload speedup from this experiment. Run the public entry point with flat dotted keys, rescued values, async loaders and cancellation; read the returned element **after** another broadcast has reused the pool. Ship as a small simplification if the endpoint control is neutral or better.

## 5. Measure Redis multi-key reads against the existing pipeline

[`PropsWriter.PlanLookup` and `StartBulkLookup`](../src/Inertia.Net/PropsWriter.cs) can collect up to 64 candidates. [`PostgresInertiaCacheStore.GetManyAsync`](../src/Inertia.Net.Postgres/PostgresInertiaCacheStore.cs) already uses this path. [`RedisInertiaCacheStore.GetAsync`](../src/Inertia.Net.Redis/RedisInertiaCacheStore.cs) reads and decodes each key separately. Eligible individual **pending reads can already overlap**. Sixteen Redis commands do not imply sixteen sequential network delays; PostgreSQL benchmark numbers do not transfer to Redis.

**Experiment:** For 1, 4, 16 and 64 requested cached props, compare existing overlapped `GET`s with same-slot `MGET` through the same multiplexer. Include 50% misses, all hits, one large compressed value among small ones, and concurrent dashboards. Record commands/page, endpoint p95/p99, Redis CPU and network bytes, client allocations and loader counts. Large replies may delay earlier small values. If the current pipeline is as fast at fixed load, stop here.

**If it wins:** Reuse the optional bulk store contract and existing `Decode`; return only valid hits mapped to the original keys. Preserve single-key performance, Cluster routing (fall back to legal individual reads for incompatible slots), cancellation, duplicate-key metrics, stale refreshes, key/tag invalidation and coalesced fills. No change to the `v2:` format. Run the Redis store and backplane tests with `REDIS_URL` and real cluster coverage for the routing decision; a skipped provider suite does not validate this optimization.

## 6. Reduce duplicate JSON trees during DevTools detail recording

[`DevToolsRecorder.Write`, `WriteProps`, and `WriteBody`](../src/Inertia.Net/InertiaDevTools.cs) parse the captured page into a `JsonObject`, clone the page for a mutating redaction pass, then clone prop values for their own redacted representation. The exact-byte budget also scans the original UTF-8. Version 1.11.0 already made the **summary** cheap; this is about constructing the **detail** entry when recording is enabled.

**Experiment:** Profile recording off/on for 1, 32 and 128 KiB pages (set the capture limit high enough to include the last row). Include nested arrays with and without redacted fields. Trial a non-mutating redacting write of existing nodes for the two output sections; keep byte-count accounting on the original UTF-8. The result must still omit an entire prop's size if a nested field is sensitive. Verify redacted URL/query, response body, prop values, list/detail endpoints, omitted oversized pages, and total retained bytes using [`DevToolsTests.cs`](../tests/Inertia.Net.IntegrationTests/DevToolsTests.cs). Accept only if the stored JSON contract and redaction remain intact and the off path has no new work.

## Where existing features already pay off

| If profiling shows… | What to use or check before changing the library |
|---|---|
| A small partial reload spends most of its time loading other data | Use existing deferred/optional props and lazy endpoint shares; `SkipUnrequestedSharedFactories` is opt-in because configured factories can have side effects. Check loader counts as well as payload size. A selector index for very wide lists needs evidence on the corrected constant-output fixture; keep the common 1–3 selector case fast. |
| First visits are slow but subsequent JSON visits are fast | Split SSR cache hits, misses, and calls directly to the renderer. The [historical hosting probe](../tests/Inertia.Net.Benchmarks/RESULTS.md) found the direct Node renderer only about 9% faster than the whole uncached 25-row SSR route **in that fixture**. Check hit rate, page size and renderer CPU before optimizing C# transport timers. Use existing anonymous output caching only where its isolation and variation rules apply. |
| List pages are database-bound | Separate page fetch from exact count. Use existing capped/no-total paging where the UI permits it, projected cursor reads for MongoDB, or the compiled EF pager for a stable query. Inspect the provider's actual query plan at deep offsets. Returning a lower-bound total is a product choice, not a transparent optimization for callers that need an exact total. |
| Memory rises on large HTML pages | The default root template already slices eligible bodies at 32 KiB. Razor uses a different writer. Measure both under slow clients before changing flush size or adding buffering. Distinguish the adapter's page array, Kestrel buffers and, for SSR, renderer-process RSS. |
| CPU rises with many live subscribers | SSE already avoids a per-subscriber payload encoding and has a bounded queue and idle heartbeat handling. Profile producer encoding, queue writes and actual network delivery separately. Check slow-reader disconnect/resync behavior rather than raising queue capacities as a default. |

The [1.11.0 release evidence](performance-and-feature-options.md) also covers cached dotted objects on partial visits, PostgreSQL batching, Vite integrity indexes and unknown-length SSR buffers. Those are baseline behavior, not outstanding work. Developer tooling, templates and framework-vs-framework benchmarks are not proxies for runtime request cost.

## Baseline and handoff

Fresh baseline: Ubuntu Linux x64, 8 logical CPUs available, .NET SDK 11.0.100; Release JIT probes on .NET 10.0.14. The stock [`--render-probe`](../tests/Inertia.Net.Benchmarks/RenderProbe.cs) uses reusable request contexts, prebuilt props and `Stream.Null`. All three rounds returned these allocation counts; the elapsed range includes the first, slower round.

| Stock workload | Allocated B/render | Elapsed µs/render |
|---|---:|---:|
| JSON visit, 20 mixed props | 1,792 | 12.11–34.89 |
| Typed page object | 1,608 | 7.93–9.98 |
| Partial reload, 2 of 20 | 624 | 5.94–6.96 |
| HTML page with Vite tags, 20 mixed props | 1,856 | 13.95–15.51 |

**Implementation handoff — Opus 5-5 medium:** Start from the reviewed `main` revision or recheck the named methods if it has moved. Take item 1 as one change and item 2 as a separate experiment. Put each reproducer in the existing benchmark or test project so it can run on **both** revisions. Keep public behavior, source-generated serialization and AOT intact. Treat items 3–6 as conditional on their workload; a negative result closes an item without a production patch.

**Test handoff — Sonnet 5-5:** Run each fixture on unchanged `main` before testing the candidate. Keep inputs, runtime, CPU affinity, GC mode, payloads, and target request rate fixed. Repeat the unchanged build against itself (A/A) to establish noise; then run baseline/candidate/candidate/baseline. Verify status, headers and complete response bytes before comparing performance. Use the same host for both variants. Record each block, median and range, including the worst control. For server results report CPU time per completed request, throughput, errors, p95/p99 at the same offered rate, allocation rate, GC counts, and idle/peak/settled RSS. For SSR include the renderer process. A saving per helper call is not a percentage improvement for the whole application.

From the repository root:

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror
dotnet test --solution Inertia.Net.slnx -c Release --no-build
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --check
```

`--check` prints sample responses; compare the two revisions' outputs. For item 2 add the mixed-size route or sequence to the harness first; a default hosting run does **not** exercise it. For routine hosting controls on Linux:

```sh
bash eng/hosting-probe.sh artifacts/hosting-perf-review.md \
  --suite hosting --builds jit --warmup 8 --seconds 12 --repeat 5 --rates 1000,4000
bash eng/aot-smoke.sh
```

Choose fixed rates below saturation on **both** builds, and use distinct output paths for baseline and candidate. The AOT check requires clang and zlib; managed SSR tests require Node. Provision isolated Redis/PostgreSQL/MongoDB services and set `REDIS_URL`, `POSTGRES_URL`, `MONGODB_URI` when testing those providers.

**Verification during this review:** Both untouched `main` and the isolated build containing the Vite and delayed-allocation trials built with 0 warnings and 0 errors. Each build's .NET 10 and 11 solution tests had **4,318 passed, 149 skipped, 0 failed**. The stock render probe ran on `main`; the isolated allocation/CPU trials are reported above. The remote-store experiments, AOT smoke, and an end-to-end fixed-rate/peak-RSS comparison were not run for these findings. The trials justify choosing work; they do not establish production latency or resident-memory savings.
