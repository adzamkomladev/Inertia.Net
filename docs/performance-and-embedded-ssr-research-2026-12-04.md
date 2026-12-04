# Performance and embedded SSR research: Inertia.Net 1.11.0

**Decision.** This document covers server-side rendering only. The rest of the library (request path, props, caching and stores, startup, live updates, and the six-item review) is in [`performance-research-2026-12-04.md`](performance-research-2026-12-04.md). Keep the Node/Bun sidecar as the default renderer. An embedded QuickJS renderer is worth offering as an **optional package**, with a clear statement of who it is for: it is a good fit for Svelte and Vue apps and for low-traffic or well-cached React apps, and a poor fit for busy uncached React pages, where it costs about 21 times the CPU of the same render in Node. Do not build on Jint or on embedded V8 (ClearScript). Three changes need no new engine and are the cheapest wins: run more than one sidecar instance, serve the client-rendered page on a render-cache miss while the render fills in the background, and measure a cheaper transport to the sidecar.

**Owner's decision (4 December 2026).** QuickJS will be added as an opt-in SSR renderer. The Node/Bun sidecar stays the default, and the docs for the new renderer will carry the render-cache guidance from section 4. Section 6 is the starting outline for that work.

Researched 4 December 2026 against `main` at `3bbe479`. Nothing in `src/` was changed and nothing was committed. This document extends `performance-review-main-2026-12-04.md` (the six adapter findings); it does not replace it.

**Read this first about the numbers.** The benchmark machine (8 logical CPUs) was shared with another project's test runs for the whole session. The 1-minute load average before each run had a median of 9–12 and a maximum of 28. The two identical Node baseline runs (A/A) differ by 10–20%, and the repo's own hosting probe differs from itself by 40%. Treat any difference under about 20% as noise. CPU time per render is the most stable column and is the one used for conclusions. Ratios of 2× and more are safe; the exact figures are not.

## 1. Where the time goes

| Request | Published figure (GitHub runner, `tests/Inertia.Net.Benchmarks/RESULTS.md`) | What it means |
|---|---|---|
| Inertia visit (JSON) | 88% of a plain ASP.NET JSON API's req/s; +3 µs CPU per request | The adapter's JSON path has at most about 12% of headroom, even if it cost nothing |
| Client-rendered first load, 25 rows | 64,640 req/s; 30 µs CPU | Same order as the JSON visit |
| Server-rendered first load, Node, 25 rows | 3,176 req/s; 562 µs CPU | About 20× slower than the client-rendered first load |
| Server-rendered first load, Node, 100 rows | 877 req/s; 1,679 µs CPU | About 70× slower |
| Anonymous home page with the render cache | 97,035 req/s; 19 µs CPU | A cache hit removes the render entirely |

Rendering is the largest single cost in the library. For rendering, an improvement can only come from three places: how many renders can run at once, how many renders the cache avoids, and how expensive one render is.

## 2. The benchmark

The harness lives in [`benchmarks/ssr-engines/`](../benchmarks/ssr-engines/RUNBOOK.md) (untracked). It renders the hosting probe's pages (a small `Home` page and a `Todos/Index` table with 25 or 100 rows) and checks every engine's output against the Node sidecar's output. All 315 React runs and all Vue and Svelte runs passed that check with no failed cells.

| Engine | How it runs | Version |
|---|---|---|
| Node sidecar, Bun sidecar | The stock `ssr.mjs` over loopback HTTP, as `SsrNodeProcess` starts it; 1 or 4 processes | Node 26.14, Bun 1.4.5 |
| Node direct, Bun direct | The same render called in a loop inside Node/Bun, no HTTP. This is the engine-only floor | same |
| QuickJS | In-process through a small C bridge and P/Invoke | Bellard 2026-06-04, gcc `-O2` |
| quickjs-ng | Same bridge | v0.18.0 |
| Jint | In-process, managed | 4.18.2 |
| ClearScript V8 | In-process V8 with JIT | 7.5.1.1 |

Embedded engines were measured three ways: `reuse` (one long-lived context per worker thread, which is what a Node sidecar also is), `fresh-bytecode` (a new context for every render, loaded from precompiled bytecode) and `fresh-source` (a new context that parses the bundle every time). An earlier experiment on this machine only measured the last case, which is why it reported QuickJS at 10–11 requests per second.

Cells are the median of 3 interleaved repeats, 1 s warmup and 3 s measured. "CPU per render" is process CPU time divided by renders.

### React, 25-row page

| Renderer | p50, 1 worker | CPU per render | Renders/s, 8 workers | Process RSS, 1 / 8 workers |
|---|---:|---:|---:|---:|
| Node direct (floor) | 0.37 ms | 0.40 ms | 10,847 | 148 / 538 MiB |
| Bun direct | 0.43 ms | 0.57 ms | 3,636 | 111 / 567 MiB |
| ClearScript V8, reuse | 0.51 ms | 0.71 ms | 4,231 | 207 / 645 MiB |
| Node sidecar ×4 | – | 0.99 ms (0.71 in Node) | 4,537 | 534 MiB |
| Node sidecar ×1 (today's default) | 1.17 ms | 1.30 ms (0.66 in Node) | 1,344 | 166 / 211 MiB |
| Bun sidecar ×1 | 1.60 ms | 1.56 ms (0.89 in Bun) | 1,248 | 150 / 172 MiB |
| QuickJS, reuse | 8.1 ms | 8.4 ms | 754 | 59 / 107 MiB |
| quickjs-ng, reuse | 11.1 ms | 12.1 ms | 572 | 57 / 108 MiB |
| QuickJS, fresh-bytecode | 16.9 ms | 17.8 ms | 317 | 59 / 127 MiB |
| V8, fresh context | 10.1 ms | 30.9 ms | 223 | 230 / 656 MiB |
| QuickJS, fresh-source | 74 ms | 79 ms | not run | 60 MiB |
| Jint, reuse | 44 ms | 69 ms | 26 | 101 / 163 MiB |

The sidecar's CPU is split in two. The part "in Node" is the sidecar process; the rest is the benchmark's .NET HTTP client, which is inflated at low request rates because idle thread-pool workers spin while they wait (confirmed with `perf`; a no-spin control lowers it by about 25%). The repo's hosting probe, run on the same machine, measured the Node process at 668 µs per 25-row render, which agrees with the 657–710 µs here.

The 100-row page shows the same picture: Node direct 1.5 ms, Node sidecar 3.3 ms (2.0 in Node), V8 reuse 2.6 ms, QuickJS reuse 33 ms, quickjs-ng 44 ms, Jint 252 ms.

### The framework changes the answer

Same 25-row page, CPU per render:

| Renderer | React | Vue | Svelte |
|---|---:|---:|---:|
| Node direct (floor) | 0.40 ms | 0.70 ms | 0.16 ms |
| Node sidecar ×1, Node process only | 0.66 ms | 1.11 ms | 0.56 ms |
| Node sidecar ×1, Node plus .NET client | 1.30 ms | 1.98 ms | 1.19 ms |
| QuickJS, reuse | 8.4 ms | 2.6 ms | 1.2 ms |
| quickjs-ng, reuse | 12.1 ms | 3.1 ms | 1.5 ms |
| V8, reuse | 0.71 ms | 1.09 ms | 0.38 ms |
| Jint, reuse | 69 ms | 25 ms | 5.2 ms |
| **QuickJS ÷ Node process** | **12.8×** | **2.3×** | **2.1×** |

Renders per second on 8 workers (ranges are wide on this machine):

| Renderer | React | Vue | Svelte |
|---|---:|---:|---:|
| Node sidecar ×1 | 1,344 | 916 | 1,697 |
| Node sidecar ×4 | 4,537 | 2,508 | 2,059 [1,328–4,904] |
| QuickJS, reuse, 8 contexts | 754 | 1,539 [1,119–2,288] | 5,435 [3,346–5,460] |
| quickjs-ng, reuse, 8 contexts | 572 | 1,477 | 4,152 |

React builds a tree of objects and walks it; Vue and Svelte compile templates to string concatenation, which an interpreter handles well. For Svelte, eight QuickJS contexts in 88 MiB out-render one Node process (182 MiB) by about 3×. For React, one Node process beats eight QuickJS contexts.

### Memory and startup

| | QuickJS, reuse | Node sidecar ×1 | V8, reuse |
|---|---:|---:|---:|
| Whole process, React, 1 worker | 59 MiB | 166 MiB (Node itself 104) | 207 MiB |
| Whole process, React, 8 workers | 107 MiB | 211 MiB | 645 MiB |
| Each extra worker | about 7 MiB | about 110 MiB per extra Node process | about 60 MiB |
| Process start to first render, React | 231 ms | 312 ms | 380 ms |
| Process start to first render, Svelte | 182 ms | 362 ms | 350 ms |

The harness itself is 32 MiB before any engine loads, so one QuickJS context with the React bundle costs about 27 MiB and a Node sidecar about 134 MiB.

## 3. What the measurements settle

1. **QuickJS on React costs about 21× the same render in Node** (8.4 ms against 0.40 ms; 33 ms against 1.5 ms on 100 rows) and about 13× the Node sidecar process. This matches the general benchmarks the research found (QuickJS scores about 1,300 on bench-v8 against V8's 43,000).
2. **Reuse and bytecode are required, not optional.** On React, a reused context costs 8.4 ms, a fresh one from bytecode 17.8 ms, and a fresh one from source 79 ms. On Svelte the gap is 1.2 ms against 4.1 ms.
3. **QuickJS scales with cores.** One runtime per thread went from 118 renders/s on one thread to 754 on eight, on a machine that was already busy.
4. **Tuning the QuickJS build gives 10–20% at best, not a multiple.** A profile-guided (PGO) build measured 10% less CPU on 25 rows and 19% less on 100 rows, in a single-thread run pinned to its own CPUs; its range barely overlaps the baseline's. The other builds (`-O3`, LTO, clang, `-march=native`: 4–13% less) overlap the baseline, as do the GC threshold settings and skipping the JSON envelope.
5. **quickjs-ng costs 20–45% more CPU than Bellard's QuickJS** on all three frameworks, but Bellard's **leaks with Vue in a reused context**: 43 KB per render, 1.9 MiB to 205 MiB over 5,000 renders, and a forced GC does not reclaim it. quickjs-ng stays flat. The cause was not found.
6. **Embedded V8 (ClearScript) has no advantage worth its cost.** Eight V8 engines match four Node sidecars on throughput (4,231 against 4,537 renders/s) and use more memory (645 against 534 MiB). It adds a 56 MiB native library plus ICU data, has no musl build, and its Native AOT support is unofficial.
7. **Jint is not viable for React** (44 ms p50, 7 MB of managed allocation per render, and slower on 8 threads than on 1). It is usable only for small Svelte pages.
8. **Bun is not faster than Node here.** It uses less memory (about 15–40 MiB less) and more CPU per render, both direct and as a sidecar.
9. **Four Node instances more than triple sidecar throughput** on React (1,344 to 4,537 renders/s). `SsrNodeProcessOptions.Instances` defaults to 1, so SSR is capped at one core today.
10. **HTTP is a large share of a sidecar render.** The Node process spends 0.66 ms on a 25-row render that takes 0.40 ms without HTTP, and 0.21 ms on a home page that takes 0.04 ms. The .NET side adds its own cost on top.

## 4. Caching: what it can and cannot do for a slow engine

A render-cache hit skips the engine, so on a hit every engine costs the same (about the cost of a client-rendered first load). The average CPU for a first load is roughly `30 µs + miss ratio × render cost`:

| Render-cache hit ratio | React on QuickJS (8.4 ms) | React on Node sidecar (about 1.0 ms) | Svelte on QuickJS (1.2 ms) |
|---:|---:|---:|---:|
| 0% | 8.4 ms | 1.0 ms | 1.2 ms |
| 50% | 4.2 ms | 0.53 ms | 0.63 ms |
| 90% | 0.87 ms | 0.13 ms | 0.15 ms |
| 99% | 0.11 ms | 0.04 ms | 0.04 ms |

React on QuickJS needs a hit ratio of about 88% just to match an uncached Node sidecar. That is reachable for pages every visitor sees identically (landing, docs, catalog, articles). It is not reachable for signed-in pages: the cache key is the whole page JSON ([`InertiaCaching.SsrKey`](../src/Inertia.Net/InertiaCache.cs)), so any per-user prop makes one entry per user, and each user loads a page from the server only once before navigating with JSON visits.

So "caching fixes it" is true for public pages and false for per-user pages. Two things in `main` limit how far the cache helps today:

- The render cache is **off by default** (`Ssr.Cache.Duration` is zero).
- On a miss the request **waits for the render**. There is stale-while-revalidate (`StaleFor`), but no way to answer a miss immediately, and no way to fill the cache before traffic arrives.

## 5. Options, ranked

| # | Option | Evidence | Effort | Verdict |
|---|---|---|---|---|
| 1 | Run more sidecar instances; document it, and consider a default above 1 | 3.4× throughput at 4 instances, about 110 MiB each | Docs, possibly one default | Do first. No new code path |
| 2 | "Render behind" on a cache miss: answer with the client-rendered page, render in the background, serve SSR from the cache afterwards | Not measured. Reuses the existing refresh queue | Small, opt-in | Strong candidate. Makes a slow engine invisible in latency for cacheable pages; the first visitor per page gets client rendering |
| 3 | Prewarm: an API to render and cache a list of URLs at startup or after a deploy | Not measured | Small | Pairs with 2 |
| 4 | Optional `Inertia.Net.Ssr.QuickJs` package | Sections 2–3 | Large (see section 6) | Worth doing for Svelte, Vue and small React apps. Not a replacement for the sidecar |
| 5 | Cheaper sidecar transport (Unix domain socket or pipes instead of TCP loopback) | Finding 10 bounds the gain: HTTP is about 40% of the Node process's CPU on a 25-row page, more on small pages. Not measured | Medium | Measure before building |
| 6 | Flush the document head before the render finishes, so the browser fetches assets during the render | Not measured. [`RootTemplateView.RenderAsync`](../src/Inertia.Net/RootTemplateView.cs) awaits the render before the first byte | Medium; only valid for `Preferred` mode and templates with `@vite` before `@inertiaHead` | Measure. Helps perceived load, not server capacity |
| 7 | PGO build of the QuickJS native library | 10–19% less CPU | Small once option 4 exists | Include in option 4's build |
| 8 | Embedded V8 (ClearScript) package | Finding 6 | Large | Do not build |
| 9 | Jint renderer | Finding 7 | Small | Do not build |
| 10 | Embedding Node in-process (`node-api-dotnet` + libnode) | Not measured; still in public preview, no musl | Large | Revisit when it is stable |

Things checked and dropped: ASP.NET Core 10/11 exposes no API for 103 Early Hints (only the status code enum), so that route is closed. Hashing the page JSON for the cache key costs 1.7 µs at 1.5 KB, 3.8 µs at 5.7 KB and 46 µs at 87 KB on this CPU; it is the adapter's main own cost on a cache hit for a large page, but it is small next to anything else on this list.

The six items in the earlier review keep their order (Vite tag cache key first, page-buffer trial second). They are independent of everything here.

## 6. If an embedded QuickJS package is built

This is a design outline for the decision, not an implementation.

**Who it is for.** Apps that want one process and no Node runtime in production: Svelte and Vue apps at any ordinary traffic level, React apps with modest traffic or mostly cacheable pages, and deployments where 100 MiB per instance or a second runtime in the image matters. An uncached React 25-row page takes about 8 ms of one core, so eight cores render about 750 such pages per second.

**What the measurements require of it.**

- A pool of long-lived contexts, one QuickJS runtime per worker, sized to a configurable number of workers. This gives the same isolation as today's sidecar, which is also one shared long-lived context.
- Bytecode compiled once at startup with the same library that runs it. QuickJS bytecode is tied to the exact engine version and is not validated on load, so it must never be read from disk or shipped separately.
- Per render: run the promise, then drain leftover jobs (each context leaves one pending job after its first render), with a deadline through the interrupt handler and a memory limit. Both were tested and fail cleanly; quickjs-ng reports an out-of-memory failure as a `null` exception, so error text needs care.
- Recycle a context after a number of renders or when its heap grows past a limit. This is the defense against leaks like the one found with Vue.
- Plug in below `SsrGateway`'s policy layer, so mode, deadlines, the render cache, metrics and the client-rendering fallback stay as they are. `IInertiaSsrRenderer` is internal today; the gateway needs a per-mount render backend seam.
- A different bundle. The stock `vite build --ssr` output starts a Node HTTP server. The embedded bundle is a single script that exposes a render function. No polyfills were needed for any framework, but each needs specific build settings: React must alias `react-dom/server` to an internal file (`react-dom-server-legacy.browser.production.js`), which has to be re-tested on every React update; Vue and Svelte need an SSR build targeting `webworker`, and Svelte additionally needs the `worker` resolve condition.

**Which QuickJS.** Bellard's is cheaper per render (quickjs-ng costs 20–45% more CPU) but leaks with Vue and builds with a Makefile. quickjs-ng is leak-free here, builds with CMake and MSVC, and releases every two months, but changes its API and bytecode format between releases. Starting with quickjs-ng at a pinned version is the lower-risk choice; that is a judgment, not a measurement.

**What it costs to own.** No .NET binding for QuickJS on NuGet is production-grade (the research found them stale, Windows-only, hobby projects or tied to another framework), so the package ships its own C shim of about 100 lines and native binaries for every supported platform: Linux glibc and musl, macOS, Windows, x64 and arm64. P/Invoke through `LibraryImport` should be Native AOT compatible, but that was not tested. A crash or runaway allocation in a native engine takes the ASP.NET Core process down with it; a sidecar crash does not.

## 7. Not measured, and limits

- All numbers come from one loaded machine. The absolute figures need a rerun on a quiet one; `run-matrix.sh` takes about 29 minutes.
- The fixture is two small pages. Real apps have deeper component trees, lazy page loading and async components; none were tested.
- Only Linux x64 was built. Windows, macOS, arm64 and musl builds, and a Native AOT publish of the P/Invoke path, are untested.
- Not run: Node flags such as `--max-semi-space-size` (the research found +20–27% reported for a general workload), a Unix-socket transport, early head flush, render-behind, prewarm, Server GC for engines other than Jint.
- The PGO profile was trained on React only and not tried on Vue or Svelte.
- The repo's hosting probe on this machine was too noisy to use for end-to-end figures: its own A/A row differs by 40% (5,519 against 3,305 req/s). Only its Node-process figure (668 µs per 25-row render) is quoted above, because it agrees with the harness.
- The cause of the Bellard QuickJS leak with Vue is unknown. It could be in QuickJS, in Vue's server renderer, or in how the bridge drains jobs.
- No Inertia adapter in any language ships an embedded engine (Laravel, Go and Phoenix all call a Node process), and nobody has published React-on-QuickJS SSR figures, so there is no outside result to compare with.

## 8. Reproduce

From `benchmarks/ssr-engines/` (see [`RUNBOOK.md`](../benchmarks/ssr-engines/RUNBOOK.md) for prerequisites and every option):

```sh
./build-native.sh && ./build-native.sh pgo
(cd clients/react && npm ci && npm run build)   # same for clients/vue and clients/svelte
dotnet build harness -c Release
./smoke.sh                                      # about 2 minutes; every engine, every page, output parity
./run-matrix.sh                                 # React, about 29 minutes
./run-tuning.sh                                 # QuickJS builds and GC settings, about 7 minutes
FRAMEWORKS="vue svelte" PAGES="todos-25" ./run-matrix.sh
python3 summarize.py results/*.jsonl > results/summary.md
```

Results from this session are in `benchmarks/ssr-engines/results/`: `summary.md` (every table), `matrix-20261204T162411Z.md` (React), `matrix-20261204T170411Z.md` (Vue and Svelte), `tuning-20261204T165342Z.md` and `hosting-ssr-local.md`.

Key sources for the engine research (bench-v8 scores, release notes, the NuGet binding survey, prior art in other frameworks): [bellard.org/quickjs](https://bellard.org/quickjs/), [quickjs-ng releases](https://github.com/quickjs-ng/quickjs/releases), [js-engine-benchmark](https://github.com/ahaoboy/js-engine-benchmark), [ClearScript](https://github.com/microsoft/ClearScript), [Jint](https://github.com/sebastienros/jint) and the [Inertia v3 SSR docs](https://inertiajs.com/docs/v3/advanced/server-side-rendering).
