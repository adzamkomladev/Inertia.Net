# SSR benchmarks on .NET 10

## React SSR and cache prewarm

The [interactive SSR benchmarks](https://inertia-dotnet.temtem.dev/docs/ssr-benchmarks) compare the same React page across embedded V8 and QuickJS, managed Node.js and Bun, and separately launched Node.js and Bun sidecars. Choose the vCPU budget first. The first count is shared by the .NET app and **all** renderers. The second count is for the controller and load generator. Worker count is independent of CPU allocation.

| App + driver | Recorded configurations | Trials | Data |
|---|---|---:|---|
| 2 + 2 | Home (`/`), `/todos`, `/todos?perPage=100`, `/todos?perPage=1000`; 1/4/10 workers; JIT and Native AOT | 2,160 | [December 14, GitHub Actions](render-cache.csv) |
| 6 + 2 | Home (`/`), `/todos`, `/todos?perPage=100`, `/todos?perPage=1000`; 1/4/10 workers; JIT and Native AOT | 2,160 | [December 16–17, local Linux VM](render-cache-6-2.csv) |

Each recorded combination has three fresh-process rounds per renderer and cache mode. Compare settings within the same run. The two hosts and counting methods differ; these rows cannot measure the isolated benefit of adding four vCPUs.

The separate [mixed cache and warmup study](mixed-hit.md) checks first-visit
cache outcomes and distinguishes startup time from first-request latency.

The separate [worker sizing study](worker-sweep.md) covers 1/2/4/6/8/10 workers, fixed and adaptive embedded pools, and managed and sidecar HTTP endpoints. It records skipped arrivals, queueing, CPU and idle memory at scheduled request rates. Its results are separate from the interactive chart.

[Adaptive throughput](adaptive.md) follows each embedded pool as demand changes its actual worker count.

### Inertia.Net 1.14.0 results: 6 app + 2 driver

The 2,160 accepted trials recorded **104,019,034 successful responses** in the timed windows. Each route has 540 trials. The initial 90 trials measured 25 todos with four workers and Native AOT; the remaining 2,070 used the same binaries and CPU allocation. Two attempts on the 1,000-row route failed validation: a QuickJS timeout during uncached Native AOT load and missing first-visit HTML with managed Bun on JIT, prewarming and render-behind. Both used one worker. Fresh-process retries passed with unchanged settings. The CSV excludes the rejected attempts.

The table below shows the **25-todo, four-worker, Native AOT** subset (22,853 bytes per full page). Each value is the median across three rounds. The first two columns compare an empty HTML cache with the same cache populated at startup. The last two measure sustained load after the sequential visits.

| Renderer | First visit, empty (ms) | First visit, prewarmed (ms) | No cache (req/s) | Prewarmed (req/s) |
|---|---:|---:|---:|---:|
| V8 embedded | 25.16 | 3.27 | 6,177.0 | 18,318.6 |
| QuickJS embedded | 16.30 | 3.51 | 493.8 | 17,556.0 |
| Node.js sidecar | 25.29 | 2.90 | 3,508.2 | 14,849.0 |
| Bun sidecar | 26.25 | 3.09 | 2,927.0 | 16,889.2 |
| Node.js managed | 28.09 | 2.73 | 3,585.2 | 14,703.8 |
| Bun managed | 30.72 | 2.07 | 3,126.0 | 15,201.4 |

A render hit skips the JavaScript engine. Differences between cached rows are not measures of engine speed. This run measures startup prewarming, not the cost of recurring renewal or adaptive scaling.

### Measurement conditions

| CSV `cache` | HTML cache | Prewarm | Render-behind | First public response |
|---|---|---|---|---|
| `off` | Off | Off | Off | Fresh SSR HTML |
| `cached` | On | Off | Off | Fresh SSR HTML |
| `prewarmed` | On | On | Off | Cached HTML |
| `behind` | On | Off | On | Client shell with page data |
| `prewarmed-behind` | On | On | On | Cached HTML |

All five use `SsrMode.Preferred`. `Required` would prevent render-behind on a miss. Caching uses the in-memory store for one hour with no stale period. Prewarm targets the exact measured URL. In the combined case it fills the cache before the first timed visit, so render-behind has nothing to do. These are independent measurements, not estimates.

The [December 14, 2026 run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49328529766) used Ubuntu 26.04 x64 runners with four vCPUs, .NET 10, Node.js 26.15.0 and Bun 1.4.4. CPU models varied across runners.

The 6+2 run used [Inertia.Net 1.14.0 (f325a93)](https://github.com/adzamkomladev/Inertia.Net/commit/f325a9316d2fd0ac3faed26c4f81a73aea683017) with the benchmark changes here, Linux x64 (AMD EPYC VM, kernel 6.8.0-155-generic), SDK 11.0.101, .NET 10.0.16, workstation GC, Node.js 26.15.0, Bun 1.4.5, React 19.3.1 and Inertia React 3.11.0. It used the Linux x64 native libraries from the 1.14.0 V8 and QuickJS packages. The shared `embedded.js` SHA-256 was `ec933b6b50e8b1d6d48ea62b7cadbf508f4c692ecfb78a30e71d7a2a8f0b1a01`. Affinity was 0–5 for app and renderers, 6–7 for controller and driver. Affinity is not a reservation of hypervisor time.

[Chart medians](../../docs/Inertia.Net.Docs/ClientApp/lib/generated-ssr-benchmarks.json) · [Related SPA, worker-scaling and cache experiments](../../docs/evidence/perf-2026-12-16/README.md)

### Refresh the site from GitHub Actions

Dispatch the [SSR benchmark workflow](../../.github/workflows/ssr-benchmark.yml) with **3 rounds**, `app_vcpus` and `driver_vcpus` (defaults 2 and 2). The requested split must fit the runner. Use a larger runner or the local command below for 6+2. Each route and round runs on its own Linux x64 runner. A job measures 180 configurations (6 renderers × 2 builds × 3 worker counts × 5 settings). The combined artifact contains 2,160 trials and a runner report. Use a new download directory for each run:

```sh
gh run download RUN_ID -n render-cache -D artifacts/ssr-RUN_ID
```

Check `runner.txt` and the CPU columns. Keep the original data when adding another split. Copy the new CSV into this folder under its own name and declare the split, paths, workers and builds in `MATRICES` in `render-cache-docs.py`. For a replacement, archive the previous raw file and update the run links, timing method and hardware notes. Then regenerate:

```sh
python3 benchmarks/ssr-memory-results/render-cache-docs.py
(cd docs/Inertia.Net.Docs && bun install --frozen-lockfile && bun run build)
```

Commit the CSV and generated chart JSON with the updated guide, navigation, search and `llms` files. The generator rejects mismatched CPU splits, missing configurations, duplicate or incomplete rounds, invalid timings and inconsistent response sizes. Only the original `render-cache.csv` lacks CPU columns. Its verified historical split is 2+2.

### Run locally

Run on Linux x64 with .NET 10 ASP.NET Core, the SDK from `global.json`, Python 3, Node.js, Bun and `taskset`. Stage the Linux x64 native libraries in `artifacts/native/linux-x64` using [the QuickJS build](../../eng/quickjs/build-native.sh) and [the V8 build](../../eng/v8/build-native.sh), or copy the shared libraries from the corresponding NuGet packages. From the repository root:

```sh
(cd tests/Inertia.Net.HostingProbe/ClientApp &&
  npm ci &&
  npm run build &&
  npm exec vite -- build --mode embedded-ssr)
dotnet publish tests/Inertia.Net.HostingProbe -c Release -warnaserror \
  -p:HostingProbeEmbeddedSsr=true -o artifacts/ssr-matrix/jit
dotnet publish tests/Inertia.Net.HostingProbe -c Release -warnaserror \
  -p:HostingProbeEmbeddedSsr=true -p:HostingProbeAot=true -r linux-x64 -o artifacts/ssr-matrix/aot
python3 benchmarks/ssr-memory-results/render-cache.py \
  artifacts/ssr-matrix/jit/Inertia.Net.HostingProbe.dll \
  artifacts/ssr-matrix/aot/Inertia.Net.HostingProbe \
  artifacts/ssr-matrix/render-cache-6-2.csv \
  --app-vcpus 6 --driver-vcpus 2 --rounds 3
```

Specify both counts as positive integers, or omit both to split the allowed CPUs in half (the driver gets any remainder). The runner selects disjoint sets from the process's allowed CPU list and leaves extra CPUs unused. It refuses to oversubscribe. It verifies the controller, load driver, .NET host and renderer processes. Run one configuration at a time per machine.

The command runs 2,160 trials: four routes × three worker counts × two builds × six renderers × five cache modes × three rounds. For a smaller diagnostic run, add `--workload /todos --workers 4 --build aot` and write to a different file. That subset is not a full chart refresh. `--workers 1 2 4 6 8 10` runs an extended sweep. Use `--seconds 30` for longer load windows. `--build aot` still needs the JIT DLL for the load driver. GitHub Actions uses `--first-round N --rounds 1` to split rounds and `merge-render-cache.py` to combine them. The order reverses on even rounds. Keep all rounds for a chart refresh.

### What each trial measures

1. Start a new app. Embedded engines use one thread per worker, managed HTTP renderers one child per worker, and external sidecars one prestarted process per worker. Runner hardware can vary between routes and rounds.
2. Record `ready_ms` and `ready_mib` after the metrics endpoint responds and any prewarm finishes. This includes managed startup but excludes launching external sidecars.
3. Time the first public document request (`first_ms`, `first_bytes`). For render-behind alone, verify the shell and deferred outcome, wait for the asynchronous render and confirm the cache hit with an untimed request. This wait is outside `first_ms`. `bytes` always describes the full SSR document.
4. Time seven repeat visits (`repeat_p50_ms`). Check for identical HTML, correct table row counts and the expected counts of renders, cache hits and deferred responses. Errors and unexpected fallbacks fail the job. `peak_mib` combines process RSS samples every 50 ms from app launch through these visits.
5. Measure `rps` with sixteen keep-alive connections, two seconds of warmup and at least five measured seconds, extending slow trials to target 40 completions. The gateway allows as many active renders as workers and a 30-second queue wait. Every uncached request renders; every cached request must hit. The charts keep the four cached configurations separate. Small throughput differences between them are not evidence that different work happens on a hit.

The current driver counts successful responses **completed** in the measurement window, including requests already in flight at its start and excluding drain. `completed / seconds` gives `rps` to rounding. `load_p50_ms`, `load_p95_ms` and `load_p99_ms` use the full duration of those requests. All responses including warmup and drain are counted separately to check the server's outcome counters. The December 14 driver excluded requests started before the window, omitting up to 16 successes per trial. [Slow-page diagnostics](../../docs/plan-ssr-auto-prewarm-2026-12.md#a-throughput-counting-issue) explain why the historical numbers are left intact.

The [v1.13.2 fixed-rate results](https://github.com/adzamkomladev/Inertia.Net/blob/v1.13.2/benchmarks/ssr-memory-results/render-cache.csv) for Home and 25 Todos measured uncached SSR at 50 requests/s. The expanded run uses sequential visits on all four URLs so the slowest renderer can render all 1,000 rows without queueing, then measures throughput under load in the same app process.

## Earlier benchmarks

The [packaged V8 preview comparison](preview.md) measures the normal .NET host against the launcher prototype on all three frameworks.
The [constrained Vue soak](soak.md) records 30 minutes of Native AOT rendering and five subsequent idle minutes.
The [matched-rate comparison](matched.md) holds throughput steady across bare Kestrel, SSR off, precomputed HTML and the real engines. The [sidecar diagnostics](sidecars.md) document the Bun health-probe issue and its verification.

[Interactive comparison with dark mode](comparison.html) · [All nine tables](tables.md) · [Summary](summary.csv) · [324 rounds](rounds.csv) · [GitHub Actions](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48139776171)

Follow-up study on one runner applies the 128 MiB profile and compares the effect of servicing V8 foreground tasks. [Foreground task results](foreground.md)

**Use the 128 MiB V8 profile as the starting point for a production prototype.** On Vue it reduced peak RSS by 24–54% across six matched comparisons. Throughput changed by −1.9% to +3.1%. The compact profile saved another 3.7–35.3 MiB per process versus 128, at a small throughput cost. QuickJS had the smallest Vue footprint. Keep the memory limit configurable and implement near-limit termination and worker replacement before shipping.

## Native AOT compared with the published Rust results

Each cell shows peak RSS, successful requests per second and p99 latency. Inertia.Net reports MiB and the PR reports MB. The machines and page implementations differ, so these figures cannot establish a cross-framework speed ranking.

| Vue, HTTP GET / | 1 worker | 4 workers | 10 workers |
|---|---:|---:|---:|
| Direct V8 default | 262.1 · 13,290 · 16.03 ms | 548.1 · 18,016 · 11.14 ms | 1,231.3 · 32,181 · 6.62 ms |
| Direct V8 128 | 187.7 · 13,343 · 16.50 ms | 262.0 · 17,682 · 7.68 ms | 570.7 · 32,152 · 5.49 ms |
| Direct V8 compact | 184.0 · 12,881 · 14.96 ms | 244.4 · 17,475 · 7.11 ms | 535.4 · 31,563 · 5.19 ms |
| [Laravel Rust V8](https://github.com/laravel/rust-framework/pull/838) | 124 · 4,971 · 78 ms | Unpublished | 449 · 9,754 · 36 ms |

Even compact exceeds the published Vue peaks. The PR provides no SSR-off measurement, so we cannot attribute the remaining gap to .NET. Our 10-worker Native AOT process used 115.5 MiB under load with SSR off. Compact added 419.9 MiB. Comparing that increment to the Rust whole-process figure would hide our host cost.

## What one Vue worker adds

All values are MiB above the corresponding SSR-off process except the baseline row, which shows absolute RSS.

| Engine | JIT ready | JIT typical | JIT peak | AOT ready | AOT typical | AOT peak |
|---|---:|---:|---:|---:|---:|---:|
| SSR off, absolute | 70.9 | 165.9 | 166.2 | 36.5 | 115.5 | 115.5 |
| QuickJS | +7.0 | −14.6 | +16.6 | +6.0 | −12.4 | +12.5 |
| ClearScript | +78.0 | +162.8 | +163.0 | +87.1 | +166.0 | +166.0 |
| V8 default | +17.9 | +139.8 | +149.4 | +17.4 | +141.7 | +146.6 |
| V8 128 | +18.1 | +68.7 | +74.2 | +17.4 | +70.4 | +72.2 |
| V8 compact | +18.0 | +64.8 | +70.3 | +17.3 | +66.0 | +68.5 |

The negative typical deltas for QuickJS illustrate the effect of load. Native AOT handled about 127,449 req/s with SSR off and 1,968 with QuickJS. A slower endpoint can allocate less per second even when it adds an engine. The ready delta is the cleaner estimate of startup cost. Native AOT saved 52.7 MiB of total peak versus JIT for one Vue V8 128 worker. Only 2.0 MiB of that difference was in the incremental peak.

All runners had four logical CPUs and 15 GiB RAM, with different CPU models. Vue ran on Xeon 8573C, 8370C and 6975P-C for 1, 4 and 10 workers. The AOT baseline peaked at 115.5, 59.6 and 115.5 MiB respectively even though SSR off starts no workers. Compare engines within a runner. Avoid treating differences across runners as precise per-worker costs.

## Why Vue grows

The [native probe](../native-v8/bridge.cc) removes .NET, Kestrel and the load generator. Over 4,000 renders with two diagnostic collections, the largest [sampled physical V8 heap](heap.csv) was 27.3 MiB for Vue, 6.7 MiB for React and 4.6 MiB for Svelte with default settings. After collection at 2,000 and 4,000 renders Vue used 1.96 and 1.97 MiB. Vue's bundle is only 4% larger than React's here.

A [longer local Linux probe](vue-long.csv) repeated 20,000 Vue renders three times per setting with a single forced collection at the end. Median peak physical heap fell from 108.9 MiB to 41.1 MiB with the 128 profile and 37.1 MiB with compact. All three retained about 2.7 MiB after collection. This supports transient allocation and heap expansion as a major cause. It does not establish which Vue functions allocate most or rule out slow retention.

The same local test with one nonblocking V8 foreground task serviced before each render reduced those medians to 62.9, 35.6 and 34.6 MiB. This was a separate diagnostic. The HTTP results use no message pumping. To reproduce it, change the diagnostic loop to 20,000 iterations, collect only at the end, keep the platform pointer from bench_init and call v8::platform::PumpMessageLoop(platform, iso) before bench_render. Check HTTP throughput and latency before adopting that change.

The 128 profile had little effect on Svelte or on multi-worker React, which put less pressure on the default heap in these fixtures. Keep the [earlier direct gateway results](../native-v8-results/README.md) separate. That test measured render calls, stored timings in the host and omitted Kestrel.

## How closely this follows Laravel Rust

[PR #838](https://github.com/laravel/rust-framework/pull/838) contains the [V8 implementation](https://github.com/laravel/rust-framework/pull/838/files) and its tests. The description gives the benchmark command and procedure. Neither the changed files nor the PR conversation supplied a load-test script. We implemented the published procedure in [http_memory.py](../native-v8/http_memory.py).

| Setting | Laravel Rust | Inertia.Net |
|---|---|---|
| Target | Starter home page over HTTP | Kestrel serving the checked-in Home page on loopback |
| Load | oha, 64 clients, warm for 3 s, measure for 10 s | Same, oha 1.17.0 |
| Repetition | Median of three fresh Release runs | Same, rotating engine order between rounds |
| Memory | Sample process RSS every 100 ms | Same cadence, Linux /proc/pid/statm, excluding oha |
| Checks | HTTP 200 and expected page size | HTTP 200, aggregate bytes, golden head and body on every SSR request |
| Isolates | 1 and 10 | 1, 4 and 10 |
| Hardware | M1 Max, 10 cores, 32 GB, macOS, concurrent builds | GitHub-hosted Ubuntu 24.04 x64, one VM per framework and worker count |
| JS bundle bytes, React / Vue / Svelte | 1,653,530 / 531,148 / 389,902 | 459,066 / 479,194 / 300,807 |

Our endpoint reads a fixed page JSON once and renders through the actual SSR gateway for every request. It writes a minimal HTML document. SSR off serves a client-rendered shell with that page JSON. This measures a lean .NET app, excluding database work, application middleware and per-request prop creation. Rust's reported 2,958 Vue HTML bytes cover both home and 404. The author gives no separate size for home. There is no matching Flux UI fixture here.

Ready RSS is sampled after server startup before the first request. Typical RSS is the median during the timed window. Peak is the maximum sampled in that window, so brief spikes can be missed. Each column uses the median of three rounds. Extra RSS subtracts the matching SSR-off median. It includes engine code, threads, JS heap, native allocations and changes to .NET allocation and GC behavior at each setup's achieved throughput. Separate Native AOT publishes keep ClearScript and direct V8 out of the baseline. The direct build uses a native launcher and a .NET shared library. ClearScript AOT roots its assemblies and allows trimming warnings. This is an experimental comparison.

The PR initializes each isolate with a 128 MiB heap budget and explicit microtasks. Our original bridge already used explicit microtasks. V8 128 sets the corresponding C++ resource constraint. V8 compact additionally requests a 4 MiB young generation, changing the effective heap limit. Neither is a process RSS cap. The PR also handles near-limit failures and replaces workers. This trusted-fixture probe lacks that recovery logic. Do not ship its limit handling unchanged.

## Repeat the measurement

Build the [Linux probe](../native-v8/README.md#run) with the same pinned dependencies as the [workflow](../../.github/workflows/native-v8-benchmark.yml). Install oha 1.17.0 on PATH. From benchmarks/native-v8 run the following for Vue at one worker. The runner includes both .NET modes and all six configurations.

```sh
python3 -u http_memory.py vue 1 > linux.csv
fixtures=../../tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures
BENCH_HEAP=rust ./bench-v8 --heap "$fixtures/vue/embedded.js" "$fixtures/pages/home.json"
```

Use react, vue or svelte and 1, 4 or 10 workers. For the heap probe, unset BENCH_HEAP for defaults or set it to small for compact. The diagnostic checks output consistency and samples V8 every 100 renders. It calls LowMemoryNotification at 2,000 and 4,000 renders. The HTTP tests never force collection.
