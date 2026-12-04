# SSR engine benchmark: runbook

Research harness for one question: what does it cost to render an Inertia page **in-process** (QuickJS, quickjs-ng, Jint,
ClearScript V8) compared with today's **Node/Bun sidecar** over loopback HTTP? Nothing here is part of the shipped packages,
and nothing in `src/` is used at run time.

Every run renders **one page object** with **one engine/variant** on **T dedicated worker threads**, and prints **one JSON line**.
Every render's output is checked against a golden output produced by the stock Node sidecar.

## Layout

| Path | What it is |
|---|---|
| `clients/react/` | The hosting probe's React pages (`tests/Inertia.Net.HostingProbe/ClientApp`, copied), the stock sidecar entry `src/ssr.jsx`, and the embedded entry `src/embedded.jsx` with `vite.embedded.config.js` |
| `clients/vue/`, `clients/svelte/` | The same two pages and the same markup in Vue 3 and Svelte 5, with the same two entries |
| `dist/<framework>/ssr.mjs`, `embedded.js` | Build outputs. `ssr.mjs` is the stock Inertia render server. `embedded.js` is an IIFE that defines `globalThis.renderInertiaPage(json) -> Promise<string>` |
| `pages/*.json` | Exact page objects the probe sends to its renderer: `home`, `todos-10`, `todos-25`, `todos-100`. Regenerate with `make-pages.sh` |
| `pages/golden/<framework>/*.html` | Normalized Node sidecar output, which every run must match (`golden` command) |
| `native/bridge.c`, `build-native.sh` | C bridge plus a script that builds `native/out/libqjs-bellard.so` (QuickJS 2026-06-04) and `libqjs-ng.so` (quickjs-ng v0.18.0) with `-O2` from pinned, checksummed sources, plus the compiler variants and PGO builds (see "QuickJS tuning") |
| `harness/` | The .NET 10 console harness (`SsrEngines.csproj`, `Program.cs`) |
| `direct.mjs` | `embedded.js` rendered in-process under `node` or `bun`, without HTTP |
| `summarize.py` | Builds markdown tables from `results/*.jsonl` |
| `smoke.sh`, `run-matrix.sh`, `run-tuning.sh` | The smoke test (about 2 minutes), the full matrix (about 29 minutes) and the QuickJS tuning sweep (about 7 minutes) |
| `Directory.Build.props`, `Directory.Packages.props` | Stubs that stop the repository's MSBuild settings (multi-targeting, warnings as errors, central package versions) from applying |

## Prerequisites

You need Linux x64 with:

- the .NET SDK from the repo's `global.json` (11.0.100; the harness targets net10.0)
- `node` (tested with 26.14) and `bun` (tested with 1.4.5)
- `gcc` (or `CC=clang`), `python3`, `curl` and `taskset` (from util-linux)
- network access for the first build (npm, NuGet: Jint 4.18.2 and ClearScript 7.5.1.1, and the QuickJS tarballs)

## Build

Run from `benchmarks/ssr-engines/`:

```sh
./build-native.sh                                    # under 1 min on 8 CPUs; baseline + compiler-variant QuickJS libraries
(cd clients/react && npm ci && npm run build)        # dist/react/ssr.mjs + embedded.js
(cd clients/vue && npm ci && npm run build)          # optional (framework comparison)
(cd clients/svelte && npm ci && npm run build)       # optional
dotnet build harness -c Release
./build-native.sh pgo                                # ~4 min: PGO builds, trained with the harness on React (optional)
H="dotnet harness/bin/Release/net10.0/linux-x64/SsrEngines.dll"
for f in react vue svelte; do $H golden --framework $f; done   # golden output from `node dist/<f>/ssr.mjs`
```

Call the harness with `dotnet <dll>`. The apphost may not find a runtime installed outside the default location.

`pages/*.json` is already included. To regenerate it from the probe, run `./make-pages.sh`. It builds the probe into
`.build/probe`, starts it with `PROBE_MODE=ssr PROBE_SSR=off`, and fetches each URL with `X-Inertia: true` and
`X-Inertia-Version: 1`. This JSON response is the same page object that the gateway POSTs to `/render`.

## Smoke test (about 2 minutes)

```sh
./smoke.sh
```

For every built framework, every page and every engine/variant (`quickjs`, `quickjs-ng`: `reuse`, `fresh-bytecode` and
`fresh-source`; `jint` and `v8`: `reuse` and `fresh`; `sidecar`: `node` and `bun`; `direct.mjs` under node and bun), it
starts a fresh process, initializes the engine, renders once and checks parity. Then it runs a 2-thread QuickJS run, a
2-instance Node sidecar run, a 2-thread `direct.mjs` run, one cold-start sample and a short leak check per framework,
then one render with every native build in `native/out/`, the GC knobs, and `--raw-output` on QuickJS, V8 and Jint. It
stops at the first failure. Output
goes to `.build/smoke.jsonl` and `.build/smoke.md`, with stderr in `.build/smoke.log`.

## Full matrix (about 29 minutes)

```sh
./run-matrix.sh
```

**Per cell:** 1 s of warmup, then 3 s of measurement, three repeats in A-B-C…C-B-A-A-B-C order. There are 35 cells per page
across the pages `home`, `todos-25` and `todos-100`, for 315 runs at about 4.7 s each including process start (about 25
minutes). After each repeat, it takes 3 cold-start samples of `todos-25` for `quickjs`, `quickjs-ng`, `jint` and `v8`
(`reuse`), and for the Node and Bun sidecars (about 1.5 minutes in all). At the end it runs the **leak check** once (about
2 minutes): `leak` with checkpoints 1,000 and 5,000 renders of `todos-25`, for every built framework (override with
`LEAK_FRAMEWORKS`) on `quickjs` and `quickjs-ng` `reuse`.

| Cells per page | Threads |
|---|---|
| quickjs, quickjs-ng: reuse, fresh-bytecode; jint, v8: reuse, fresh | 1, 8 |
| sidecar node ×1 instance, sidecar node ×1 **A/A repeat** (`tag: A/A`), sidecar bun ×1 | 1, 8 concurrent callers |
| sidecar node ×1 with `DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0` on the driver (`tag: spin0`; see "Sidecar driver CPU") | 1, 8 |
| direct node, direct bun | 1, 8 worker_threads |
| quickjs reuse, quickjs-ng reuse | 2, 4 |
| quickjs, quickjs-ng: fresh-source (control from the earlier experiment) | 1 |
| sidecar node ×4 instances | 8 callers |

**Pinning** (environment variables; the defaults suit 8 logical CPUs):

- `ENGINE_CPUS=0-7` covers the whole process for in-process runs (embedded engines and `direct.mjs`).
- `SIDECAR_CPUS=0-5` covers the node/bun processes. They are launched as `taskset -c $SIDECAR_CPUS node ssr.mjs`.
- `DRIVER_CPUS=6-7` keeps the .NET harness that drives a sidecar on CPUs of its own.

Both sides therefore get all 8 CPUs, and the sidecar's server and client do not compete with each other.

**Other knobs:**

- `WARMUP`, `MEASURE`, `REPEATS`, `COLD_SAMPLES`, `PAGES`
- `NODE_ARGS`, for example `NODE_ARGS=--max-semi-space-size=64` (applies to the node sidecar only)
- `FRAMEWORKS`. The default is `react`. For the framework comparison, run
  `FRAMEWORKS="vue svelte" PAGES="todos-25 todos-100" ./run-matrix.sh` as well, which takes about 35 minutes. Use
  `PAGES=todos-25` for about 17 minutes.

**Output:**

- `results/matrix-<UTC>.jsonl`, one line per run
- `results/matrix-<UTC>.log`, which holds stderr and the progress lines
- `results/matrix-<UTC>.md`, the summarize tables

A failed cell is logged as `FAILED:` and the script continues. The harness still writes a row for it (`"status":"error"`,
with `error`, `renders_total` and the engine heap growth per render), which `summarize.py` lists under "Failed runs". A
Bellard QuickJS + Vue `reuse` cell, for example, is recorded with its heap growth even if a long run reaches the memory
limit. If any cell fails, the script exits non-zero at the end.
`python3 summarize.py [files…]` re-summarizes; with no arguments it reads `results/*.jsonl`.

## Single runs

```sh
$H run   --engine quickjs --variant reuse --page todos-25 --threads 8 --warmup 2 --measure 5
$H run   --engine sidecar --variant node --instances 4 --threads 8 --page todos-100 --exe-args "--max-semi-space-size=64"
$H first --engine v8 --variant fresh --page home          # init + one render, one thread
$H cold  --engine jint --variant reuse --page todos-25 --samples 5
$H leak  --framework vue --engine quickjs --variant reuse --page todos-25 --checkpoints 1000,5000
$H run   --engine quickjs --variant reuse --page todos-25 --lib libqjs-bellard-gcc-O3-pgo.so --gc-threshold -1 --gc-every 50
node direct.mjs --page todos-25 --threads 8 --warmup 2 --measure 5
bun  direct.mjs --page todos-25
```

| Option | Values |
|---|---|
| `--engine` / `--variant` | `quickjs`, `quickjs-ng`: `reuse`, `fresh-bytecode`, `fresh-source`. `jint`, `v8`: `reuse`, `fresh`. `sidecar`: `node`, `bun` (the variant is the executable unless `--exe` is given) |
| `--framework` | `react` (the default), `vue` or `svelte` |
| `--threads` | Worker threads (embedded engines) or concurrent callers (sidecar) |
| `--instances`, `--port` | Sidecar processes on consecutive ports from `--port` (default 13800), each given its port in `INERTIA_SSR_PORT` |
| `--exe`, `--exe-args` | Sidecar executable and extra arguments placed before the bundle (space-separated) |
| `--timeout-ms` | Per-render deadline: QuickJS interrupt handler and Jint `TimeoutInterval` (default 5000) |
| `--mem-limit-mib` | QuickJS `JS_SetMemoryLimit` per runtime (default 512) |
| `--gc-every N` | QuickJS: `JS_RunGC` every N renders on each worker (default 0, meaning off) |
| `--gc-threshold B` | QuickJS: `JS_SetGCThreshold` in bytes, re-applied before every render; `-1` turns the automatic cycle collector off (combine with `--gc-every`). Default: the engine's own (256 KiB, then 1.5× the live heap after each collection) |
| `--lib F` | QuickJS: the native build to load, a file name in `native/out/` or a path (recorded as `extra.lib`) |
| `--raw-output 1` | Embedded engines: call `renderInertiaPageRaw`, which returns the normalized text instead of `JSON.stringify({head, body})`; sizes the JSON envelope's cost |
| `--checkpoints` | `leak` only: render counts at which to record the engine heap (default `1000,5000`) |
| `--max-samples` | Latency ring buffer per worker (default 400,000; pre-touched, 1.6 MB each) |
| `--tag` | Free-text label, kept in the line and shown by `summarize.py` |

Exit codes: 2 means a parity mismatch (the message shows the first differing character and its context), 3 means a render
or engine failure, and 64 means a usage or missing-file error.

## What the variants mean

- **quickjs / quickjs-ng `reuse`**: each worker thread owns one `JSRuntime` with one `JSContext`, loaded once from
  bytecode. This is the fair counterpart of a Node sidecar, which is also one long-lived context.
- **`fresh-bytecode`**: each worker owns one runtime. Every render creates a new context, loads the bytecode
  (`JS_ReadObject` then `JS_EvalFunction`), renders and frees the context. The bytecode is compiled once at startup
  (`JS_WriteObject`; `extra.bytecode_bytes`, `extra.bytecode_compile_ms`).
- **`fresh-source`**: the same, but it parses the 450 KB source on every render. This reproduces the earlier experiment.
- **jint `reuse`**: one `Engine` per worker, created from a shared `Prepared<Script>`. **`fresh`**: a new `Engine` per
  render from that prepared script.
- **v8 `reuse`**: one `V8ScriptEngine` (its own isolate) per worker. **`fresh`**: one `V8Runtime` per worker with the
  bundle compiled once (`V8Script`), and a new `V8ScriptEngine` per render.
- **sidecar**: N `node|bun dist/<f>/ssr.mjs` processes started as `SsrNodeProcess` starts them (`NODE_ENV=production`,
  `INERTIA_SSR_PORT`), with `/health` polled until ready. Then `POST /render` with the page's UTF-8 JSON
  (`application/json; charset=utf-8`), through an `HttpClient` over a `SocketsHttpHandler` configured like
  `SsrHttpTransport`. Each request goes to the instance with the fewest requests in flight. The T callers are plain async
  loops on the thread pool, as in the real gateway: `await SendAsync(…, ResponseHeadersRead)`, then the body is read into a
  pooled buffer that the caller keeps; it is decoded to a string only for the first and last parity checks. No thread
  blocks.
- **direct (`direct.mjs`)**: the same `embedded.js` evaluated once per `worker_thread` under node or bun, with
  `await renderInertiaPage(json)` in the loop. This separates engine cost from the HTTP transport.

## The JSON line

- **Latency:** `p50_us`, `p95_us`, `p99_us` and `mean_us` are per render on one worker, from renders started in the measure
  phase. `renders_per_s` is the total over all workers.
- **CPU:**
  - `cpu_us_per_render` is the process CPU (user + sys) during the measure phase, including the sidecar children, divided
    by the number of renders.
  - `cpu_self_us_per_render` and `cpu_child_us_per_render` split it between the harness and the sidecars, and the
    `*_sys_us_per_render` fields give their kernel-mode part. These come from `/proc/<pid>/stat` with 10 ms ticks, which
    is fine for measurements of 3 s or more.
- **Allocation:** `alloc_bytes_per_render` is managed allocation (`GC.GetTotalAllocatedBytes`) divided by renders. For the
  embedded engines it includes the output string (about 2 bytes per character of output); the sidecar reads into a pooled
  buffer (about 2.8 KB per request). `null` for `direct`.
- **RSS:**
  - `rss_before_init_mib`, `rss_after_init_mib`, `rss_after_warmup_mib` and `rss_after_mib` are the harness's `VmRSS` plus
    the sidecar children's.
  - `rss_peak_mib` is the sum of the processes' `VmHWM` values, so it is an upper bound.
  - `child_rss_after_mib` is the sidecars alone.
  - Shared pages are counted once per process.
- **Engine heap:** `engine_heap_after_init_mib` and `engine_heap_after_mib` are summed over workers. For QuickJS they are
  the runtime's `JS_ComputeMemoryUsage().malloc_size`, for V8 the used heap, and for direct the worker's `heapUsed`. Growth
  from init to after shows what `reuse` retains. `engine_heap_growth_bytes_per_render` divides it by every render,
  warmup included (`renders_total`).
- **Timing:** `compile_ms` is the once-per-process work: reading the bundle, compiling bytecode, preparing the Jint script
  or spawning the sidecar. `init_ms` runs until every worker's engine is ready, and `first_render_ms` is the slowest
  worker's first render.
- **Output:** `out_bytes` and `sha256` describe the normalized output: the head tags joined by `\n`, then
  `\n<!--inertia-body-->\n`, then the body. They are identical for every engine by construction, because every run fails
  unless they match the golden output.
- **Environment:** `server_gc` records the GC mode; workstation is the default, and `DOTNET_gcServer=1` flips it.
  `extra.dotnet_env` lists every `DOTNET_*` variable that was set. `extra.self_cpus` and `extra.child_cpus` are the
  harness's and the sidecars' `Cpus_allowed_list`, which confirms the pinning. `loadavg_before` is the 1-minute load
  average.
- **Status:** `status` is `ok` or `error`. An error row has `error` and no latency or throughput fields.
- **Engine extras:** `extra.leftover_jobs` (QuickJS) counts jobs still queued after the render promise settled. They are
  drained before the next render.
- **Leak check** (`kind: leak`): `heap_bytes_at` maps each checkpoint to the engine heap, and `growth_bytes_per_render`
  is the growth between the first and last checkpoint divided by the renders in between.
- **Cold start** (`kind: cold`): `cold_ms` runs from process start to the first successful render, measured by the
  wrapper. Every sample is a new `dotnet` process, so .NET start-up is included for every engine, and for the sidecar so
  are spawning node and waiting for health. `init_ms_median` and `first_render_ms_median` are the in-process parts.

## Embedded-build adaptations per framework

| Framework | `embedded.js` build | Polyfills | Notes |
|---|---|---|---|
| React 19.3.1 | Vite library build, IIFE, browser conditions | none | Aliases `react-dom/server` to `react-dom/cjs/react-dom-server-legacy.browser.production.js`. The public browser and edge entries initialize the streaming renderer, which needs Web Streams and `TextEncoder`. That file is internal, so a React update must be re-tested. |
| Vue 3.5.47 | Vite **SSR** build (`build.ssr`, so templates compile to `ssrRender` string concatenation as in `ssr.mjs`), `ssr.target: 'webworker'`, `noExternal: true`, `output.format: 'iife'` | none | Without `node` conditions, `vue/server-renderer` resolves to its `esm-bundler` build, which needs no Node APIs. |
| Svelte 5.60.2 | As for Vue, plus `ssr.resolve.conditions: ['worker', 'module', 'production']` | none | The `browser` condition (the webworker default) resolves `svelte` to the client runtime, and every render then throws `lifecycle_outside_component`. Svelte's server runtime still contains a guarded dynamic `import('node:async_hooks')` (externalized, with a build warning). It fails silently in every embedded engine, which only matters for async SSR. |

The pages in all three frameworks render the same markup shape. The bytes differ because of fragment comments such as
`<!--[-->` and attribute spelling, so each framework has its own golden output, and the frameworks' outputs are not
compared with each other.

## Seen during harness development (read before trusting a cell)

- **Bellard QuickJS, Vue, `reuse` leaks.** Its JS heap grows by about 43 KB per render (`leak`: 43 MB at 1,000 renders,
  86.5 MB at 2,000; 176 MiB after 10 s of rendering) and `--gc-every 200` does not reclaim it. With `--mem-limit-mib 20`
  the run fails with `InternalError: out of memory` and records the failure row. quickjs-ng with Vue, Bellard with React or Svelte, and Bellard `fresh-bytecode` with
  Vue all stay flat. Watch `engine_heap_after_mib` in those cells; a long run will reach `--mem-limit-mib`.
- **Jint with 8 threads is GC-bound.** It allocates about 7 MB of managed memory per React todos-25 render. With
  workstation GC, 8 threads were no faster than 1 (about 24 renders/s); with `DOTNET_gcServer=1` they reached about 100
  renders/s. The matrix uses workstation GC. Add a `DOTNET_gcServer=1` pass if Jint stays in the running.
- **Leftover QuickJS jobs.** QuickJS reports one leftover job after the first render in every context, so `fresh-*` has
  one per render. They are drained, and none accumulate in `reuse`.

## Sidecar driver CPU

On this 8-vCPU VM, `cpu_self_us_per_render` for the sidecar is several hundred µs, far above the tens of µs an HttpClient
call costs. It stayed there after the driver changed from dedicated blocking threads to async callers.

- **What it is.** `perf record -g -p <harness pid>` over the measure phase put 93% of the harness's samples on `.NET TP
  Worker` threads: kernel `sched_yield`, `pick_next_task_fair` and paravirtual spinlock slow paths. Those are thread-pool
  workers spinning and yielding while they wait for the next socket completion. Each request also wakes a worker from the
  sockets epoll thread, which means a futex wake and a context switch. Context switches are expensive here (shared VM, load
  average 10–20 during these measurements).
- **What helps.**
  - `DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0` cut the harness's perf samples by about 60% and `cpu_self` by roughly a
    third.
  - `DOTNET_SYSTEM_NET_SOCKETS_INLINE_COMPLETIONS=1` runs continuations on the epoll thread and cut it further.
  - Both together brought `cpu_self` to about 200–350 µs/render. This was not down to about 50.
- **The node child pays a similar per-request kernel tax.** Its `cpu_child` is about 1,100 µs per todos-25 render against
  about 424 µs for the same render in `direct node`.
- **Reporting.** The matrix keeps the stock runtime settings for the sidecar cells, because a real ASP.NET Core app at a
  low request rate spins the same way. It adds a `spin0` pair so the difference is a measured row. Compare
  `cpu_child_us_per_render` (the sidecar's own cost) separately from `cpu_self_us_per_render` (the client side, inflated by
  idle spinning at low rates).
- **Pinning.** It reaches the child: with the harness under `taskset -c 6-7` and the sidecar launched as `taskset -c 0-5
  node`, `extra.self_cpus` is `6-7` and `extra.child_cpus` is `0-5`. A bare `node` child would inherit `6-7`. The
  explicit `taskset` in the exe is what moves it.

## QuickJS tuning

```sh
./build-native.sh && ./build-native.sh pgo
./run-tuning.sh          # ≈7 min: 28 cells × 3 repeats (≈6.7 min) + best build × best GC on both pages (≈0.5 min)
```

`run-tuning.sh` runs React `todos-25` and `todos-100`, 1 thread, `reuse`, pinned to `TUNING_CPUS=2-3`, with 1 s of warmup
and 3 s of measurement, in 3 interleaved repeats. Each config's name is its `--tag`. It covers:

- every build in `native/out/`: Bellard `-O2` (baseline), `gcc -O3`, `clang -O3`, `gcc -O3 -flto`,
  `gcc -O3 -march=native` (**not portable**: valid only on this CPU model), `gcc -O3` PGO; quickjs-ng `-O2`, `gcc -O3`
  and PGO
- GC settings on the Bellard `-O2` build: thresholds of 8 MiB and 64 MiB, the cycle collector off with `JS_RunGC` after
  every render, and the cycle collector off with `JS_RunGC` every 50 renders
- `--raw-output 1`, which skips the JSON envelope
- finally, the best Bellard build combined with the best GC setting, chosen by the lowest geometric mean of the median CPU
  µs per render across both pages

PGO (`build-native.sh pgo`) builds with `-fprofile-generate`, trains by running the harness on React `todos-25` and
`todos-100` for 10 s each, and rebuilds with `-fprofile-use`. The profile is React-only, so check Vue and Svelte with
`--lib` before relying on it.

**Allocators.** Neither jemalloc nor mimalloc is installed on this machine (`ldconfig -p` shows neither). Nothing was
installed. Where they exist, QuickJS's `malloc` can be swapped without rebuilding. `LD_PRELOAD` affects the whole .NET
process, so compare with a run without it:

```sh
LD_PRELOAD=/usr/lib/x86_64-linux-gnu/libjemalloc.so.2 dotnet harness/bin/Release/net10.0/linux-x64/SsrEngines.dll run --engine quickjs --variant reuse --page todos-25 --tag jemalloc
LD_PRELOAD=/usr/lib/x86_64-linux-gnu/libmimalloc.so dotnet harness/bin/Release/net10.0/linux-x64/SsrEngines.dll run --engine quickjs --variant reuse --page todos-25 --tag mimalloc
```

## Known limitations

- The machine's load is recorded but not controlled. Compare medians, read min–max, and check the A/A pair: if it differs
  by more than an effect, the effect is noise.
- The QuickJS bridge (`native/bridge.c`) is a benchmark bridge. It has a deadline, a memory limit, stack-top updates and
  job draining, but no host functions, cancellation from .NET or async I/O.
- The ClearScript V8 code cache (`V8CacheKind.Code`) and snapshots, the Jint engine pool size and the QuickJS
  `JS_SetStripInfo` (Bellard only) were not explored.
- `direct.mjs` CPU is `process.cpuUsage()` for the whole process, and its heap is the worker's `heapUsed`.
