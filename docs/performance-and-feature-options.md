# Inertia.Net 1.11.0: performance and features

Release engineering notes · 4 December 2026 · [1.11.0 changelog](../CHANGELOG.md#1110---2026-12-04) · [Benchmark baseline: 1.10.4 at `efe3916`](https://github.com/adzamkomladev/Inertia.Net/tree/efe39166bcb1f3e331543a13d4d00d9ee1728d0a)

In 1.11.0, the adapter right-sizes reusable page buffers, skips unrequested cached objects on partial visits, batches eligible PostgreSQL cache reads, reuses the Vite integrity index, and avoids growing a finished SSR response buffer. DevTools and idle SSE heartbeats also do less work. The three public additions are `PropJsonAtMost`, `Pagination.PaginateCappedAsync`, and prop-cache metrics.

The original decision notes and controlled measurements follow. They compare 1.10.4 with isolated prototypes; treat the numbers as evidence for those workloads rather than blanket speedup claims.

**My first pick is P4: fix buffer sizing for pages just under 1 MiB.** A 955,308-byte JSON response made the server allocate about 1.08 MB on *every warm render*. A small change to its size estimate brought that down to **264 bytes per render**, with identical output. It needs no new API and benefits ordinary JSON visits in that size range. If your pages are much smaller, pick **P1** for partial reloads or **P3** for dashboards that read many cached values from PostgreSQL.

## The short list

| Pick | Where it pays off | Strongest evidence | Effort¹ |
|---|---|---|---|
| **P4 · Right-size page buffers** | Repeated visits returning roughly 0.9–1 MiB of JSON | ~1.08 MB → 264 B allocated per render | ½–1 day |
| **P1 · Skip unused cached objects** | A partial reload asks for one field of a large cached object with dotted overrides | 423,432 → 1,688 B allocated for the same 181-byte response | 1–2 days |
| **P3 · Batch PostgreSQL cache reads** | Many independent cached props on one page | 16 reads → 1 query; median read time ~5.7 → 1.6 ms with four pooled connections | 3–5 days |
| **P5 · Reuse the Vite integrity index** | HTML visits that need new asset tags from a large manifest | 104,848 → 2,696 B allocated per tag-cache miss | ½–1 day |
| **P6 · Stop growing the SSR buffer at end of stream** | The renderer sends a response of unknown length near 1 MiB | ~2.10 MB → 1,696 B allocated per gateway call | 1–2 days |
| **P2 · Read DevTools summaries cheaply** | Developers recording large pages | ~600,542 → 96 B to extract one summary | ½–1 day |
| **P7 · Cheaper heartbeats for idle live tabs** | Thousands of idle Server-Sent Events connections | 977–980 → 315–329 B allocated per idle ping in an iterator probe | 1-day trial |

¹ Original effort estimates include focused tests. **B allocated** means new managed memory during the operation, not response size or permanent memory use. No HTTP speedup is implied. P3 measures elapsed database-read time.

**What changed in this review:** P4, P5, P6 and P7 are new. P3 now has a comparison on real PostgreSQL. The IDs from the first review still refer to the same choices.

**Feature picks:** **F1** puts a byte budget on individual props in CI; **F2** gives custom database pagers capped totals; **F3** reports whether prop caching is paying off. For a small release, pick **P4 + F1**. For a database-heavy release, pick **P3 + F3**.

## Production pages and database reads

### P4. Keep a page that fits in the buffer pool

The [page writer](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaPageWriter.cs#L307-L330) learns each component’s recent response size and adds 12.5% headroom. The [buffer pool](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/PooledBufferWriter.cs#L11-L26) reuses arrays up to 1 MiB (1,048,576 bytes). A page can fit in the pool while its *estimate* does not. On the next render, main allocates a large array that the garbage collector must reclaim.

**Change:** cap the estimate only when the page fits with space to spare. At 955,308 and 1,001,523 response bytes the prototype allocated 264 B per render. The small and oversized controls showed no comparable change.

**Why the margin matters:** the first prototype capped every page below 1 MiB. On a 1,047,739-byte response it made allocations *worse*: about 2.10 MB instead of 1.18 MB. The JSON writer needed a final block of contiguous space. Leaving the last 4 KiB below the limit on the original sizing rule removed that regression in the fixture. **Before merging:** check alternating sizes, partial visits and large or heavily escaped strings; compare throughput and garbage collections under concurrent requests.

### P1. Skip the cached object a partial reload leaves out

Suppose `catalog` is cached, `catalog.details` contains 1,024 objects, and the app overrides `catalog.role` for the current visitor. A reload asks only for the role. Main still [turns every cached child object into a dictionary](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaPageWriter.cs#L875-L915) before the [partial filter](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/PropsWriter.cs#L795-L821) discards `details`.

**Change:** skip copying an immediate child object when the filter excludes it and no dotted assignment needs it. The prototype returned identical bytes and allocated **1,688 B instead of 423,432 B**. It still fetched and parsed the cached JSON. **Available today:** if `details` can be invalidated independently, cache `catalog.details` itself and supply `catalog.role` separately. That shape used **1,192 B** on unmodified main.

**Before merging:** compare full and partial responses, including arrays, `Always` props, `Only`/`Except`, multiple overrides and async loaders. The next request must see an unchanged cached parent.

### P3. Fetch a dashboard’s cached props in one PostgreSQL query

The [planner already overlaps reads](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/PropsWriter.cs#L275-L314); the [store](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net.Postgres/PostgresInertiaCacheStore.cs#L156-L162) still sends one command per key. A dashboard requesting 16 keys can tie up several database connections. One query that reads all eligible keys and maps results back by name reduced median read time in both pool sizes tested.

**Change:** add an optional bulk-read path for stores that support it. Keep single-key reads and custom stores working as today. **Before merging:** run a complete dashboard endpoint at fixed traffic, measuring p95 request latency and pool waits with hits, misses, stale values and one unusually large prop. Preserve cancellation, loader order and the rule that concurrent misses share one fill. The query experiment did not exercise those behaviors.

## First visits, developer tools and live connections

### P5. Build the asset integrity index once per Vite manifest

With `Vite.Integrity` enabled, a [production tag-cache miss](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/ViteAssets.cs#L93-L150) scans every chunk and builds a file-to-hash dictionary. A different page module or application base path can need new tags even though the hashes haven’t changed. The tag cache holds at most 256 combinations.

**Change:** keep one read-only index with the loaded manifest and build it only if integrity is enabled. With 1,024 chunks, a miss fell from **104,848 to 2,696 B**; a warm hit already allocated **0 B**. Pick this for many page/base-path combinations. **Before merging:** verify identical tags, including CSS, duplicate file names, nonces and a changed manifest in Development. Count the memory retained by the index; small apps with warm tags gain little.

### P6. Don’t allocate a larger buffer just to discover that SSR has finished

When the SSR server omits `Content-Length`, the [gateway](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/SsrGateway.cs#L586-L615) asks for at least 4 KiB of writable space before every read. With 1 KiB left in a 1 MiB buffer, it can allocate a 2 MiB replacement just before the stream returns zero bytes.

**Change:** use the remaining space. If the buffer is completely full, read one byte to establish whether more data exists before growing it. An unknown-length 1,047,552-byte response fell from **about 2.10 MB to 1,696 B** allocated. The prototype cost **32 B more** on the 64 KiB control and did not improve the above-1-MiB case. **Before merging:** remove or justify the small-response overhead; test short reads, declared lengths, cancellation, response limits and byte-identical head/body output. Prioritize only if production SSR traffic has this shape.

### P2. Save the DevTools summary while writing it

The recorder [writes the summary first](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaDevTools.cs#L646-L698), then [parses the entire finished entry](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaDevTools.cs#L1092-L1096) to extract that summary again. Save its UTF-8 byte range during the first write. For a 118,988-byte entry the same 72-byte summary cost **about 600,542 B vs. 96 B** to extract. This helps recording, which is off by default outside Development. **Before merging:** check list and detail endpoints, redacted URLs, escaping and byte-limit eviction against the existing format.

### P7. Test a cheaper heartbeat for idle live tabs

The [SSE stream](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net.Live.Sse/InertiaLiveSseExtensions.cs#L172-L223) turns an idle timeout into a caught cancellation exception, then replaces its timer source. At the [15-second default](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net.Live.Sse/InertiaLiveSseOptions.cs#L20-L28), 10,000 continuously idle tabs imply roughly **667 timeout cycles per second**. That is arithmetic, not measured CPU cost.

**Implementation:** signal the heartbeat from a timer and keep the channel read pending between pings. With 128 idle iterators collecting 60 pings each at 5 ms intervals, an allocation probe observed 977–980 B/ping for the timeout approach and 315–329 B/ping with the timer. The CPU timings were noisy; this does not measure live HTTP traffic or event-delivery p99.

## Three features worth choosing

### F1. Fail a test when a particular prop gets too large

**For application teams.** A navigation tree can grow by 20 KiB while other props shrink, so the existing [whole-page budget](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net.Testing/AssertableInertia.cs#L21-L28) can still pass. Proposed API: `page.PropJsonAtMost("navigation", 8_192)`. A failure should name the component, prop, measured size and limit.

**Scope: 1–2 days.** Count the original UTF-8 JSON value, including quotes and escapes, for a literal top-level key. Distinguish a missing key from `null` (four bytes). Test both JSON visits and the page embedded in initial HTML. Keep the cost inside the testing package. [DevTools already measures prop bytes](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaDevTools.cs#L757-L795).

### F2. Show “at least 1,000” without an exact database count

**For Dapper, raw SQL and custom sources.** EF and MongoDB users already have capped totals. The [delegate-based pager](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/Pagination/Pagination.cs#L23-L87) has the implementation internally. Expose `Pagination.PaginateCappedAsync` so another data source can reuse the same rules by supplying a fetch function and a bounded count function.

**Scope: ½–1 day.** No new page format. Verify count-call arguments and cancellation, and match the existing helpers on empty pages, the exact cap boundary and pages where the extra fetched row already proves the lower bound. Limiting the count must happen at the data source.

### F3. Tell operators whether prop caching is paying off

**For teams tuning a deployment.** The [current metrics](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/src/Inertia.Net/InertiaMetrics.cs#L40-L55) cover SSR and dropped refreshes. Add prop-store lookup time and counts for fresh hits, stale hits, misses and errors. This answers “is the store slow?” separately from “does it ever save a loader call?”

**Scope: 1–2 days.** Count actual lookups; a waiter sharing a completed fill did not perform a read. Use bounded outcome labels and never tag by cache key or user. Test the counts with a recording store and verify zero added allocation on warm hits when metrics are disabled. Pair with P3 if PostgreSQL is a priority.

## Evidence and limits

**Render and allocation probes.** Local Linux, .NET 10 Release. P4–P6 used unmodified main and a separate build containing the three prototypes. Each case had 16 warmups and three measured rounds (32 JSON renders, 500 tag renders or 24 SSR calls per round). Counts below are managed bytes allocated on the calling thread with synchronous in-memory I/O. Rounded values vary slightly across rounds.

| Operation and control | Main | Prototype |
|---|---:|---:|
| P4 · JSON, 33,061 / 893,688 response bytes | 256 / 264 B | 256 / 264 B |
| P4 · JSON, 955,308 / 1,001,523 response bytes | ~1.08 / ~1.13 MB | 264 / 264 B |
| P4 · JSON, 1,129,899 bytes (above pool limit) | ~1.27 MB | ~1.27 MB |
| P5 · Uncached tag set, 32 / 1,024 chunks | 4,712 / 104,848 B | 2,696 / 2,696 B |
| P5 · Cached tag set, both manifest sizes | 0 B | 0 B |
| P6 · Unknown length, 65,536 / 1,040,384 bytes | 1,664 / 1,664 B | 1,696 / 1,696 B |
| P6 · Unknown length, 1,047,552 / 1,048,576 bytes | ~2.10 / ~2.10 MB | 1,696 / 1,696 B |
| P6 · Unknown length, 1,056,768 bytes | ~3.16 MB | ~3.16 MB |

P4 rendered arrays of 1,024-character strings through `Render(...).ExecuteAsync`; response hashes matched in all five cases. P5 filled the tag cache with 256 distinct base paths, then compared an existing and a new path; the emitted tags matched. P6 used the gateway with a non-seekable mock HTTP body and checked decoded body length. It did not time Node rendering.

**PostgreSQL probe (P3).** PostgreSQL 18 in an isolated local container. Each hit returned 1 KiB; the probe checked key-to-value mapping. Compared concurrent calls through main’s store with one parameterized `ANY` query using the same driver. After 20 warmups per variant, four alternating-order blocks ran 200 groups of reads each (main, batch, batch, main). Times are ranges across the two blocks per variant; p95 is the time by which 95% of read groups finished.

| 16 distinct warm keys | Main median | Batch median | Main p95 | Batch p95 |
|---|---:|---:|---:|---:|
| Pool of 4 connections | 5.72–5.79 ms | 1.62–1.63 ms | 16.49–21.08 ms | 3.88–4.64 ms |
| Pool of 20 connections | 3.62–4.10 ms | 1.24–1.53 ms | 8.72–15.40 ms | 4.98–5.59 ms |

One-key results overlapped; there is no case here for changing single-key reads. This was one dashboard’s read group at a time on a shared host, not a loaded web endpoint.

**Earlier probes on the same commit.** P1: 30 warmups, 200 warm hits per round, four alternating-order rounds. With 0 / 64 / 1,024 nested objects, main allocated 1,808 / 26,320 / 423,432 B; the prototype used 1,688 B in each case. P2: 50 warmups and 100 extractions; the smaller 1,088-byte entry fell from 6,928 B to 96 B.

**Verification:** the isolated P4–P6 build completed with warnings treated as errors (0 warnings). Across the .NET 10 and 11 solution tests, 4,298 passed, 147 were skipped and none failed. The earlier, separate P1 prototype had the same counts. These checks cover existing behavior; the workload-specific tests above are still needed before release.

**Already on main:** large HTML responses are written in bounded slices; Vite already supports selective prefetch; cursor comparisons, cached JSON leaf reuse and capped EF/Mongo counts have shipped. See the [release notes](https://github.com/adzamkomladev/Inertia.Net/blob/efe3916/CHANGELOG.md) before treating an older proposal as new work.
