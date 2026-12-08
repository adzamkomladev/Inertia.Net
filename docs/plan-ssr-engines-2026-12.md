# SSR engine plan and recommended roadmap

8 December 2026 · Linux x64 preview · Applies to Inertia.Net, MVC and FastEndpoints

## Decision

Keep QuickJS as the low-memory embedded option and Node as the compatibility option. Develop direct V8 as an **opt-in** package for applications that spend substantial time rendering uncached pages. Start with one worker and a configurable 128 MiB heap budget per isolate. Keep existing engine defaults unchanged. Do not commit to a release until we can load V8 in a normal .NET app and recover from runaway renders.

The first two work items can proceed independently. Resolve packaging before investing in a public API. Improve the benchmark and .NET baseline regardless of whether V8 ships.

| Choice | Recommended use | What we still need to learn |
|---|---|---|
| QuickJS | Small containers, cache-heavy sites, modest uncached load | Measure real cache hit rates, misses and large props under fixed load. Preserve existing recycling and memory controls. |
| Direct V8 | High uncached throughput with a trusted, self-contained JS bundle | Prove ordinary deployment, worker recovery, sustained memory and an update path for native binaries. |
| Node | Apps depending on Node APIs, modules or process isolation | Keep as the HTTP reference. Include the child processes in deployment costs. |
| Bun | Optional alternative sidecar | Reproduce the earlier connection failures with normal health probes during a long run before recommending it. |
| ClearScript | Benchmark control | Defer package work. Reconsider only if direct embedding is impractical and trimming, AOT startup and shutdown failures are resolved. |
| Native AOT | Preferred .NET build to evaluate for memory-sensitive deployments | Keep JIT fully supported. Native AOT compiles the host. V8 still compiles JS and requires a compatible execution environment. |

## Evidence that changed the plan

[HTTP results and method](../benchmarks/ssr-memory-results/README.md) · [All tables](../benchmarks/ssr-memory-results/tables.md) · [Dark-mode comparison](../benchmarks/ssr-memory-results/comparison.html) · [Gateway results](../benchmarks/native-v8-results/README.md) · [Laravel Rust PR #838](https://github.com/laravel/rust-framework/pull/838)

The first study verified 810 gateway rounds across five engines. The second verified 324 HTTP rounds, including SSR off and three direct V8 profiles. Each cell below gives **peak RSS / successful HTTP requests per second** on Vue Home. Our memory unit is MiB. The Rust author reports MB.

| Host and renderer | 1 worker | 4 workers | 10 workers |
|---|---:|---:|---:|
| Native AOT, SSR off | 115.5 / 127,449 | 59.6 / 104,096 | 115.5 / 171,786 |
| Native AOT, QuickJS | 128.0 / 1,968 | 109.3 / 5,105 | 234.4 / 7,413 |
| Native AOT, ClearScript | 281.5 / 7,334 | 420.2 / 12,553 | 911.9 / 21,545 |
| Native AOT, original V8 | 262.1 / 13,290 | 548.1 / 18,016 | 1,231.3 / 32,181 |
| Native AOT, V8 128 | 187.7 / 13,343 | 262.0 / 17,682 | 570.7 / 32,152 |
| Native AOT, V8 compact | 184.0 / 12,881 | 244.4 / 17,475 | 535.4 / 31,563 |
| JIT, V8 128 | 240.4 / 14,158 | 313.6 / 17,673 | 615.4 / 31,615 |
| Laravel Rust, V8 | 124 / 4,971 | Unpublished | 449 / 9,754 |

- **V8 heap growth explains much of the Vue cost.** Over 20,000 native-only renders, the median sampled physical heap peaked at 108.9 MiB with defaults, 41.1 MiB with 128 and 37.1 MiB with compact. About 2.7 MiB remained after collection in each case. This supports temporary allocation pressure. Long-term retention remains an open question.
- **Use 128 as the reference.** Vue peak dropped 24–54% across JIT and Native AOT with throughput changes from −1.9% to +3.1%. Compact additionally requests a 4 MiB young generation. It saved another 3.7–35.3 MiB on Vue and changed the effective heap limit. Keep it experimental. React and Svelte did not show the same response to 128.
- **Measure host and engine separately.** One Vue V8 128 worker added 18.1 MiB ready and 74.2 MiB peak on JIT, versus 17.4 and 72.2 MiB on Native AOT. Native AOT saved 52.7 MiB of total peak, mostly in the host. QuickJS added 12.5 MiB peak on AOT and ClearScript added 166.0 MiB. Load deltas include changes in request rate and GC.
- **Avoid a universal worker count.** Each HTTP worker count ran on a different four-vCPU VM. Even SSR-off memory varied. In the earlier same-host gateway matrix, moving from four to ten direct V8 Native AOT workers delivered a median 1.00× throughput at 1.89× peak RSS. Start at one and size against measured latency, CPU and container memory.
- **Rust remains a reference.** The PR supplies a procedure and results, with no standalone load script, four-worker value or SSR-off baseline. The apps, bundles, OS and CPUs differ. We have not matched the published Vue peaks. Never compare our incremental memory to their whole process or claim a cross-machine speedup.

## Recommended sequence of pull requests

### 1. Prove deployment before product work

Build a small Linux x64 native bridge with a versioned C ABI and a pinned, reproducible V8 build. The current [launcher](../benchmarks/native-v8/bridge.cc) owns the process because the archive uses executable-local TLS. It loads hostfxr for JIT or a .NET shared library for Native AOT. An earlier static-link experiment crashed.

- Try a shared library built with compatible TLS and position-independent code. Evaluate static linking for Native AOT separately. Keep C++ exceptions and V8 handles inside the native boundary.
- Verify an ordinary framework-dependent app and a normal Native AOT executable on a clean machine. Include application startup, rendering, shutdown, missing native library and incompatible binary tests. Cover both target frameworks for packages and tests. Keep the benchmark and smoke app on .NET 10.
- Record stripped binary size, NuGet size, published app size, first render, build duration, licenses, upstream revision and how to rebuild for security updates.

**Decision** — Proceed to an embedded preview only if consumers can keep their normal .NET entry point and both deployment modes pass. Otherwise retain the launcher as a research tool, document the blocker and continue with QuickJS and Node. Avoid making every application carry V8.

### 2. Establish repeatable capacity and memory measurements

Restore separate workflow choices for the gateway matrix and HTTP study. Keep the current measurements reproducible by commit. Run all worker counts for a given workload sequentially on the same runner, rotate order, and keep a matched SSR-off control for each build mode. Record CPU model, quotas, runtime and engine versions, bundle hashes and every round.

| Question | Experiment | Decision it supports |
|---|---|---|
| What does .NET add? | Compare bare Kestrel, Inertia SSR off, an engine returning precomputed HTML through the gateway, then real SSR. Use identical payloads where possible. Run a common fixed request rate below saturation as well as maximum load. | Separate transport, adapter, managed allocations and engine cost before changing GC settings. |
| Can we reproduce the PR? | Keep Home, Release, oha with 64 clients, 3 s warm-up, 10 s measured, three fresh rounds, 100 ms RSS samples, medians, successful 200s and verified output. Add a real sample route and check a 404 separately. | Preserve the published reference alongside our results. A direct speed claim requires matching pages and hardware. |
| Which engine fits an app? | React, Vue and Svelte. Home, 25 and 100 todos. JIT and Native AOT. 1, 4 and 10 workers. SSR off, QuickJS, V8 128, Node, Bun and ClearScript. Retain original V8 and compact as tuning controls. | Publish throughput, p50/p95/p99, errors, fallback count, CPU/request, ready, typical and peak RSS, and matched deltas. |
| Is memory stable? | Record managed heap and allocation rate, GC pauses, V8 used and physical heap, external memory, process RSS, sidecar RSS and container memory. Add idle recovery, bursts and sustained load with changing props. | Check for retention and set container budgets. Distinguish shared pages and heap limits from total memory. |

Start with a Vue Home smoke run. Run the full matrix for release candidates and targeted comparisons for engine changes. Keep cache hits, misses and uncached results separate. Reject samples with incorrect HTML, unintended fallback, missing workers or failed teardown. Retain failed attempts and flag retries.

### 3. Make native execution recoverable

Reuse [ISsrEngine](../src/Inertia.Net/SsrEngine.cs), the existing per-mount lifecycle, gateway queue, cache, circuit breaker, health checks and metrics. Follow the [QuickJS engine](../src/Inertia.Net.Ssr.QuickJs/QuickJsEngine.cs) contract. Keep the existing embedded bundle format and UTF-8 page input. Avoid an extra unbounded queue.

- Initialize V8 once per process. Give each worker a dedicated thread, isolate, context and compiled render function. Test multiple mounts, independent bundles, concurrent hosts and disposal.
- Enforce startup and render deadlines inside V8. Handle queued cancellation, infinite loops, stuck promises, exceptions, rejected promises and malformed or oversized output. Protect pooled buffers until native access ends. Prevent a stale timeout from terminating the next request.
- Follow the PR's near-heap-limit strategy. Allow emergency headroom, terminate safely, discard the affected isolate and rebuild it before reuse. Bound repeated restarts and mark the engine unhealthy when recovery fails. A heap budget cannot prevent every native or process OOM.
- Verify Preferred mode falls back and Required mode fails as documented. Redact props and protect tenant boundaries. Test requests with alternating users, locales and errors. Treat application bundles as trusted code.

**Decision** — In child-process fault tests, each recoverable fault must leave the host alive, complete the caller within a bounded time and allow a subsequent valid render. Require clean shutdown and zero cross-request state leaks. A reproducible fatal failure blocks preview.

### 4. Tune the recovered engine

Compare V8 128 against one change at a time. First test servicing one nonblocking foreground task between renders. The local 128 profile fell from 41.1 to 35.6 MiB physical heap with that change. HTTP throughput, tail latency and request isolation remain unverified. Then evaluate compact, idle memory recovery and recycling under sustained load. Keep forced collections out of timed measurements.

Profile .NET allocations on the matched controls before attempting pooling, fewer copies or GC changes. Preserve source-generated serialization, cancellation and ownership rules. Check Vue allocation sites with diagnostic profiling outside timed runs. Test large pages close to the heap limit before recommending a smaller budget.

**Proposed acceptance criteria** — Adopt optional tuning only when repeat runs show a meaningful memory saving on the intended workload, no correctness or recovery regression, at most 5% lower throughput and at most 10% higher p99 versus 128. Repeat noisy comparisons. Prefer the simpler setting when results overlap.

### 5. Package a limited preview

If deployment and recovery pass, add an optional Inertia.Net.Ssr.V8 package using the existing internal engine registration. Propose UseV8 with BundlePath, Workers, a per-isolate heap budget in bytes and StartupTimeout. Reuse the gateway's render timeout and queue limits. Keep young-generation switches private until validated. Preserve QuickJS, Node, external HTTP and disabled SSR behavior.

Ship Linux x64 first with explicit support boundaries, clear diagnostics for unsupported platforms, third-party notices and a tested native update process. Include React, Vue and Svelte examples, memory sizing guidance, cache guidance, metrics for queue wait and worker replacement, and documented rollback to a tested renderer. Add package tests, XML docs, public API review, changelog and Native AOT smoke coverage.

### 6. Decide on stable release and platform expansion

Require clean Release build and tests, package installation on a fresh host, Native AOT smoke, byte-equivalent output, cancellation and failure tests, and a representative soak under constrained CPU and memory. Start with a 30-minute soak and repeat overnight before stable. Check that memory settles after warm-up, the app survives recoverable failures, and health probes work with production defaults. Publish failures, confidence limits and deployment costs alongside the benchmark results.

Roll out to a small share of traffic with a known-good renderer ready for rollback. Revert on crashes, output mismatch, unexpected fallback, growing memory or unacceptable p99. Expand to Linux arm64, Windows and macOS only as each target gains a reproducible build, CI coverage and an update owner. Keep Node available for workloads that require process isolation or Node APIs.

## What to do first

Open the deployment experiment and the matched-load benchmark as independent changes. At the first review, bring a normal .NET launch command for each mode, a clean-machine install result, a Vue memory breakdown at equal throughput and a list of unresolved recovery risks. Use those results to decide whether to fund the production bridge. No application migration is needed now.

## Preview implementation

- The Linux x64 shared library is built from pinned V8, ICU and Temporal inputs. Ubuntu 24.04 is the verified baseline and the library requires glibc 2.39. Clean JIT and Native AOT consumers used the packed dependency with their normal .NET entry points. [Native build and measurements](../eng/v8/README.md)
- The opt-in `UseV8` package uses the existing SSR gateway. Affected isolates are replaced after interruptions and heap-limit failures. The smoke suite checks startup and render failure behavior, request cancellation, separate mounts, clean teardown and render equivalence for all three frameworks. [Preview guide](embedded-v8-preview.md) · [Package verification](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48162917319)
- The package keeps the 128 MiB profile and one worker as defaults. Vue at four Native AOT workers reached 90% of ten-worker throughput on the same runner, using 249 MiB versus 493 MiB at peak. Foreground tasks lowered peak RSS, with a one-worker JIT throughput cost above the proposed threshold. [Package comparison](../benchmarks/ssr-memory-results/preview.md) · [Foreground experiment](../benchmarks/ssr-memory-results/foreground.md)
- The 30-minute Native AOT soak completed all 180,000 Vue responses in a container with two CPUs and a 512 MiB limit. Sampled RSS peaked at 120.4 MiB and stayed near 111 MiB over the five-minute idle period. This validates the preview against the constrained fixture. [Soak results and trace](../benchmarks/ssr-memory-results/soak.md)
- The matched-rate study completed 1,620 accepted runs. On Vue Home at 100 requests/s, one Native AOT worker added 17.2 MiB with QuickJS, 45.9 MiB with the V8 128 prototype and 127.7 MiB with ClearScript. Precomputed SSR through the gateway added 0.5 MiB. [Matched-rate comparison](../benchmarks/ssr-memory-results/matched.md)
- Managed sidecar health probes now use a separate connection pool. Node and Bun passed the post-fix HTTP verification in JIT and Native AOT with the normal five-second liveness checks. [Sidecar diagnostics](../benchmarks/ssr-memory-results/sidecars.md)
- The preview workflow produces a local NuGet feed and supports a constrained soak. Stable release and new runtime identifiers follow the rollout and support criteria above. [Preview workflow](../.github/workflows/v8-preview.yml)

## Deferred 24-hour soak

The 24-hour validation is a follow-up on a separate Linux machine. Keep the v1.13.0 package version, page mix, memory limit, CPU quota and target rate with the results. Use the published Native AOT smoke host to exercise Vue with changing props for 86,400 seconds and sample the following five minutes at idle. Run the shorter correctness smoke first, then use `--soak-only --soak-seconds 86400 --rate 100 --idle-seconds 300` with the soak runner. Preserve the RSS samples, final-window p99, achieved request rate, cgroup peak and any failed renders. [Smoke test instructions](../tests/Inertia.Net.V8Smoke/README.md)
