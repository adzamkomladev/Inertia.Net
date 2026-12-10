# Inertia.Net benchmark results

## 1.13.3: SSR, caching, props, live props and the core path — 2026-12-10

Measured on an 8-core EPYC (Linux, .NET 10) against 1.13.2. Most rows were measured while other benchmarks shared the
machine, so they use counts that load does not change: user-mode instructions (`perf stat -e instructions:u`), allocated bytes,
statement and send counts, and RSS. The method, commands and trial patches are in
[docs/evidence/perf-2026-12](../../docs/evidence/perf-2026-12/) and [the plan](../../docs/plan-performance-2026-12-10.md).

| Operation | 1.13.2 | 1.13.3 |
| --- | ---: | ---: |
| SSR response parse, React todos-25 (24 KB) | 714k instr | 113k instr |
| SSR render through the gateway over loopback HTTP (.NET side) | ~790k instr | ~188k instr |
| Embedded V8 render, Svelte todos-25 | 1.82M instr | 1.21M instr |
| Props: 100 flat scalar props | 130k instr | 111k instr |
| Props: page with 30 shared props | baseline | −26% instr |
| Props: 20 small lazy props | 8,104 B | 6,824 B |
| Antiforgery Lazy page load with valid cookies | 344k instr, 4,809 B | 121k instr, 2,835 B |
| GET through `UseInertiaAntiforgery` to a non-form endpoint | 288 B | 24 B |
| RSS at rest (JIT / Native AOT), no app Data Protection | 90.1 / 35.1 MB | 84.9 / 30.1 MB |
| Memory cache store, untagged write | 1.78 µs, 388 B | 0.49 µs, 146 B |
| Redis cache bulk read, 16 × 4 KiB | 138,152 B | 71,984 B |
| Redis Brotli encode, 64 KiB | 735 µs | 388 µs |
| PostgreSQL CPU per cache GET hit | 561–758 µs | 229–373 µs |
| PostgreSQL 72 KB value write (server time) | 1.75–1.84 ms | 0.52–0.58 ms |
| `LiveWire.Write`, small message | 5,176 B | 904 B |
| SignalR resync, 1,000 clients reconnecting in the first 100 ms | 1,000 | about 10 |

Wall-clock render probe (`--render-probe`), quiet machine, three interleaved runs per side: the 20-prop JSON, POCO, partial and
HTML rows overlap between versions (about ±15% spread), with identical allocations. The gains above show on wide pages and on
pages with many shared props, not on these small pages.

Looked at and dropped: Content-Length on HTML (1.007 vs 1.000 sends per response), embedded-engine thread hand-offs (a trivial render
including the hand-off takes 3–4 µs at p50, against 226 µs for a Svelte page on V8 and 995 µs on QuickJS), and a non-cryptographic
SSR cache key.

## 1.10.1: mixed page sizes and SSE fan-out — 2026-11-28

In-process allocation probes on .NET 10.0.14 ran against 1.10.0 and 1.10.1. The page probe reused the same
component and props, rendered a full page containing 2 MiB of text, and then requested a 108-byte partial
response. The SSE probe sent one small event to every subscriber in a channel and drained and checked the
queues after each publish. The allocation count covers the render or delivery call and excludes transport I/O.

| Operation | 1.10.0 | 1.10.1 |
| --- | ---: | ---: |
| First partial render after a 2 MiB full page | 2,359,560 B | 104 B |
| SSE publish to 1,000 subscribers | 8,784 B | 768 B |
| SSE publish to 10,000 subscribers | 80,784 B | 704 B |

These measurements establish allocation changes. They do not measure request latency or resident memory.

## 1.9.5: partial reload selector width — 2026-11-20

`PartialSelectorBenchmarks`: 96 scalar props, one selected (`p0`, or `group.b` for `Nested`), the rest of `X-Inertia-Partial-Data`
naming existing optional props. The original fixture changed loader count and response size across rows, so the render timings
do not isolate selector costs. The corrected fixture keeps Flat and Nested output constant and retains a separate GrowingOutput
case. The table below records the original run. `ParseOnly` is `new InertiaRequest(headers)`. .NET 10, Release, BenchmarkDotNet `--job short --inProcess`
on a shared Linux host, 2026-11-20.

| Selectors | Flat mean | Nested mean | Render allocated | Parse allocated |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 8.7 µs | 8.3 µs | 320 B | 64 B |
| 3 | 10.1 µs | 11.3 µs | 464 B | 160 B |
| 8 | 14.9 µs | 23.6 µs | 824 B | 400 B |
| 32 | 126 µs ± 35 µs | 73 µs ± 35 µs | 2,585 B | 1,552 B |

Allocation grows with the list (about 60% of it at 32 selectors is parsing: the array and one string per entry). The timings on this host
varied more than the effect being measured (the 99.9% error exceeded the mean at 8 and 32 selectors), so the plan's bar for landing a
request-local index (a repeatable gain on wide lists with the 1–3 selector case within noise) was not met. The matcher is unchanged;
rerun on a quiet machine with interleaved runs before changing it.

## 1.9.3: objects with `object` members, and pre-encoded page names — 2026-11-17

`--render-probe` (net10.0 JIT, warm in-process renders into `Stream.Null`), new shape rows best of 25 interleaved rounds. "Before" is
`main` at `d6603b5` with only the probe rows added; "after" is the `perf/1.9.3` branch. The host was busy (load 16 to 28 on 8 CPUs),
so compare rows within one run and trust the allocated bytes; the absolute times are not quotable.

| Row | Before | After | Gate |
|---|---:|---:|---|
| 1,000 `record ObjectRow(int, string, string, bool, object?)` under one key (`object` member null or a string) | 1,331 µs; 72,192 B | 527 µs; 192 B | met |
| The same rows through `JsonSerializer.Serialize` (STJ reference) | 405 µs; 312 B | 408 µs; 312 B | |
| Ratio to the STJ reference | 3.3x | 1.25x to 1.33x over four runs | ≤ 1.4x and ≤ 1,024 B |
| Page props given as a class with 16 scalar members ("root plain object") | 8.2 µs; 400 B | 8.3 µs; 400 B | A2 dropped |
| The same object nested under one key ("same object nested") | 4.5 µs; 160 B | 5.1 µs; 160 B | |
| JSON / POCO / partial / HTML renders, 20 props (control) | 1,744 / 1,560 / 576 / 1,808 B | 1,744 / 1,560 / 576 / 1,808 B | unchanged |

A1 (serialize an object whole when its `object` members hold plain values) shipped. A2 (write a plain page props object in one
`Serialize` call, spliced after the shared props) was dropped: it reached 200 B but 1.30x to 1.55x of the nested row over five runs,
against a 1.2x gate (1.83x before). A3 (pre-encoded fixed page names) has no row of its own; the control byte counts above are
unchanged and its timing is within this host's noise.

```sh
cd tests/Inertia.Net.Benchmarks
dotnet run -c Release -f net10.0 -- --render-probe
```

## 1.9.2: rendering through the app's JSON context, and the SPA vs SSR suite — 2026-11-16

Measured by the `hosting-probe` workflow on GitHub's `ubuntu-latest` runner (12 s measured, 8 s warmup, best of 5 rounds).
"Before" is `main` at `2079a3e` (run 43766967699) and "after" is the 1.9.2 branch at `dfae514` (run 43770377286).

The two runs landed on different runner hardware: the plain ASP.NET Core rows, which this release does not touch, were about 33%
faster in the second run. So the raw numbers cannot be compared across runs. The fair comparison is how close the Inertia rows
come to the plain app on the same machine in the same run.

| Build | Inertia visit (JSON) as a share of the plain JSON API's req/s | Extra CPU per request over the plain JSON API |
|---|---:|---:|
| JIT, server GC, before | 77.6% (57,500 of 74,060) | +7 µs (34 vs 27) |
| JIT, server GC, after | **88.2%** (86,565 of 98,183) | **+3 µs** (23 vs 20) |
| Native AOT, server GC, before | 69.6% (45,953 of 66,003) | +13 µs (43 vs 30) |
| Native AOT, server GC, after | **84.4%** (77,134 of 91,409) | **+4 µs** (26 vs 22) |

The CPU column is rounded to whole microseconds, so treat it as a direction rather than an exact figure. Instruction counts on the
local hosting probe (`perf stat -e instructions:u`, less sensitive to machine speed) agree: about 16% fewer instructions per Inertia
request on JIT and about 20% on Native AOT. The output is byte-identical before and after. Memory at rest and at peak is unchanged
for these small pages; the 32 KB write slices and the 1 MB pool rule only matter for large pages (a 2.2 MB page with 32 clients
went from 288 MB to 209 MB peak RSS locally).

### SPA vs SSR suite (first run)

`bash eng/hosting-probe.sh --suite ssr --builds jit`, from the `ssr-probe` job of the same run. 8 connections, which matches the
SSR gateway's default `MaxActive`. "Server + SSR CPU" and the RSS columns add up the .NET server and its managed SSR process; the
SSR process shares the server's pinned CPUs. The A/A repeat of the first row came within 2%, so the runner was quiet.

| Scenario | Response | Req/s | p50 ms | p99 ms | p99.9 ms | Server + SSR CPU per request | .NET RSS rest / peak | SSR RSS rest / peak | Allocated per request |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Inertia visit (JSON), SSR on, 25 rows | 5,679 B | 65,674 | 0.11 | 0.39 | 1.24 | 30 µs | 82 / 102 MB | 81 / 81 MB | 9,144 B |
| SPA first load (HTML, SSR off), 25 rows | 5,962 B | 64,640 | 0.12 | 0.37 | 1.03 | 30 µs | 77 / 95 MB | none | 9,000 B |
| SSR first load, Node, 10 rows | 10,075 B | 6,097 | 1.10 | 2.84 | 4.30 | 312 µs | 82 / 102 MB | 81 / 133 MB | 9,577 B |
| SSR first load, Node, 25 rows | 22,864 B | 3,176 | 2.15 | 4.94 | 6.52 | 562 µs | 83 / 102 MB | 81 / 163 MB | 14,141 B |
| SSR first load, Node, 100 rows | 86,875 B | 877 | 7.79 | 16.86 | 20.56 | 1,679 µs | 83 / 122 MB | 82 / 243 MB | 37,947 B |
| SSR first load, Bun, 25 rows | 22,864 B | 2,794 | 2.62 | 6.39 | 7.95 | 612 µs | 83 / 103 MB | 49 / 108 MB | 14,147 B |
| Anonymous home, Node SSR + render cache | 1,542 B | 97,035 | 0.08 | 0.20 | 0.99 | 19 µs | 83 / 99 MB | 80 / 80 MB | 1,192 B |
| Node `/render` called directly, 25 rows | 24,281 B | 3,457 | 2.03 | 4.47 | 5.04 | 291 µs | 82 / 84 MB | 81 / 170 MB | n/a |

What this shows, in plain words:
- Server rendering is where the time goes. A 25-row page renders about 20 times slower with SSR than without it (3,176 vs 64,640
  req/s), and almost all of that is React rendering in Node: calling Node's `/render` directly is only about 9% faster than going
  through Inertia.Net.
- Inertia (JSON) visits are unaffected by SSR being on: only the first page load is server-rendered.
- The SSR render cache turns an anonymous page back into a fast page (97,035 req/s) when the page JSON repeats.
- Node used about twice the memory of Bun at rest (81 vs 49 MB) and grows with page size under load (243 MB peak at 100 rows);
  Bun was a little slower per render here.

## Todo app and SSR process memory — 2026-11-15

Replaces the estimated todo and SSR rows of the performance page with measurements. The todo rows on the performance page come from the
GitHub-runner run [43654446305](https://github.com/adzamkomladev/Inertia.Net/actions/runs/43654446305) (same setup as the hosting section
below): JIT/EF Core 4,411 req/s, 446 µs CPU per request, 115 MB at rest, 144 MB peak; Native AOT/`Microsoft.Data.Sqlite` 9,387 req/s,
206 µs, 37 MB, 50 MB (server GC). The tables below are from a busy 8-vCPU AMD EPYC VM (load average 10–17 from
unrelated work), .NET 10, Bun 1.4.4, Node 26.13.1. RSS figures held within 1–3 MB of the GitHub-runner run of the same probe; CPU and
request rates from this machine are not used.

**Todo app** (`eng/hosting-probe.sh --only todo`, 3 rounds, 64 connections): the signed-in user's 25 todos from SQLite as an Inertia
visit, cookie auth. JIT uses EF Core (`AddDbContext`, `AsNoTracking`); Native AOT uses `Microsoft.Data.Sqlite`.

| Build | RSS at rest | Peak RSS under load | RSS after load |
|---|---:|---:|---:|
| JIT, server GC | 115 MB | 154 MB | 155 MB |
| JIT, workstation GC | 114 MB | 141 MB | 147 MB |
| Native AOT, server GC | 35 MB | 53 MB | 50 MB |
| Native AOT, workstation GC | 34 MB | 43 MB | 44 MB |

**SSR process** (`eng/ssr-memory-probe.sh`, 3 rounds): the process started on the bundle, one render of each page, 2 s idle ("at rest"),
3,000 renders from 8 parallel clients sampled every 100 ms ("peak"), 3 s idle ("after"). Small app: `samples/MinimalApi.React`, 4 pages
(`Users/Index` is left out: it uses browser APIs and fails SSR by design). Large app: the docs site's MDX bundle, 8 pages.

| Runtime, bundle | Started | At rest | Peak | After |
|---|---:|---:|---:|---:|
| Bun, small app | 55–61 MB | 58–59 MB | 99–106 MB | 82–83 MB |
| Node, small app | 88–89 MB | 89–90 MB | 138–147 MB | 138–147 MB |
| Bun, docs site | 38–41 MB | 82–85 MB | 324–344 MB | 144–222 MB |
| Node, docs site | 76 MB | 138–139 MB | 242–247 MB | 229–239 MB |
| Bun `--smol`, docs site (2 rounds) | 38–39 MB | 80–82 MB | 319–322 MB | 190–212 MB |
| Node `--max-old-space-size=128`, docs site (2 rounds) | 76 MB | 132–133 MB | 228–230 MB | 219–228 MB |

The two flags cost 2–4× in render time for 1–7% less peak memory.

## Hosting with and without Inertia — 2026-11-14

`eng/hosting-probe.sh` (`tests/Inertia.Net.HostingProbe`) publishes one Minimal API app twice, framework-dependent (JIT) and Native AOT,
and runs each scenario in a fresh server process: a plain JSON API (`Results.Json`) and a plain HTML shell with the same data embedded,
next to an Inertia visit (`X-Inertia` JSON) and an Inertia first load (HTML). The data is 25 users plus `appName` and `auth`, built per
request; handlers do no I/O. A raw-socket keep-alive client in a separate process measures requests per second and latency; the server's
RSS (`/proc/<pid>/status` VmRSS) is read 2 s after the first request (at rest), every 100 ms under load (peak) and 3 s after the load
stops. Server CPU per request is the server's utime + stime over the measured window divided by the requests served.

GitHub-hosted `ubuntu-24.04` runner (image 20261103.629), AMD EPYC 9V74, 4 vCPUs, .NET 10; server pinned to vCPUs 0-1 and the client to
2-3 (`taskset`). The 2 server vCPUs were saturated in every row (CPU per request × req/s ≈ 2 cores). Rounds agreed within about 2%. Run
[43646350512](https://github.com/adzamkomladev/Inertia.Net/actions/runs/43646350512), commit `f580d0d`.

64 keep-alive connections, 8 s warmup, 12 s measured, 5 rounds; each round starts a fresh server process for every row, in table order. Server on CPUs 0-1. Medians across rounds.

| Build | Scenario | Response | Req/s | p50 ms | p99 ms | Server CPU per request | RSS at rest | Peak RSS under load | RSS after load | Startup |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| JIT, server GC | Plain JSON API | 2,657 B | 73,148 | 0.83 | 2.00 | 27 µs | 61 MB | 77 MB | 77 MB | 173 ms |
| JIT, server GC | Plain HTML shell | 2,856 B | 64,129 | 0.93 | 2.34 | 30 µs | 61 MB | 78 MB | 78 MB | 165 ms |
| JIT, server GC | Inertia visit (JSON) | 2,776 B | 57,241 | 1.05 | 2.32 | 35 µs | 74 MB | 96 MB | 94 MB | 217 ms |
| JIT, server GC | Inertia first load (HTML) | 2,988 B | 56,117 | 1.07 | 2.31 | 35 µs | 75 MB | 92 MB | 92 MB | 223 ms |
| JIT, workstation GC | Plain JSON API | 2,657 B | 75,565 | 0.82 | 2.02 | 26 µs | 61 MB | 88 MB | 88 MB | 163 ms |
| JIT, workstation GC | Plain HTML shell | 2,856 B | 66,631 | 0.93 | 2.11 | 29 µs | 61 MB | 92 MB | 92 MB | 168 ms |
| JIT, workstation GC | Inertia visit (JSON) | 2,776 B | 58,583 | 1.04 | 2.26 | 34 µs | 74 MB | 106 MB | 103 MB | 216 ms |
| JIT, workstation GC | Inertia first load (HTML) | 2,988 B | 57,889 | 1.05 | 2.29 | 34 µs | 75 MB | 105 MB | 105 MB | 213 ms |
| Native AOT, server GC | Plain JSON API | 2,657 B | 65,364 | 0.93 | 2.28 | 30 µs | 29 MB | 35 MB | 33 MB | 28 ms |
| Native AOT, server GC | Plain HTML shell | 2,856 B | 55,776 | 1.06 | 2.19 | 35 µs | 29 MB | 42 MB | 33 MB | 28 ms |
| Native AOT, server GC | Inertia visit (JSON) | 2,776 B | 44,979 | 1.33 | 2.92 | 44 µs | 33 MB | 48 MB | 38 MB | 37 ms |
| Native AOT, server GC | Inertia first load (HTML) | 2,988 B | 44,666 | 1.34 | 2.97 | 44 µs | 33 MB | 48 MB | 38 MB | 35 ms |
| Native AOT, workstation GC | Plain JSON API | 2,657 B | 67,511 | 0.91 | 2.11 | 29 µs | 29 MB | 45 MB | 45 MB | 28 ms |
| Native AOT, workstation GC | Plain HTML shell | 2,856 B | 58,612 | 1.03 | 2.21 | 34 µs | 29 MB | 49 MB | 49 MB | 25 ms |
| Native AOT, workstation GC | Inertia visit (JSON) | 2,776 B | 45,871 | 1.31 | 2.85 | 43 µs | 35 MB | 50 MB | 50 MB | 38 ms |
| Native AOT, workstation GC | Inertia first load (HTML) | 2,988 B | 45,623 | 1.32 | 3.01 | 44 µs | 35 MB | 50 MB | 50 MB | 35 ms |

Inertia.Net adds 5–8 µs of server CPU per request on JIT (9–14 µs on Native AOT) and about 13 MB of RSS at rest (4–6 MB on Native AOT).
Native AOT halves memory and starts about six times faster; JIT serves more requests per second (dynamic PGO).

The same probe on a busy 8-vCPU development VM (load average 10–17 from unrelated work) gave the same RSS figures within 1–3 MB, but
requests per second varied by 2× between rounds and neither server nor client reached its CPU allotment; throughput from a shared
machine is not comparable. Run it on a quiet machine or through the `hosting-probe` workflow.

## 1.9.1 patch performance work — 2026-11-14

The items of [plan-performance-1.9.1-2026-11.md](../../docs/plan-performance-1.9.1-2026-11.md). The workloads are warm and
in-process, with a reused `HttpContext` and the body written to `Stream.Null`. The host is a Linux 6.8 x64 VM with 8 logical CPUs
and other services running, using the net10.0 runtime. Allocation figures are exact. Timings are the third of three runs and are
noisy, so only differences well beyond that noise are claimed. "Before" is `main` at `9df898d` (v1.9.0) with the probes added.
`--feature-probe check` prints the HTML and JSON with five head tags and five live props, and that output is byte-identical
before and after.

### Probe rows

`--feature-probe` builds the props for every request (`BenchApp.Props20()` plus `WithHead(...)` with title, meta, two properties
and a link), so its base rows sit above the `--render-probe` rows. The difference between rows is what each feature costs.

| Workload (probe) | Item | Before | After |
|---|---|---:|---:|
| HTML, 20 props + 5 head tags, cost over no head (`--feature-probe`) | B1 | +3,608 B | **+1,432 B** |
| JSON, 20 props + 5 head tags, cost over no head (`--feature-probe`) | B1 | +2,512 B | **+1,432 B** |
| 5 lazy props with `.Live(evt)`, cost per live prop (`--feature-probe`) | B2 | 333 B | **136 B** |
| GET through `UseInertiaAntiforgery()`, not a page load (`--feature-probe`) | C1 | 24 B | **0 B** |
| Uncached SSR render, in-memory server (`--cache-probe` `ssr render`) | C2 | 2,848 B | **2,752 B** |
| Typed hub authorizer, options factory alone (`--feature-probe`) | C5 | 24 B, 0.21-0.23 µs | 24 B, **0.06-0.08 µs** |
| Typed hub authorizer, resolved in a new scope (`--feature-probe`) | C5 | 336 B, 0.78-0.86 µs | 336 B, **0.38-0.46 µs** |
| Hub origin check, origin third in `AllowedOrigins` (`--feature-probe`) | C6 | 832 B, 2.1 µs | **200 B, 0.8-1.0 µs** |
| MVC Razor root view around the view, no-op executor (`--feature-probe`) | C9 | 1,160 B, 2.2 µs | **800 B, 0.6-0.8 µs** |
| `PreserveBigIntegers`, 100 DOM rows with names, decimals, big ints (`--bigint-dom-probe`) | C11 | 43,200 B | **18,400 B** |
| `PreserveBigIntegers`, 500 safe integer tokens (`--bigint-dom-probe`, control) | C11 | 0 B | 0 B |
| JSON / POCO / partial / HTML renders, 20 props (`--render-probe`, control) | — | 1,744 / 1,560 / 576 / 1,808 B | unchanged |
| Cached prop hit / tagged / stale, SSR cached / stale (`--cache-probe`, control) | — | 568 / 632 / 584 / 672 / 672 B | unchanged |

### Measured outside the benchmark project

These need a server, EF Core or Roslyn. Each was run as a scratch console against the same build, before and after the change.

| Workload | Item | Before | After |
|---|---|---:|---:|
| Redis tag set after 1,000 entries with a 200 ms TTL expired, then 1,000 writes of one live entry (Redis 8.2, `Inertia.Net.Redis.Tests`) | A1 | 1,001 members | **1 member** |
| Offset pages with a count, 10 per page (`--pagination-probe`): single page / first / middle / last / past the end | A2 | 1 / 1 / 1 / 1 / 1 count | **0** / 1 / 1 / **0** / 1 count |
| `SetAsync` with one tag against Redis 8.2, 5,000 writes | C10 | 1,736 B | **1,432 B** |
| `SetAsync` with three tags (control) | C10 | 2,096 B | 2,096 B |
| EF Core `ToCursorPageAsync` with a cursor, string key + int tie-breaker, provider stubbed | C7 | 16,152 B | **5,328 B** |
| EF Core `ToCursorPageAsync` with a cursor, int key, provider stubbed | C7 | 8,713 B | **3,464 B** |
| `InertiaPagesGenerator.IsPage` over 2,000 types with three interfaces each | C8 | 472 KB per pass | **100 KB per pass** |

### Dropped and confirmed items

- **A3** (TempData session load) was confirmed before it was fixed. A distributed cache whose synchronous `Get` throws made the
  session provider lose the flash: `DistributedSession.Load()` logged the blocking read and the next page had no `flash`. With the
  fix, the session is loaded asynchronously before TempData reads or writes it, so no synchronous read happens on that path.
  `Session_tempdata_is_loaded_without_a_blocking_session_store_read` covers it.
- **C3** (check `IsRefreshing` before `TryBeginRefresh` on a stale SSR hit) was dropped. There is no allocation change. With eight
  threads rendering one stale SSR page, the medians over seven interleaved runs were 147k req/s without the check and 150k req/s
  with it, within this host's noise. Single runs ranged from 95k to 172k req/s.
- **C4** (a ready flag instead of the lock and `Process.HasExited` in `SsrNodeProcess`) was dropped. Four `lock` and `HasExited`
  checks against running processes cost about 166 ns per render, about 0.09% of a 150-180 µs uncached in-process SSR render.
  That is under the plan's 1% bar before any real Node render time is added.
- **C8**: replacing `Any(...)` with a loop in the generator made no allocation difference, so that part was not kept.

## Pagination helpers — 2026-11-04

The hand-written baseline and `Scroll(Pagination.Paginate(...))` construct and render page 3 (20 rows) of the same 10,000-item
in-memory feed. Both variants run in one build, with byte-identical JSON verified before measurement. Two independent processes each
run 32 alternating-order paired rounds after warmup. The task's builds, tests and sample/docs servers were stopped during measurement.

### Allocation and latency

Representative absolute medians from run 2; changes are medians of the 32 within-round latency ratios in each run. They need not
equal ratios of the displayed absolute medians. Allocations are rounded to the nearest byte; raw samples retain fractional counter
variation. One operation constructs and renders one feed response, parses one already-parsed query, round-trips one cursor, or
serializes one plain feed value, respectively.

| Workload | Hand-written B/op | Helper B/op | Hand-written ms/op | Helper ms/op | Run 1 paired time change | Run 2 paired time change |
|---|---:|---:|---:|---:|---:|---:|
| Full Inertia JSON | 1,832 | 1,752 | 0.071332 | 0.072219 | +4.1% | −1.6% |
| Partial reload, prepend | 1,896 | 1,816 | 0.086829 | 0.091667 | +2.6% | +2.3% |
| Request `From`, valid query (control) | 32 | 32 | 0.000376 | 0.000388 | +4.4% | +3.6% |
| Request `From`, garbage query (control) | 32 | 32 | 0.000085 | 0.000099 | −0.6% | −7.4% |
| Cursor `(DateTimeOffset, long)` round-trip (control) | 312 | 312 | 0.002828 | 0.002812 | −0.3% | −0.9% |
| Plain STJ feed serialization (control) | 32 | 32 | 0.009745 | 0.009972 | +0.9% | +5.2% |

The rendering guards pass in both runs: the helper allocates **80 B less** per response (limit: at most 64 B extra), and the median
paired latency change stays below **+5%**. These are observed paired medians, not a statistical upper bound: the exploratory 95%
bootstrap intervals reach +9.0% and +4.2% for full renders, and +10.6% and +5.3% for prepend renders. The unchanged STJ control moves
+5.2% in run 2. These results do not establish a rendering speed-up or rule out every small regression on this host.

Garbage-input parsing allocates one `PageRequest` record (32 B). The warmed cursor path allocates three objects (312 B): a
`PooledBufferWriter`, a `Utf8JsonWriter`, and the returned base64url string. Its byte array comes from the pool; decoding uses stack
storage and unboxed value types. This meets the one-allocation request and three-allocation cursor limits for these inputs. The
probe measures allocated **bytes**; object counts are corroborated by source inspection, not a runtime object-count profiler.

### What the fixtures prove

- **Equivalent numbered feeds:** the baseline uses `Skip/Take/ToArray`, a hand-written page record and explicit
  `ScrollMetadata.FromPage`; the helper slices the source and obtains scroll metadata from `Page<User>`. Each operation includes
  constructing the page, scroll prop, props collection and result, then writing JSON to `Stream.Null` through `BenchApp`.
- **Matched output:** the hand-written record deliberately includes the complete `Page<T>` metadata. The previous sample's
  data-only wrapper was smaller; comparing that output with a full `Page<T>` would mix serialization size with helper overhead.
  These measurements do not quantify that payload-size increase. Setup checks byte-identical output, rows 41–60, page/total values,
  `posts.data` merge or prepend paths, and the next-page metadata.
- **Request parsing:** both queries are parsed by ASP.NET before measurement. The valid query is `?page=3&perPage=20`; the garbage
  query has nonnumeric values for both keys. This measures `PageRequest.From`, including its returned record, and excludes HTTP query
  parsing and `BindAsync` dependency resolution.
- **Cursor:** the two-key internal codec preserves an offset `DateTimeOffset` and a `long` tie-breaker, including the direction.
  The result is checked before measurement. This does not measure a database query or larger/string cursor keys.
- **Controls:** both slots use the identical action instance for request parsing, cursor round-trips and plain source-generated STJ
  serialization. The STJ control writes just the feed value and its pagination metadata into a reused buffer, without Inertia.

These are synthetic in-process measurements, not production latency, Kestrel throughput, database performance or an EF Core comparison.
Warm pool behavior does not describe first-call or pool-pressure allocation.

Environment: Ubuntu 24.04, Linux 6.8.0-147, x64 KVM virtual machine reporting an AMD EPYC processor (8 logical CPUs), SDK 10.0.403,
.NET 10.0.14, workstation GC. Both processes were pinned to logical CPU 7 (`taskset -c 7`, affinity mask `80` hex), with
`DOTNET_PROCESSOR_COUNT=1`. Virtual-host frequency and unrelated host activity are uncontrolled. Allocation uses process-wide
`GC.GetTotalAllocatedBytes(true)`; small runtime bookkeeping appears in the unrounded samples.

Raw paired samples, environment and DLL hashes, and the deterministic summary are in
[results/2026-11-pagination](results/2026-11-pagination). The summary adapts the existing paired-results script, with 5,000 bootstrap
resamples and seed 20261104. The initial two runs used separate equivalent request-control lambdas; their valid-query timings differed
by 37% and 65%. Those observations are retained under `exploratory/`. The final harness shares one action in both control slots, and
the table above uses two fresh processes with the revised benchmark DLL hash.

Reproduce from the repository root, choosing an available logical CPU on the measurement host:

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror -m:1
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --pagination-check
DOTNET_PROCESSOR_COUNT=1 taskset -c 7 dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --pagination-probe tests/Inertia.Net.Benchmarks/results/2026-11-pagination/paired-1.json
DOTNET_PROCESSOR_COUNT=1 taskset -c 7 dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --pagination-probe tests/Inertia.Net.Benchmarks/results/2026-11-pagination/paired-2.json
python3 tests/Inertia.Net.Benchmarks/results/2026-11-pagination/summarize.py
```

`PaginationBenchmarks` also exposes the fixtures with BenchmarkDotNet's `[MemoryDiagnoser]`; the recorded results above come from
`--pagination-probe`, without BenchmarkDotNet's generated benchmark runtime.

## Security, cache resilience and diagnostics fixes — 2026-10-26

Baseline is commit `34e9e2781acc40a3aab043d8d89acce602783ca0` (before these fixes); current is that working tree with the fixes.
Both variants use identical benchmark source, including the new `FixPerformanceBenchmarks` fixture. Two independent processes each
run 32 alternating-order paired rounds after warmup. No builds, tests or other benchmarks ran during measurement.

The gains are in the cache failure and diagnostic buffering paths. Ordinary JSON, partial and HTML rendering allocate the same bytes
as the baseline and show no clear timing change in either run. These fixes do not establish a general rendering speed-up.

### Allocation and latency

Representative absolute medians from run 2; the last columns show the median within-round latency changes in each run. An operation
is **one eight-request burst** for the two cache cases, and **one request** for the other cases. Allocations include all eight requests
in a burst. Relative changes are paired ratios, so they need not equal the ratio of the displayed absolute medians.

| Workload | Before B/op | After B/op | Bytes saved | Before ms/op | After ms/op | Run 1 latency change | Run 2 latency change |
|---|---:|---:|---:|---:|---:|---:|---:|
| Prop cache writes fail, 8-request burst | 32,696 | 22,072 | 10,624 (32.5%) | 122.966 | 14.027 | −88.9% | −88.7% |
| SSR cache rejects entries, 8-request burst | 128,296 | 30,776 | 97,520 (76.0%) | 123.285 | 13.952 | −89.0% | −88.6% |
| DevTools, ignored 1 MiB text body | 37,784 | 7,680 | 30,104 (79.7%) | 4.621 | 0.129 | −97.5% | −97.2% |
| JSON, 20 mixed props | 1,736 | 1,736 | 0 | 0.0582 | 0.0571 | −0.5% | +0.3% |
| Partial reload, 2 of 20 | 568 | 568 | 0 | 0.0274 | 0.0283 | −2.9% | −1.4% |
| HTML + Vite tags, 20 props | 1,800 | 1,800 | 0 | 0.0826 | 0.0847 | −5.1% | +2.3% |
| Plain STJ serialization control | 312 | 312 | 0 | 0.0312 | 0.0304 | +10.5% | −1.9% |

Exploratory percentile-bootstrap 95% intervals for the run 2 paired latency changes: prop outage −88.9% to −88.5%; SSR rejection
−88.9% to −88.4%; ignored body −97.7% to −96.8%. Every ordinary-render/control interval includes zero in both runs; see `summary.json`.
Run 1 allocations agree exactly for the cache bursts and controls. The ignored-body baseline varies by 24 B (37,808 vs 37,784 B).

### What the fixtures prove

- **Prop outage:** eight concurrent requests use one key; the loader succeeds after 10 ms simulated asynchronous I/O, while store
  writes throw. The baseline runs eight successful loaders serially; current shares one successful serialized result with the waiters.
- **SSR rejection:** eight concurrent initial visits have identical page JSON. A fake HTTP renderer takes 10 ms and returns about
  8 KiB of HTML; the cache's one-byte capacity rejects the entry. Calls fall from eight to one per burst. Existing tests separately
  cover retry after loader/render failure and cancellation.
- **Diagnostic buffering:** a handler drains a nonseekable 1 MiB JSON body on a non-Inertia request with DevTools enabled. Both versions
  deliver all 1,048,576 bytes to the handler and omit its diagnostic body. The baseline additionally spools 1,048,576 bytes to a temporary
  file; current spools zero. The B/op column is **managed allocation**, not payload size or disk bytes. This uses a memory-backed input
  and counting sink to isolate recorder overhead; it is not a network upload latency benchmark.
- **Controls:** ordinary responses write to `Stream.Null`; the plain STJ row runs no changed code. Its variability and the between-run
  movement in absolute timings are reasons not to infer a small normal-rendering improvement from these data.

These are synthetic, in-process measurements, not production request latency or Kestrel throughput. Windows timer scheduling affects
the nominal 10 ms delays. No byte/millisecond improvement is claimed for the security redaction, type generation, path exclusion or
infinite-timeout correctness fixes.

Environment: Windows 11 (10.0.26300), Intel Core i5-8265U (4 cores/8 logical processors), SDK 10.0.403, .NET 10.0.14, workstation GC.
Both processes inherit affinity mask 128 (logical CPU 7); .NET reports one available processor. CPU frequency and background OS activity
are not fixed. Allocation uses process-wide `GC.GetTotalAllocatedBytes(true)`; async/cache cleanup can contribute small variation.

Raw paired samples, fixture observations, core DLL hashes and the deterministic summary script are in
[results/2026-10-26-review-fixes](results/2026-10-26-review-fixes). Reproduce with two builds containing identical benchmark sources under
`<root>/baseline/tests/Inertia.Net.Benchmarks/bin/Release/net10.0` and `<root>/current/tests/Inertia.Net.Benchmarks/bin/Release/net10.0`:

```powershell
(Get-Process -Id $PID).ProcessorAffinity = [intptr]128 # use an available logical CPU on the measurement host
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --fix-comparison <root> paired-1.json
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --fix-comparison <root> paired-2.json
python tests/Inertia.Net.Benchmarks/results/2026-10-26-review-fixes/summarize.py
```

The JSON files must be placed beside `summarize.py` before summarizing. Its bootstrap uses 5,000 resamples and seed 20261026. Each
fixture checks its setup, and the body fixture asserts that the handler consumes the complete body on every invocation.

## Render allocations and parallel props after v1.5.1 - 2026-10-24

This section covers [plan section 3b](../../docs/plan-performance-and-dx.md#3b-remaining-allocation-and-cpu-work-research-2026-10-24),
items 1-7, P1 and P2. The baseline is commit `03a25e1` (v1.5.1 plus documentation); the current build is that commit with these changes.
No public API, wire format or Native AOT annotation changed.

What changed:

- **Pooled props walker.** The props walker and its `Utf8JsonWriter` are pooled per page writer and reset for each render. Every
  per-render collection, the request headers and the planner are cleared on return, and a path buffer over 1,024 characters is not kept.
- **No `sharedProps` list.** Shared props are always the first entries of the prop list, so their keys are written from there. Dotted
  keys are listed once by their top-level key, in the same order as before.
- **Segmented `url`.** Path base, path and query are written as segments of one JSON string instead of being concatenated first.
- **Smaller items.** The `inertia.partial` metric tag no longer boxes a bool. The SSR bundle path is combined once. The Vite tag cache
  key is built once per template or tag-helper attribute. The MVC root view reuses one `EmptyModelMetadataProvider`, and its HTML
  writer reuses one UTF-8 decoder per thread.
- **P1: per-component parallel hints.** The page-size hint table now also records whether a component's renders have parallel props.
  A component known to have none skips the planning walk, even after other pages in the app used `Parallel()`. The mark only ever
  turns on, so a component that gets parallel props after a render without them resolves them in turn for one render. The README
  documents this.
- **P2: slimmer planner.** The concurrency semaphore is created only when more props are planned than `MaxConcurrency`. Planned props
  are found by a scan of the planned list instead of a dictionary, and the token source is linked only when the request token can be
  cancelled.

### Allocation

`--render-probe`, three repetitions per build; every repetition agreed exactly:

| Workload | Before B/op | After B/op | Change |
|---|---:|---:|---:|
| JSON, 20 mixed props | 2,152 | 1,736 | −19.3% |
| Typed POCO page | 1,968 | 1,552 | −21.1% |
| Partial reload, 2 of 20 | 984 | 568 | −42.3% |
| HTML + Vite tags, 20 props | 2,216 | 1,800 | −18.8% |

`--mvc-probe`: the `<inertia />` body written through `IHtmlContent` fell from 80 B to 24 B per render (the content object alone), at
2 KiB and 1 MiB pages alike. One 1 MiB repetition read 3 B because of counter granularity.

### Paired timing

The fixtures and the two builds were identical across two `--memory-comparison` runs: separate assembly contexts, warmed, 32
alternating rounds per run. Medians of within-round ratios, with percentile-bootstrap 95% intervals from 5,000 resamples. The paired
fixture forces `ParallelUsed` on, as an app that uses `Parallel()` anywhere would. Its JSON, partial and HTML rows use their own
component state, so P1 applies to them. The nested and cached rows share a component with the parallel fixtures, so they keep planning.

| Workload | Before B/op | After B/op | Run 1 time change | Run 2 time change |
|---|---:|---:|---:|---:|
| Json20 | 2,152 | 1,736 | +0.8% (−6.8% to +4.8%) | −5.7% (−10.1% to +3.0%) |
| Partial2Of20 | 984 | 568 | −7.5% (−12.3% to −4.5%) | −9.8% (−15.2% to −5.3%) |
| Html20 | 2,216 | 1,800 | +3.1% (−1.0% to +17.2%) | +0.1% (−8.4% to +10.6%) |
| ReferenceSerialize (control) | 312 | 312 | +0.9% (−5.3% to +7.5%) | +1.1% (−2.7% to +4.2%) |
| ConstructProps (control) | 4,232 | 4,232 | +0.1% (−2.5% to +3.0%) | +6.7% (+1.2% to +14.5%) |
| Nested20 | 568 | 152 | −6.3% (−12.5% to +5.8%) | −5.8% (−11.0% to −1.3%) |
| Nested2000 | 568 | 152 | −4.3% (−7.9% to +5.5%) | +11.0% (−3.0% to +17.9%) |
| ParallelCacheHit1 | 584 | 168 | −0.0% (−2.0% to +2.5%) | +2.1% (−5.4% to +5.9%) |
| ParallelCacheHit32 | 2,104 | 1,688 | +2.4% (−3.9% to +11.8%) | −1.4% (−9.6% to +10.0%) |
| TinyParallel20 (new) | 6,496 | 3,992 | −7.1% (−9.3% to −3.6%) | −14.1% (−23.9% to −6.0%) |
| YieldParallel3 (new) | 2,734-2,800 | 1,980-2,072 | −15.5% (−17.8% to −10.7%) | −6.2% (−17.4% to −1.6%) |
| ColdBurst32 (per burst) | 86,136 | 74,232 | +0.6% (−0.6% to +1.7%) | +0.1% (−1.2% to +1.4%) |
| IntegerKeys1000 | 177,008 | 176,592 | +1.5% (−3.2% to +10.0%) | −6.1% (−16.1% to +2.4%) |

The cache-write rows are unchanged code and are omitted; their large-entry allocation varies with the array pool, as noted below.
`TinyParallel20` renders 20 parallel loaders that complete at once, which measures the planner's own cost. `YieldParallel3` renders
three parallel loaders that yield, so the walk awaits started tasks; its allocation varies a little between runs because of thread-pool
work items.

Allocation drops in every render row. Partial reloads and both parallel fixtures are faster in both runs, with intervals that exclude
zero. JSON and HTML rendering show no clear change in either run. The ConstructProps control runs no changed code and still moved
+6.7% in run 2, and Nested2000 moved −4.3% and then +11.0%. Paired differences under about 10% are therefore not resolvable on this
host. These results do not establish the 2.9-9.7% planner saving measured earlier on a pinned Linux CPU, and they do not rule it out.

Environment: Windows 11 (10.0.26300), Intel Core i5-8265U (4 cores, 8 threads, laptop), SDK 10.0.402, .NET 10.0.13. Not pinned to a
CPU, and not run under Linux or WSL.

Tests:

- The Release build passed with `-warnaserror`.
- 1,016 of 1,017 tests passed. The one failure is `SsrNodeProcessTests.Several_instances_share_the_renders_and_cover_for_each_other`,
  the process-failover assertion recorded below. It also failed 3 of 3 times on the unchanged baseline commit on this machine.
- New tests cover dotted and overridden shared keys, pooled walkers carrying nothing into the next render (including after a failed
  render), the empty and escaped `url`, and the per-component planning mark.
- The Linux Native AOT smoke test (`eng/aot-smoke.sh`) was not run.

Raw samples (`paired-1.json`, `paired-2.json`, with each run's core DLL hashes) and the probe outputs are in
[results/2026-10-24-allocations-parallel](results/2026-10-24-allocations-parallel). Reproduce by copying each build's benchmark
output to `<root>/baseline/...` and `<root>/current/...` under `tests/Inertia.Net.Benchmarks/bin/Release/net10.0`, then:

```sh
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --memory-comparison <root> paired.json
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --mvc-probe
```

## Published v1.5.0 versus v1.5.1 - 2026-10-23

Both core DLLs were downloaded from their published NuGet packages. Their SHA-256 hashes match the loaded libraries recorded in [paired.json](results/1.5.0-vs-1.5.1/paired.json); [sources.json](results/1.5.0-vs-1.5.1/sources.json) records the package URLs and hashes.
Identical benchmark fixtures, .NET 10.0.13 under WSL2, pinned CPU 7, warmed libraries in separate assembly contexts, 32 alternating-order paired rounds. No builds or other benchmarks overlapped measurement.
Baseline = v1.5.0; current = v1.5.1. Times below are microseconds. Percentages are medians of within-round ratios, so they can differ from ratios of separate time medians. Intervals are exploratory percentile-bootstrap 95% intervals with 5,000 resamples.

| Workload | Before B/op | After B/op | Before us | After us | Paired time change (95% interval) |
|---|---:|---:|---:|---:|---:|
| Json20 | 2760 | 2152 | 74.929 | 75.110 | -0.4% (-2.1% to +1.2%) |
| Partial2Of20 | 1592 | 984 | 31.758 | 31.885 | +1.3% (-1.6% to +2.2%) |
| Html20 | 2824 | 2216 | 79.746 | 77.909 | -1.3% (-2.1% to +1.0%) |
| ReferenceSerialize | 312 | 312 | 39.146 | 39.359 | +0.2% (-0.8% to +1.9%) |
| CacheWrite1KiB | 4880 | 1240 | 1.814 | 1.034 | -43.3% (-48.1% to -36.1%) |
| CacheWrite1MiB | 4195405 | 1048871 | 1131.886 | 485.719 | -56.5% (-59.0% to -51.4%) |
| IntegerKeys1000 | 216992 | 177008 | 1136.159 | 1025.162 | -8.1% (-10.7% to -5.8%) |
| ConstructProps | 4312 | 4232 | 3.339 | 3.323 | -1.2% (-3.0% to +0.4%) |
| Nested20 | 744 | 568 | 9.205 | 9.014 | -1.6% (-3.2% to -0.3%) |
| Nested2000 | 5496 | 568 | 603.290 | 594.951 | -0.6% (-1.6% to +1.1%) |
| ParallelCacheHit1 | 736 | 584 | 4.522 | 4.347 | -4.3% (-7.5% to -0.4%) |
| ParallelCacheHit32 | 3000 | 2104 | 30.961 | 31.444 | +0.2% (-1.2% to +3.5%) |
| ColdBurst32 | 132696 | 83784 | 95836.900 | 12464.150 | -87.0% (-88.4% to -86.4%) |

The cold-burst fixture runs 32 requests with four backend slots and 10 ms simulated asynchronous I/O: v1.5.0 executes 32 loaders; v1.5.1 executes one. Its bytes and times are per burst, not per individual request. Cache write and other measurements are per operation. Large-entry allocation figures contain small background/pool variation.

Ordinary JSON, partial and HTML rendering show no statistically clear release-to-release regression. Cache writes, integer-key dictionaries and cold-cache bursts improve significantly. This comparison supersedes interpreting the earlier incremental memory experiment's approximately 3% cost as a release-to-release regression. That earlier baseline already included the cache optimizations and was not the published v1.5.0 binary.


## Process RSS, GC and retained pool measurements - 2026-10-23

This section compares an intermediate implementation that already included cache optimizations with the final memory changes. It is not a published v1.5.0-versus-v1.5.1 comparison. RSS, collection counts, GC pause time and retained prop-list storage were measured.
The library implementation is unchanged from the render-allocation comparison below; this follow-up adds only a benchmark probe.

Twelve independent processes: three baseline and three updated processes for each workload, 300,000 renders per process after
10,000 warmup renders. Version order alternates per repeat. Ubuntu/WSL2, .NET 10.0.13, workstation GC, affinity CPUs 6 and 7
(.NET reports two processors). The baseline already includes the preceding cache optimizations. Both versions use the same probe.
Each JSON records the loaded core assembly hash. No builds or tests overlap measurement.

`render` reuses the 20-prop fixture and HTTP context. `handler` constructs those props on every render, reusing the context.
Both execute the adapter result into Stream.Null, not a Kestrel/network load test. RSS is observed after warmup/full GC, during the
loop every 4,096 renders, at completion, and after a final full GC. Peak RSS is the maximum of those in-loop samples, not a kernel
high-water mark. Natural Gen 0/1/2 counts and cumulative stop-the-world pause duration come from the runtime; the forced warmup
and final collections are excluded from their measured deltas. Process sampling adds about 3.3 allocated bytes per render equally
to both variants. GC heap figures after full GC include small common probe/inspection overhead.

All table cells give the median followed by the observed range across the three processes. MiB = 1,048,576 bytes; KiB = 1,024 bytes.


render - 300,000 operations per process, 3 independent processes per version
| Metric | Baseline median [min-max] | Updated median [min-max] |
|---|---:|---:|
| RSS before (MiB) | 67.574 [67.508-67.812] | 67.891 [67.605-67.988] |
| Sampled peak RSS (MiB) | 74.219 [74.180-74.223] | 74.383 [74.344-74.691] |
| RSS after (MiB) | 74.219 [74.180-74.223] | 74.383 [74.344-74.691] |
| RSS after full GC (MiB) | 74.402 [74.359-74.406] | 74.609 [74.562-74.910] |
| Managed live heap before (KiB) | 326.977 [326.969-326.977] | 328.445 [328.445-328.445] |
| Managed live heap after full GC (KiB) | 343.422 [343.391-343.422] | 345.359 [345.359-345.367] |
| GC committed before (MiB) | 4.676 [4.676-4.676] | 4.676 [4.676-4.676] |
| GC committed after full GC (MiB) | 4.738 [4.738-4.738] | 4.738 [4.738-4.738] |
| Total allocated (MiB) | 790.591 [790.586-790.592] | 616.641 [616.641-616.641] |
| Allocated bytes/render | 2763.317 [2763.298-2763.318] | 2155.315 [2155.315-2155.317] |
| Gen 0 collections | 264.000 [264.000-264.000] | 206.000 [206.000-206.000] |
| Gen 1 collections | 0.000 [0.000-0.000] | 0.000 [0.000-0.000] |
| Gen 2 collections | 0.000 [0.000-0.000] | 0.000 [0.000-0.000] |
| Total GC pause (ms) | 57.110 [56.689-61.575] | 43.917 [43.384-45.144] |
| GC pause fraction (%) | 0.898 [0.833-0.918] | 0.730 [0.703-0.744] |
| Elapsed (ms) | 6360.602 [6174.090-7392.541] | 6067.265 [5946.570-6244.040] |

handler - 300,000 operations per process, 3 independent processes per version
| Metric | Baseline median [min-max] | Updated median [min-max] |
|---|---:|---:|
| RSS before (MiB) | 67.914 [67.906-67.977] | 67.832 [67.668-68.086] |
| Sampled peak RSS (MiB) | 74.480 [74.473-74.684] | 74.551 [74.438-74.734] |
| RSS after (MiB) | 74.480 [74.473-74.684] | 74.551 [74.438-74.734] |
| RSS after full GC (MiB) | 74.660 [74.656-74.867] | 74.773 [74.656-74.957] |
| Managed live heap before (KiB) | 326.969 [326.969-326.977] | 328.453 [328.453-340.453] |
| Managed live heap after full GC (KiB) | 343.422 [343.391-343.469] | 345.383 [345.383-345.422] |
| GC committed before (MiB) | 4.676 [4.676-4.676] | 4.676 [4.676-4.738] |
| GC committed after full GC (MiB) | 4.738 [4.738-4.738] | 4.738 [4.738-4.738] |
| Total allocated (MiB) | 2024.259 [2024.259-2024.264] | 1827.426 [1827.403-1827.426] |
| Allocated bytes/render | 7075.298 [7075.297-7075.316] | 6387.318 [6387.237-6387.318] |
| Gen 0 collections | 676.000 [676.000-676.000] | 610.000 [610.000-610.000] |
| Gen 1 collections | 0.000 [0.000-0.000] | 0.000 [0.000-0.000] |
| Gen 2 collections | 0.000 [0.000-0.000] | 0.000 [0.000-0.000] |
| Total GC pause (ms) | 148.246 [135.222-157.999] | 132.967 [117.186-135.476] |
| GC pause fraction (%) | 1.955 [1.900-2.024] | 1.737 [1.699-1.897] |
| Elapsed (ms) | 7582.408 [6679.336-8316.870] | 7140.681 [6748.240-7827.974] |

RSS does not improve in this workload. Median sampled peak RSS increases by 0.164 MiB (0.22%) for render-only and 0.070 MiB
(0.09%) when constructing props. GC committed memory after full GC stays at 4.738 MiB in both versions. Managed live heap after
full GC is about 1.94 KiB larger for render-only and 1.96 KiB larger for handler construction.

Gen 0 collections fall 264 -> 206 (22.0%) for render-only, and 676 -> 610 (9.8%) with prop construction. Median total natural
GC pause time falls 57.110 -> 43.917 ms (23.1%) and 148.246 -> 132.967 ms (10.3%), respectively, per 300,000 renders. Neither
version has natural Gen 1 or Gen 2 collections in these runs. These are total pauses, not maximum or p99 single-pause durations.
Elapsed batch time is reported for completeness; these separate-process sustained runs do not replace the earlier paired latency
comparison or establish a universal throughput gain.

Two additional isolated retention inspections read the pool after ordinary rendering and after 32 simultaneous renders held at an
async loader. Pool queue slots are inspected without enumerating/freezing the queue. Every list count, capacity and backing-array
entry is checked. List/array sizes are measured through allocation counters using equivalent objects of those exact capacities;
fixed infrastructure is sized with the same platform pool constructor and a fieldless policy. This includes the pool, policy,
delegates, queue and its one segment. The probe verifies stable sizing, a single segment, the capacity/count bounds, and cleared
references. It does not use a heap dump. The two-CPU run has a maximum of four retained lists.

| Pool state | Baseline total bytes | Updated retained lists | List capacities | Updated list/array bytes | Fixed infrastructure bytes | Updated total bytes |
|---|---:|---:|---|---:|---:|---:|
| Ordinary 20-prop rendering | 0 | 1 | 23 | 608 | 1,040 | 1,648 |
| 20 fields, 32 concurrent renders | 0 | 4 | 24, 24, 24, 24 | 2,528 | 1,040 | 3,568 |
| 1000 fields, 32 concurrent renders | 0 | 4 | 1004, 1004, 1004, 1004 | 96,608 | 1,040 | 97,648 |
| 2000 fields, 32 concurrent renders | 0 | 0 | none | 0 | 1,040 | 1,040 |

All inspected returned lists were empty, with every backing-array entry cleared. The 2,000-field pages exceed the 1,024-entry
retention cap: their lists are discarded, leaving just 1,040 bytes of fixed infrastructure. At the configured four-list maximum,
the calculated cap including these object sizes is 99,568 bytes; the observed 1,000-field case retains 97,648 bytes.

Raw process snapshots, counter deltas, hashes, retained capacities, reference checks, runner and analysis are saved under
`artifacts/memory-review/process/`. The final retention records are `baseline-retention-final.json` and
`current-retention-final.json`. Each RSS/GC run is named `<version>-<render|handler>-<0|1|2>.json`.

Reproduce one process (launch a fresh process for each version/repeat):

```sh
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --process-memory render /absolute/path/to/render.json
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --process-memory handler /absolute/path/to/handler.json
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --process-memory retention /absolute/path/to/retention.json
```


## Render allocation reductions — 2026-10-23

This comparison is incremental: its baseline already includes the cache-buffer, dictionary-buffer and shared-fill changes below.
The implementation reuses the top-level prop-entry list through the platform object pool, clears references in `finally`, and
rejects lists with capacity above 1,024. Pool count is bounded by `DefaultObjectPool` (twice the processor count). Dot-key expansion
keeps its existing separate output list. Prop wrappers store their original sync or async delegate in one field; constants take
a null fast path. No loader adapter, API change or dependency was added.

| Workload | Before B/op | After B/op | Reduction |
|---|---:|---:|---:|
| JSON, 20 mixed props | 2,760 | 2,152 | 22.0% |
| Typed POCO JSON | 2,480 | 1,968 | 20.6% |
| Partial reload, 2 of 20 | 1,592 | 984 | 38.2% |
| HTML, 20 mixed props | 2,824 | 2,216 | 21.5% |
| Nested object, 2,000 fields | 5,496 | 568 | 89.7% |
| Construct the 20-prop fixture | 4,312 | 4,232 | 1.9% |

Render measurements reuse the fixture's props and context; constructing props is measured separately. They are adapter costs,
not total ASP.NET request allocations. Three Windows render-probe rounds agreed on every allocation value. The paired probe
also records allocations for cache hits, nested pages and concurrent misses. Pooling retains bounded empty backing arrays;
these earlier numbers describe allocation rate; the process-memory follow-up above supplies RSS and GC measurements. Cache payload ownership is unchanged.

Final validation: Release solution build passed with zero warnings/errors; the full suite passed 1,011 of 1,012 tests.
The sole failure is the previously reproduced `SsrNodeProcessTests.Several_instances_share_the_renders_and_cover_for_each_other`
process-failover assertion at line 435. The new failed-render/concurrent-render isolation regression passes. Linux Native AOT
publish and every smoke check passed without trimming/AOT warnings; 120 tested source/configuration files matched the working
copy (shell line endings normalized).

Final paired measurements: .NET 10.0.13 on Ubuntu 22.04/WSL2, pinned to logical CPU 7. Identical updated fixtures load the saved
baseline and final library in separate assembly contexts. Both variants are warmed, and their order alternates across 32 rounds;
no builds or tests overlap measurement. Intervals below are exploratory percentile bootstrap intervals from 5,000 resamples of
paired time ratios. Ratios within rounds differ from ratios of separate medians.

| Workload | Before B/op | After B/op | Before us | After us | Paired time change (95% interval) |
|---|---:|---:|---:|---:|---:|
| Json20 | 2760 | 2152 | 91.361 | 86.418 | +3.0% (+0.7% to +5.6%) |
| Partial2Of20 | 1592 | 984 | 29.935 | 29.852 | -0.2% (-1.9% to +2.4%) |
| Html20 | 2824 | 2216 | 89.782 | 92.502 | +3.1% (+0.5% to +4.8%) |
| ReferenceSerialize | 312 | 312 | 53.982 | 54.237 | +2.8% (-0.2% to +11.8%) |
| CacheWrite1KiB | 1240 | 1240 | 0.912 | 0.901 | -0.2% (-4.7% to +8.1%) |
| CacheWrite1MiB | 1048985 | 1049068 | 740.113 | 798.505 | +2.5% (-13.9% to +19.2%) |
| IntegerKeys1000 | 177160 | 177008 | 1264.419 | 1329.450 | -0.1% (-5.5% to +11.4%) |
| ConstructProps | 4312 | 4232 | 2.565 | 2.799 | -4.6% (-8.7% to -0.2%) |
| Nested20 | 744 | 568 | 11.811 | 11.672 | +2.7% (-3.6% to +5.8%) |
| Nested2000 | 5496 | 568 | 767.237 | 767.097 | +2.6% (-3.8% to +7.7%) |
| ParallelCacheHit1 | 736 | 584 | 7.784 | 7.904 | -1.3% (-5.8% to +8.4%) |
| ParallelCacheHit32 | 3000 | 2104 | 28.214 | 28.770 | +2.6% (+1.6% to +7.1%) |
| ColdBurst32 | 83832 | 83784 | 12980.275 | 12174.325 | +0.1% (-8.3% to +2.6%) |

In this incremental experiment the memory reductions are repeatable; its timing results do not establish a release-to-release slowdown. The published-release comparison above supersedes that interpretation. The final paired estimates indicate approximately 3% slower JSON,
HTML and 32-prop warm-cache rendering. The unchanged serialization control also shifts +2.8%, and host variation remains high,
but that does not establish that the render cost is zero. These changes are retained for allocation reduction, not advertised as
latency improvements. The initial Windows and Linux probes used an earlier delegate-check ordering; the final implementation
checks constants before generic delegate types, avoiding unnecessary checks for constant props.

Raw hashes, samples, logs, analysis and saved benchmark binaries are in `artifacts/memory-review/`. `paired-linux.json` and
`comparison-linux.md` describe the final code; `paired.json` and `paired-linux-first.json` retain the initial diagnostics.
For another final comparison using the saved variant binaries:

```sh
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --memory-comparison artifacts/memory-review/variants artifacts/memory-review/paired-repeat.json
```


## Latency measurements and planner experiments — 2026-10-23

Compared `f13f602e7e3ca4564e7787a61be8cde40db6ebbd` with the current cache-buffer, dictionary-buffer and shared-fill changes.
Ubuntu 22.04 under WSL2, Intel Core i5-8265U, SDK 10.0.402, runtime 10.0.13; measurements pinned to one logical CPU. All variants
were built before measuring, and no builds or tests overlapped measurement. `ReviewLatencyBenchmarks` supplies identical fixtures.

Separate BenchmarkDotNet runs had substantial host variation: even the unchanged reference serializer ranged from 17.4 to 140.3 µs.
Those runs are retained as diagnostics, but are not the basis of the comparisons below. `PairedLatencyProbe` loads each library in
its own assembly context, warms every fixture, then counterbalances variant order across 32 rounds in one process.

| Workload | Original median | Current median | Reduction in median time |
|---|---:|---:|---:|
| Write a 1 KiB cache entry | 2.395 µs | 1.121 µs | 53.2% |
| Write a 1 MiB cache entry | 2.434 ms | 1.385 ms | 43.1% |
| Render 1,000 integer-keyed props | 1.587 ms | 1.283 ms | 19.2% |
| 32 simultaneous cold-cache requests | 96.364 ms | 10.863 ms | 88.7% |
| Ordinary JSON, 20 mixed props | 65.871 µs | 65.878 µs | no clear change |
| Partial reload, 2 of 20 props | 13.902 µs | 13.618 µs | no clear change |
| HTML, 20 mixed props | 28.683 µs | 28.470 µs | no clear change |

The cold-cache fixture uses four backend slots and 10 ms of simulated asynchronous I/O, not a real database. The original executes
32 loaders; the current version executes one. Its first BenchmarkDotNet comparison also measured 96.019 → 11.997 ms.

For the first four rows, percentile-bootstrap 95% intervals of the paired median time ratios exclude zero improvement. Paired
reductions are 50.1% (44.3–53.1%), 48.2% (26.3–60.5%), 10.7% (6.6–16.8%) and 88.7% (87.3–88.8%), respectively. These estimates
use ratios within each round, so they differ from ratios of the independent medians in the table. The unchanged serialization
reference has a paired change of +2.2%, with an interval of −0.5% to +8.1%.

Both planner proposals were tested as isolated source variants:

| Experiment against current code | Paired latency change, 95% interval | Allocation impact | Decision |
|---|---:|---:|---|
| Skip planning work for non-parallel leaf values, 2,000 nested fields | −2.6%, −9.0% to +2.6% | unchanged | no reliable gain; not applied |
| Retain synchronous planner cache hits, one cached prop | +1.8%, −2.7% to +6.2% | 736 → 1,040 B/render | no reliable gain; not applied |
| Retain synchronous planner cache hits, 32 cached props | −15.2%, −26.5% to −11.3% | 3,000 → 5,888 B/render | faster, but 96% more allocation; not applied globally |

The leaf variant adds an early type/parallel check before constructing the path. The retained-hit variant stores hits in a
per-render dictionary behind `PropsWriter.Uncommon`, then reuses them while writing. Neither prototype was added to production code.

A second probe measures the entire planning walk on/off on the **same fixture and library instance**, alternating order for 64
rounds. The selected pages contain no parallel loaders. Disabling the walk reduced paired times by 2.9% for mixed JSON (95% interval
0.7–3.8%), 4.7% for 20 nested fields (3.4–6.2%) and 9.7% for 2,000 nested fields (8.6–11.1%). This establishes the potential overhead;
turning the flag off globally is not a valid implementation because other pages need parallel loading. The tested safe leaf
optimization did not recover a reliable gain. A different way to avoid traversal would need to retain early-start and nested-prop
semantics; it is not included in this change.

Raw logs, prototype preparation, samples and bootstrap analysis are saved in `artifacts/performance-review/`, including
`paired-report.md`, `paired-samples.json`, `planner-cost-summary.json` and the four BenchmarkDotNet result folders. To repeat the
paired measurements once the four variant outputs have been prepared with the same fixtures:

```sh
taskset -c 7 dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --paired-latency /path/to/variant-root /path/to/paired-samples.json
taskset -c 7 dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll \
  --planner-cost /path/to/variant-root /path/to/planner-cost.json
```

These are measured fixture latencies on this machine, not predictions of production response time. The native AOT smoke result
below still applies: this follow-up changes benchmark fixtures and reporting, not the library implementation.

## Cache writes, dictionary keys and concurrent misses — 2026-10-22 (Windows)

Compared the original core library at `f13f602e7e3ca4564e7787a61be8cde40db6ebbd` with this change, using the same updated benchmark
assembly for both. The original library was built separately and substituted into a copy of the benchmark output. Both used SDK
10.0.402 and .NET 10.0.13 on Windows. These are allocation probes, not controlled timing benchmarks: other build/test processes and
local activity overlapped some runs, and the reported times varied too much to claim latency improvements.

Three rounds of `--allocation-probe`:

| Workload | Original allocated bytes/op | Updated allocated bytes/op | Reduction |
|---|---:|---:|---:|
| Create a cache entry for a 1 KiB string | 4,880 | 1,240–1,241 | 75% |
| Create a cache entry for a 1 MiB string | 4,196,270–4,196,839 | 1,258,978–1,426,930 | 66–70% |
| Render 1,000 integer-keyed props | 216,992 | 177,160–177,184 | 18% |
| Render the equivalent string-keyed props | 96,856 | 96,856 | unchanged |

Large cache writes still allocate their owned stored array. The temporary serialization buffer is pooled; pool misses/trimming
and background allocations account for variation in the large-entry rows. Dictionary keys retain the serializer's converter path,
but reuse a pooled buffer and JSON writer instead of allocating serialized bytes for every key.

The existing `--render-probe` also ran against both versions. Every round retained the original allocations: JSON 2,760 B,
typed POCO 2,480 B, partial reload 1,592 B, HTML 2,824 B per request. No per-render field or allocation was added to `PropsWriter`.

Concurrent-miss regression tests verify that 32 requests for one prop key run one loader, including parallel loaders and expired
entries; 16 identical SSR requests perform one renderer call, including after expiry. The original review probes observed 32 and
16 calls respectively. Claims end after storage, failure or cancellation. Waiting requests retain their own cancellation and scoped
loaders; SSR waits consume the existing render deadline. Tests also cover rescued loaders, serialization failures and custom key
converters with source-generated and reflection metadata.

Native AOT validation also passed on Ubuntu 22.04 (WSL2), targeting `linux-x64` with SDK 10.0.402 and runtime 10.0.13:
`bash eng/aot-smoke.sh` published the native executable without AOT/trimming warnings, and every HTTP smoke check passed.
The tested Linux copy matched all 112 current working files used by the smoke project; only shell line endings were normalized.

The initial implementation left planner behavior unchanged. The follow-up latency section above now records measured planning
overhead, a leaf-pruning experiment and the speed/allocation tradeoff of retaining cache hits.

Reproduce from `tests/Inertia.Net.Benchmarks`:

```sh
dotnet run -c Release --no-build -- --allocation-probe
dotnet run -c Release --no-build -- --render-probe
dotnet run -c Release --no-build -- --cache-probe
dotnet run -c Release -- --filter '*CacheWriteBenchmarks*' '*DictionaryPropsBenchmarks*' --memory
```

## Cache invalidation, tags, stale-while-revalidate and the cache store — 2026-10-22

Measured on the same kind of 4-vCPU cloud Linux VM as the 1.4.0 section below (Intel Xeon @ 2.10 GHz, 15 GiB, Ubuntu 24.04.5),
SDK 10.0.402, .NET 10.0.13, BenchmarkDotNet 0.15.8. "1.4.0" is commit `4cde6f0` built from its own worktree; the render
benchmarks and probes are the same source on both sides (the cache probe gained the tagged and stale rows). Compare rows within this
section only.

Allocation is exact. Every path that does not use the new features allocates what 1.4.0 does, and a cache hit no more:

| Workload | 1.4.0 | This change |
|---|---:|---:|
| JSON, 20 mixed props (`--render-probe`) | 2,760 B | 2,760 B |
| Typed POCO page | 2,480 B | 2,480 B |
| Partial reload, 2 of 20 | 1,592 B | 1,592 B |
| HTML + Vite tags, 20 props | 2,824 B | 2,824 B |
| Deferred group load (BenchmarkDotNet) | 1,600 B | 1,600 B |
| Build 20 props, handler side (BenchmarkDotNet) | 4,312 B | 4,312 B |
| SSR gateway call (`--ssr-probe`) | 2,568 B | 2,568 B |
| A prop whose loader maps 500 rows, uncached (`--cache-probe`) | 25,480 B; 85–94 µs | 25,480 B; 84–93 µs |
| The same prop, cache hit | 1,152 B; 3.6–5.1 µs | 1,152 B; 3.7–5.3 µs |
| Cache hit, prop with two tags | — | 1,216 B; 3.8–5.2 µs |
| Cache hit, stale prop (its refresh already claimed) | — | 1,168 B; 3.8–5.0 µs |
| Server-rendered page (64 KiB of HTML), uncached | 3,432 B | 3,432 B |
| Server-rendered page, cache hit | 1,312 B; 9.4–18.4 µs | 1,256 B; 10.5–18.2 µs |
| Server-rendered page, stale hit | — | 1,256 B; 8.9–18.7 µs |

What decides those numbers:

- **No new per-render state.** The props writer, allocated by every render, keeps its size: the stale-refresh list shares one field
  with the rescued-props list, and the page writer, which has the `HttpContext`, registers the refreshes after the walk.
- **No key strings on a lookup.** `InertiaCacheKey` keeps the kind and the key apart, so the memory store looks a prop up exactly as 1.4
  did; only a store keyed by strings builds `inertia:prop:{key}`. A render's key is the hex SHA-256 alone (one string, no hash array),
  which is the 56 bytes an SSR hit saves.
- **Settings sized by use.** A prop cached without `staleFor` or tags carries the same 32-byte settings object as in 1.4; one with tags
  pays for an exact-size tag array (+64 B for two tags), one with `staleFor` 16 bytes more. A stale hit whose refresh another request
  claimed allocates nothing more; the request that claims it allocates the refresh's state and, for SSR, a copy of the page JSON.

Times, BenchmarkDotNet `--filter '*RenderBenchmarks*' --memory`, alternating with 1.4.0. Rounds 1–4 measured a first build that
awaited cached props at a second await site in the walk: the deferred group load was 6–7% slower in three of those rounds. The final
build shares the walk's existing await (as the walk's comment asks), and rounds 5–6 measured it. Medians in µs:

| Workload | Round 5: 1.4.0 | This change | Round 6: 1.4.0 | This change |
|---|---:|---:|---:|---:|
| JSON, 20 mixed props | 14.52 | 14.41 (−0.7%) | 14.01 | 14.64 (+4.5%) |
| Typed POCO page | 9.76 | 9.50 (−2.6%) | 10.14 | 9.53 (−6.0%) |
| Partial reload, 2 of 20 | 6.82 | 6.63 (−2.8%) | 6.78 | 6.69 (−1.3%) |
| Deferred group load | 5.38 | 5.40 (+0.3%) | 5.51 | 5.49 (−0.4%) |
| HTML + Vite tags, 20 props | 15.54 | 16.18 (+4.2%) | 15.57 | 15.70 (+0.9%) |
| Reference: STJ, no Inertia.Net code | 8.17 | 7.92 (−3.1%) | 8.01 | 7.38 (−7.9%) |

The reference benchmark, which runs no Inertia.Net code, moved by up to 7.9% between processes, and every render path stayed within
that band in both directions: render times are unchanged. Allocation, above, is the stable signal.

Reproduce (from each worktree's `tests/Inertia.Net.Benchmarks`):

```sh
dotnet run -c Release --no-build -- --render-probe
dotnet run -c Release --no-build -- --cache-probe
dotnet run -c Release --no-build -- --ssr-probe
dotnet run -c Release --no-build -- --filter '*RenderBenchmarks*' --memory
```

## 1.4.0 on a 4-vCPU cloud Linux VM — 2026-10-20

Measured in a cloud Linux container: a Firecracker microVM on a shared KVM host, Intel Xeon @ 2.10 GHz, 4 vCPUs (1 thread per
core), 15 GiB RAM, no swap, Ubuntu 24.04.5, SDK 10.0.100, .NET 10.0.0 (RyuJIT x86-64-v4), BenchmarkDotNet 0.15.8. The host is
shared with other tenants; nothing else ran in the VM during the measurements (load average 1.0, the benchmark itself). Compare
rows within this section only.

"1.3.0" is commit `3adc319` and "1.4.0" is `e8be5cb` (the tip of `release/1.4.0`), each built in Release from its own worktree;
the benchmark source is the same on both sides. Five rounds alternated 1.3.0 and 1.4.0, each run
`--filter '*RenderBenchmarks*' --launchCount 3 --memory` (three processes, about 295 measured iterations per benchmark per run).
Round 3's first 1.3.0 run was stopped partway by a job time limit; it was discarded and rerun. Medians are taken over every measured iteration of a run.
Times are in µs: mean ± StdDev, then the median.

**JSON, 20 mixed props**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 10.74 ± 1.07 | 10.74 | 10.59 ± 0.92 | 10.56 | −1.7% |
| 2 | 10.43 ± 0.80 | 10.49 | 10.72 ± 0.84 | 10.77 | +2.7% |
| 3 | 10.24 ± 0.89 | 10.29 | 10.22 ± 0.93 | 10.27 | −0.2% |
| 4 | 10.29 ± 0.86 | 10.33 | 10.18 ± 0.75 | 10.30 | −0.3% |
| 5 | 9.70 ± 0.91 | 9.82 | 9.97 ± 0.82 | 10.12 | +3.0% |

**JSON, typed POCO props**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 7.09 ± 0.65 | 7.12 | 6.98 ± 0.57 | 6.96 | −2.2% |
| 2 | 6.94 ± 0.49 | 6.97 | 7.00 ± 0.54 | 7.05 | +1.1% |
| 3 | 6.92 ± 0.51 | 6.94 | 6.71 ± 0.62 | 6.77 | −2.4% |
| 4 | 6.73 ± 0.45 | 6.76 | 6.74 ± 0.62 | 6.81 | +0.8% |
| 5 | 6.60 ± 0.54 | 6.73 | 6.66 ± 0.57 | 6.73 | +0.1% |

**Partial reload, 2 of 20**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 5.14 ± 0.57 | 5.11 | 4.89 ± 0.46 | 4.87 | −4.7% |
| 2 | 4.92 ± 0.37 | 4.92 | 4.89 ± 0.33 | 4.91 | −0.3% |
| 3 | 4.92 ± 0.40 | 4.95 | 4.74 ± 0.44 | 4.81 | −2.9% |
| 4 | 4.63 ± 0.39 | 4.67 | 4.83 ± 0.38 | 4.83 | +3.4% |
| 5 | 4.59 ± 0.40 | 4.64 | 4.79 ± 0.34 | 4.85 | +4.6% |

**Deferred group load**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 4.15 ± 0.35 | 4.11 | 4.06 ± 0.35 | 4.05 | −1.4% |
| 2 | 4.08 ± 0.31 | 4.09 | 3.96 ± 0.30 | 3.99 | −2.4% |
| 3 | 3.97 ± 0.31 | 3.99 | 3.96 ± 0.31 | 3.96 | −0.6% |
| 4 | 3.81 ± 0.37 | 3.84 | 3.87 ± 0.33 | 3.91 | +1.9% |
| 5 | 3.78 ± 0.35 | 3.86 | 3.92 ± 0.35 | 3.96 | +2.7% |

**HTML + Vite tags, 20 props**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 11.62 ± 1.11 | 11.58 | 11.57 ± 0.92 | 11.57 | −0.1% |
| 2 | 11.47 ± 0.86 | 11.50 | 11.52 ± 0.90 | 11.57 | +0.6% |
| 3 | 11.17 ± 0.89 | 11.22 | 11.27 ± 0.91 | 11.30 | +0.7% |
| 4 | 10.62 ± 1.05 | 10.82 | 11.14 ± 0.85 | 11.20 | +3.5% |
| 5 | 10.71 ± 0.89 | 10.91 | 11.29 ± 0.80 | 11.33 | +3.8% |

**Reference: STJ, same page as plain data** (no Inertia.Net code: the noise floor)

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 6.22 ± 0.74 | 6.09 | 6.11 ± 0.53 | 6.17 | +1.3% |
| 2 | 5.99 ± 0.43 | 6.00 | 5.99 ± 0.39 | 6.03 | +0.5% |
| 3 | 5.86 ± 0.43 | 5.88 | 5.78 ± 0.52 | 5.82 | −1.0% |
| 4 | 5.78 ± 0.50 | 5.80 | 5.54 ± 0.52 | 5.65 | −2.6% |
| 5 | 5.57 ± 0.48 | 5.63 | 5.82 ± 0.48 | 5.85 | +3.9% |

**Build 20 props (handler side)**

| Round | 1.3.0 | 1.3.0 median | 1.4.0 | 1.4.0 median | Δ median |
|---|---:|---:|---:|---:|---:|
| 1 | 1.100 ± 0.060 | 1.099 | 1.083 ± 0.069 | 1.088 | −1.0% |
| 2 | 1.085 ± 0.071 | 1.088 | 1.064 ± 0.065 | 1.068 | −1.8% |
| 3 | 1.065 ± 0.071 | 1.075 | 1.064 ± 0.069 | 1.066 | −0.9% |
| 4 | 1.079 ± 0.067 | 1.085 | 1.035 ± 0.063 | 1.046 | −3.6% |
| 5 | 1.043 ± 0.068 | 1.046 | 1.067 ± 0.054 | 1.065 | +1.8% |

Summary: the median of the five per-round medians. Allocation was the same in every run of a version.

| Benchmark | 1.3.0 median | 1.4.0 median | Difference | Allocated, 1.3.0 → 1.4.0 |
|---|---:|---:|---:|---:|
| JSON, 20 mixed props | 10.33 µs | 10.30 µs | −0.03 µs (−0.3%) | 2,752 B → 2,760 B |
| JSON, typed POCO props | 6.94 µs | 6.81 µs | −0.12 µs (−1.7%) | 2,472 B → 2,480 B |
| Partial reload, 2 of 20 | 4.92 µs | 4.85 µs | −0.07 µs (−1.5%) | 1,584 B → 1,592 B |
| Deferred group load | 3.99 µs | 3.96 µs | −0.03 µs (−0.6%) | 1,592 B → 1,600 B |
| HTML + Vite tags, 20 props | 11.22 µs | 11.33 µs | +0.11 µs (+0.9%) | 2,800 B → 2,824 B |
| Reference: STJ, plain data | 5.88 µs | 5.85 µs | −0.03 µs (−0.5%) | 312 B → 312 B |
| Build 20 props (handler side) | 1.085 µs | 1.066 µs | −0.02 µs (−1.8%) | 4,232 B → 4,392 B |

How far to trust it:

- **No round was tight.** On this shared VM each run's StdDev is 5–12% of its mean, so no round meets a 5% bar on both sides. Most of
  the spread is between iterations within a process: the three launch means of a run agree within 0.5–11% (usually under 5%), the
  99.9% error of each mean is 1.1–2.4%, and none of the 10–90% swings between processes seen on the laptop showed up here.
- **The noise floor is ±4% per round.** The STJ reference runs no Inertia.Net code and still moved −2.6% to +3.9% between the two
  sides of a round. Every Inertia.Net benchmark's per-round difference falls inside −4.7% to +4.6%, and every summary difference is
  under 2%, so no benchmark crossed the 5% threshold for a confirmation rerun. Both versions got faster as the session went on:
  1.3.0 by 5–9% from round 1 to round 5 and 1.4.0 by 0–5%, the STJ reference included (−7.5% and −5.1%), which points to the host
  rather than the code for the late rounds where 1.4.0 looks slower. Alternating rounds is what keeps that drift out of the medians.
- **HTML** is the only path whose 1.4.0 median is above 1.3.0's: +0.11 µs, from two rounds (4 and 5) where the 1.3.0 run was
  unusually fast; the 1.4.0 median stayed at 11.2–11.6 µs throughout. While CSP nonces, the SSR cache and DevTools are off, this
  path adds a null delegate check (`CspNonce.Resolve`), one more 1-byte write in `InertiaRootViewContext.WriteBody` and 16 bytes on
  `InertiaRootViewContext`, which is in line with a cost below what these runs can resolve.

`--render-probe` (one process per version; the third repetition, after 2,000 warm-up renders and the tiered-JIT transition):

| Workload (probe) | 1.3.0 | 1.4.0 |
|---|---:|---:|
| JSON, 20 mixed props | 2,752 B; 7.7 µs | 2,760 B; 10.5 µs |
| Typed POCO page | 2,472 B; 5.3 µs | 2,480 B; 6.8 µs |
| Partial reload, 2 of 20 | 1,584 B; 3.7 µs | 1,592 B; 4.8 µs |
| HTML + Vite tags, 20 props | 2,800 B; 9.4 µs | 2,824 B; 10.4 µs |

That single 1.3.0 process was 13–22% faster than the fastest 1.3.0 BenchmarkDotNet median. Two more alternating pairs of probe processes
(not part of the plan, added to check this) gave third repetitions of 10.2/11.4 µs (1.3.0) and 10.3/9.7 µs (1.4.0) for the
20-prop page, and 4.4/5.2 µs against 3.8/4.6 µs for the partial reload: one probe process cannot separate the versions. Its
allocation is exact and matches the benchmarks.

| Workload (`--cache-probe`, 1.4.0) | Without the cache | With the cache |
|---|---:|---:|
| A prop whose loader maps 500 rows | 25,488 B; 66–88 µs | 1,128 B; 2.9–3.7 µs |
| A server-rendered page (64 KiB of HTML, in-memory SSR server) | 3,432–3,439 B; 80–136 µs | 1,312 B; 7.2–13.4 µs |

The cache probe allocates 8–16 bytes less here than in the Windows laptop section above; the ratios are the same.

Conclusion: on this machine 1.4.0 renders every page in the same time as 1.3.0. The render paths' summary differences are −1.7% to +0.9%
(at most 0.12 µs), below the ±4% that a benchmark with no Inertia.Net code moves between rounds, and none reaches the 5% bar for a
rerun. The typed page is not slower (−1.7%), so the laptop's 1.5–3% does not hold. What is certain is allocation: +8 B per JSON
render, +24 B per HTML render, and +16 B for each `InertiaProp` a handler creates (+160 B for the 20-prop page's 10 props), from
`CacheKey` and `CacheDuration` in `InertiaProp`. Those two fields have since become one reference set only by `Cache()`: the 20-prop
handler side now allocates 4,312 B (+80 B over 1.3.0, +8 B per prop).

Reproduce (from each worktree's `tests/Inertia.Net.Benchmarks`):

```sh
dotnet run -c Release --no-build -- --filter '*RenderBenchmarks*' --launchCount 3 --memory
dotnet run -c Release --no-build -- --render-probe
dotnet run -c Release --no-build -- --cache-probe
```

## 1.4 caches and per-response settings — 2026-10-20

Measured on the Windows laptop (i5-8265U, .NET 10.0.13, Release). "Before" is commit `3adc319`
(1.3.0) built from a separate worktree with the same probe source.

| Workload (probe) | 1.3.0 | 1.4.0 |
|---|---:|---:|
| JSON, 20 mixed props (`--render-probe`) | 2,752 B | 2,760 B |
| Typed POCO page (`--render-probe`) | 2,472 B | 2,480 B |
| Partial reload, 2 of 20 (`--render-probe`) | 1,584 B | 1,592 B |
| HTML + Vite tags, 20 props (`--render-probe`) | 2,800 B | 2,824 B |

Timings, from BenchmarkDotNet (`--filter '*JsonTypedPoco*' '*Json20Props*'`), alternating 1.3.0 and 1.4.0 from clean worktrees.
The final 1.4.0 skips two lookups per render that the first 1.4.0 build made (the pages check from DI, the DevTools capture from the
request features) unless that feature is on:

| Round | 20 props, 1.3.0 | 20 props, 1.4.0 | Typed, 1.3.0 | Typed, 1.4.0 |
|---|---:|---:|---:|---:|
| First build, 1 | 15.06 ± 0.30 µs | 14.73 ± 0.22 µs | 10.37 ± 0.21 µs | 12.38 ± 0.87 µs |
| First build, 2 | 28.08 ± 3.03 µs | 16.65 ± 0.81 µs | 10.49 ± 0.39 µs | 10.64 ± 0.21 µs |
| First build, 3 | 15.06 ± 0.22 µs | 14.52 ± 0.25 µs | 10.27 ± 0.19 µs | 10.42 ± 0.21 µs |
| Final, 1 | 16.85 ± 0.24 µs | 14.44 ± 0.29 µs | 9.88 ± 0.17 µs | 11.26 ± 0.41 µs |
| Final, 2 | 16.36 ± 0.32 µs | 18.00 ± 0.34 µs | 13.58 ± 0.42 µs | 11.95 ± 0.20 µs |
| Final, 3 | 17.68 ± 0.28 µs | 15.11 ± 0.28 µs | 9.81 ± 0.19 µs | 9.96 ± 0.08 µs |

The same build moves by 10–90% between processes on this laptop, so single rounds disagree in both directions. Where both sides of a
round ran with a tight error, the typed page is 0.15–0.3 µs (1.5–3%) slower and the 20-prop page is level or faster; that is about
the size of the work added to every render, and below what this machine can resolve. Allocation is exact and is the stable signal.

| Workload (`--cache-probe`) | Without the cache | With the cache |
|---|---:|---:|
| A prop whose loader maps 500 rows | 25,496 B; 123–170 µs | 1,136 B; 5.0–6.3 µs |
| A server-rendered page (64 KiB of HTML, in-memory SSR server) | 3,448 B; 129–221 µs | 1,328 B; 11.6–22.3 µs |

What changed:

- **Per-response settings.** `InertiaResult` holds the SSR cache duration (8 bytes, a `TimeSpan` with a sentinel rather than a
  nullable, which takes 16), and `InertiaRootViewContext` holds it and the CSP nonce (16 bytes). That is the whole allocation difference
  of an ordinary render; the cache checks themselves allocate nothing when no prop uses `Cache()`.
- **Cached props.** A hit writes the stored HTML-safe JSON with `WriteRawValue`: no loader, no serialization. The probe's loader does no
  I/O, so a real query makes the gap wider.
- **SSR cache.** A hit costs a SHA-256 of the page JSON and one `SsrRender`; the probe's SSR server answers from memory, so a real Node
  render (milliseconds) makes the gap far wider.

Reproduce:

```sh
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --cache-probe
```

## Antiforgery, SSR and MVC streaming changes — 2026-10-18

Measured in a cloud Linux container (Intel Xeon @ 2.10 GHz, 4 vCPUs, SDK 10.0.402, .NET 10.0.13), a different and noisier host than
the 1.1 laptop runs below, so compare rows within this section only. Each probe runs three repetitions in one process; "before" is
commit `2b99400` (1.1.0) or, for the large-page probe, the commit before the change, built from a separate worktree with the same
probe source. Allocation is exact; timings vary by tens of percent between runs, so ranges are given.

| Workload (probe) | Before | After |
|---|---:|---:|
| 1 MiB SSR response, gateway (`--ssr-probe`) | 2,100,575 B; 1.36–1.57 ms | 1,051,738 B; 0.48–0.57 ms |
| 1 MiB SSR response, 1.0 buffered reference (`--ssr-probe`) | 4,198,038 B; 2.05–2.45 ms | unchanged (reference) |
| MVC `<inertia />` body, 1 MiB page (`--mvc-probe`) | 3,146,347 B; 1.33–1.37 ms | 80 B; 0.12–0.19 ms |
| MVC `<inertia />` body, 2 KiB page (`--mvc-probe`) | 6,576 B; 1.9–7.8 µs | 80 B; 0.5–0.8 µs |
| HTML render, one 1 MiB prop (`--payload-probe`) | 785–1,107 µs | 581–886 µs |
| JSON render, one 1 MiB prop (`--payload-probe`) | 298–672 µs | 434–568 µs (no clear change) |
| Typed POCO page (`--render-probe`) | 2,592 B; 8.1–10.3 µs | 2,472 B; 6.5–7.9 µs |
| JSON, 20 mixed props (`--render-probe`) | 2,752 B; 11.0–27.5 µs | 2,752 B; 11.3–18.1 µs |
| Partial reload, 2 of 20 (`--render-probe`) | 1,584 B; 5.7–6.8 µs | 1,584 B; 4.7–5.7 µs |
| HTML + Vite tags, 20 props (`--render-probe`) | 2,792 B; 13.5–14.4 µs | 2,792 B; 10.8–14.7 µs |

What changed:

- **SSR.** The response is read into a pooled buffer and `head`/`body` are unescaped once into UTF-8 arrays that the root view writes
  as-is. The 1.1 gateway materialized UTF-16 strings (twice the bytes) and re-encoded them on output; the output re-encoding is not
  part of this probe, so the end-to-end saving is larger than the table shows. `MaxResponseBytes` still bounds the read.
- **MVC.** The `<inertia />`, `<vite />` and `<vite-react-refresh />` tag helpers write pre-encoded UTF-8 through `IHtmlContent` in
  pooled 4 KiB chunks instead of building strings. The probe writes both forms to a `StreamWriter` the way Razor's response writer
  encodes them. The 80 B left is the content object and the decoder.
- **Large pages.** The page buffer starts at each component's recent page size (plus 1/8, at least 4 KiB, at most 8 MiB; it shrinks
  back gradually), so a large page skips the doubling copies from 4 KiB. The HTML render improved; the JSON measurement did not separate
  from noise. Pooled buffers mean this shows in time, not allocation. The probe's HTML allocation (about 546 KiB) comes from the test
  `StreamPipeWriter` over `Stream.Null`; Kestrel's response pipe pools large writes (see the 1.1 Kestrel table).
- **Typed objects.** Members are collected into a pooled array instead of a `yield` iterator: one enumerator less per typed object.
- **Small pages** are otherwise unchanged in allocation; their timings stayed within run-to-run noise.

Not measured with a probe: the session and TempData stores skip loading without their cookie (one distributed-cache read or TempData
decrypt less per request through `UseInertia()`), the SSR bundle check is cached (one `stat` less per server-rendered page), and
`Location()` reads one header instead of parsing nine.

Reproduce:

```sh
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --ssr-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --mvc-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --payload-probe
```

## 1.1 correctness and resource measurements — 2026-10-13

These are local Release measurements, not a production capacity guarantee. The environment was Windows 11
10.0.26300.9550, Intel Core i5-8265U (4 cores/8 threads), SDK 10.0.401, .NET 10.0.12, concurrent workstation GC,
and BenchmarkDotNet 0.15.8. Laptop timing varied substantially; allocation results were more stable.
The in-process toolchain avoids duplicate benchmark project discovery in local worktrees.

Raw measurements are retained in [microbenchmarks](results/1.1-microbenchmarks.csv),
[render probes](results/1.1-render-probe.csv), [SSR probes](results/1.1-ssr-probe.txt), and
[Kestrel load results](results/1.1-kestrel.json). CSV timing/allocation units are retained as printed by BenchmarkDotNet;
its `KB` allocation unit means 1,024 bytes. Error columns expose the uncertainty of the short runs.

### Small pages and regression investigation

The baseline is the repository at `6c3b3ae`. Original production source was extracted into an isolated directory;
only the identical `--render-probe` measurement entry was added to its benchmark project. Three alternating baseline/current
Release processes ran the same mixed 20-prop JSON, partial (`users,count`), and template HTML workloads.
Each method warmed for 2,000 requests and measured 100,000 requests per repetition, with three repetitions per process.
The table uses the mean of repetitions 2 and 3 in each process, then the median of the three process results;
the first repetition, which includes the observed tiered-JIT transition, remains in the raw data.

| Warm render | Original | 1.1 | Original allocation | 1.1 allocation |
|---|---:|---:|---:|---:|
| JSON, 20 mixed props | 12.95 µs | 13.43 µs | 2,744 B | 2,752 B |
| Partial reload, 2 of 20 | 6.10 µs | 6.15 µs | 1,576 B | 1,584 B |
| HTML with Vite tags, 20 props | 14.67 µs | 14.62 µs | 2,784 B | 2,792 B |

An initial short BenchmarkDotNet comparison showed a partial-render regression above 10%. Investigation found
array checks resolving metadata before filtering omitted loaders. Filtering now comes first; omitted types do not
require registered serializer metadata, covered by a regression test. Final short-run partial timings still ranged
from 5.87–8.16 µs (baseline 6.10–7.19 µs). The longer controlled probes did not show a repeatable regression above 10%.
The additional shared-index reference costs 8 bytes on these small pages; the index itself is not allocated.

Inertia middleware now allocates 48 B for write tracking even when an endpoint writes no body; stream/pipe wrappers
are created only when used. The three short-run empty-endpoint measurements were 0.80–1.51 µs.
Non-Inertia middleware requests remained at 0 B and 0.23–0.26 µs. These checks are separate from the render table,
which executes `InertiaResult` directly and does not include the HTTP middleware.

### Payload sizes and shared-prop lookup

The matrix covers 20, 200 and 2,000 props, logical string payloads of 1 KiB, 100 KiB and 1 MiB, and 2 or 32 shared props.
Each combination runs full JSON, typed rows with a loader in each row, and a one-prop partial response.
Logical payload size excludes JSON keys and structural overhead. Three comparable Release runs used one warmup,
three measured 100 ms iterations and the short in-process job.

The 32-shared-prop workload identified repeated scans while building page entries. Pages with at least 200 props
and a shared prefix of at least 32 entries now index shared positions. Smaller pages retain the scan.
For 2,000 props, 32 shares and a logical 1 MiB payload:

| Workload | Before index: median (range) | Final: median (range) | Allocation before → final |
|---|---:|---:|---:|
| Full JSON | 913.8 µs (911.5–1,123.9) | 731.9 µs (620.4–736.2) | 48.55 → 49.66 KiB |
| One-prop partial | 341.9 µs (315.4–347.0) | 143.3 µs (120.4–152.3) | 48.57 → 49.69 KiB |

That is about 20% less full-render time and 58% less partial-render time, with about 1.1 KiB more allocation.
The partial improvement includes the earlier filtering correction. Typed-row pages contain one parent page prop,
so they do not create the index; loading a selected array still loads all its nested loaders under the whole-array contract.
The full matrix and intermediate results are retained rather than extrapolating these improvements to every page.

### SSR streaming and response bounds

The benchmark compares the previous HTTP buffering/read-to-byte-array/deserialization sequence with the real streaming
gateway, using identical source-generated metadata, page bytes, timeout tokens, client factory and a controlled HTTP handler.
The body contains a 1 MiB ASCII string plus JSON framing. It excludes Node rendering and final HTML output.
Three comparable Release runs used one warmup and three measured 100 ms iterations.

| 1 MiB SSR response | Median time (range) | Allocated/request |
|---|---:|---:|
| Buffered reference | 791.4 µs (743.5–831.8) | 4,101.1 KiB |
| Streaming gateway | 941.7 µs (913.5–974.0) | 2,052.5–2,052.8 KiB |

Warm allocation fell by approximately **50%**, exceeding the 40% acceptance target. The microbenchmark's median CPU
time increased by about 19%. A separate three-batch probe (20 warmups, 100 requests per batch) measured 4.20 MB versus
2.10 MB allocated/request and 1.20–1.30 ms versus 1.17–1.28 ms; it also records the first call separately.
This is a memory improvement with a workload-dependent time tradeoff, not an across-the-board speed claim.

`SsrBufferingBenchmarks` disables forced GC between iterations to measure warm pooled-buffer reuse. An exploratory
forced-GC run allocated about 3.79 MiB in streaming, so cold or pressured pools need not achieve the warm 50% saving.
The production byte limit works independently of pooling: declared oversized responses fail before reading, while
unknown or misleading lengths are counted. Success, error, malformed JSON, timeout and cancellation paths have regressions.
The matrix includes oversized fallback, a controlled timeout and request cancellation. A 1 ms configured timeout took
about 15 ms on this Windows timer; it is not a claim of millisecond scheduling precision.

UTF-8 HTML output reserves space for bounded chunks rather than the maximum encoded size of an entire SSR string.
Prop JSON remains buffered so loader failure cannot leave a partly written successful response.

### Redirect state and MemoryPack evaluation

Restored and pending flash/errors now share their effective dictionaries. Pending keys win, restored missing keys are
added once, and getters do not rebuild merged dictionaries. The state-check benchmark allocates 0 B; its near-zero
reported duration can be optimized away and is not a useful speed measurement. Redirect-chain and precedence tests
verify behavior. No cookie, session or TempData format changed.

MemoryPack 1.21.4 is a **benchmark-only** dependency. The compared envelope has 20 restored flash values, 20 error fields,
a pending error override, history flags, and a varying flash string. Arbitrary flash values still require JSON encoding
inside the binary envelope. Setup checks restored state against JSON with `JsonElement.DeepEquals`.
Cookie measurements include data protection and Base64URL encoding with the same protector.

| 1 KiB flash workload | JSON | MemoryPack envelope |
|---|---:|---:|
| Stored bytes | 1,780 B | 2,164 B |
| Protected Base64URL characters | 2,459 | 2,971 |
| Serialize allocation | 6,632 B | 4,824 B |
| Restore allocation | 16,233 B | 17,281 B |
| Protect/encode allocation | 13,490 B | 13,090 B |
| Protect/encode median time | 9.60 µs | 10.80 µs |

Serialization allocation improved by 27%, but protected-cookie allocation improved by only 3%, restoration allocation
increased, and the cookie became larger. With a 16 KiB flash value, serialization allocation improved by about 53%,
but restoration allocation increased by about 52%; protection/encoding was still slower in all three runs.
The binary envelope was 384 bytes larger than JSON at every tested size. These results do not justify a production
codec dependency or storage migration for this workload. They do not rule out MemoryPack for a different, fully typed
application-owned cache. Browser and SSR page transport retain the Inertia JSON protocol.

### Kestrel concurrency and retained memory

`--load` starts an owned, separate Kestrel process on an ephemeral loopback port and stops its process tree afterwards.
The client and server run on the same laptop, so CPU and loopback transfer limit these results. Server allocation counters
exclude client allocations. The endpoints render the mixed 20-prop page or one 1 MiB ASCII string, with two shared props.
For each endpoint, the first request is recorded separately, then 100 warmups precede concurrency levels 1, 32 and 128.
Each level has three two-second traffic windows followed by one second idle. No forced GC runs between windows.

| Payload | Concurrency | Median requests/s | Median p50 / p95 / p99 (ms) | Allocation/request median (range) | GC collections across three windows: Gen0 / 1 / 2 |
|---|---:|---:|---:|---:|---:|
| 20 mixed props | 1 | 3,296 | 0.28 / 0.48 / 0.72 | 3,237 B (3,236–3,245) | 17 / 1 / 0 |
| 20 mixed props | 32 | 22,641 | 1.28 / 2.69 / 3.86 | 3,237 B (3,236–3,267) | 118 / 1 / 1 |
| 20 mixed props | 128 | 25,571 | 4.54 / 8.40 / 10.45 | 3,237 B (3,236–3,263) | 171 / 1 / 0 |
| 1 MiB string | 1 | 529 | 1.36 / 2.27 / 17.73 | 2,221 B (2,212–6,711) | 2 / 1 / 0 |
| 1 MiB string | 32 | 951 | 29.55 / 59.43 / 86.55 | 2,216 B (2,214–91,407) | 7 / 1 / 1 |
| 1 MiB string | 128 | 1,048 | 117.62 / 177.59 / 221.01 | 4,146 B (2,221–225,134) | 7 / 2 / 1 |

Each percentile column is the median of that percentile across the three windows, not a percentile over pooled requests.
The first small-page request took 297 ms, including connection establishment and JIT/metadata initialization.
The first large-endpoint request took 5.95 ms after the small-page workload had already warmed the process;
it is an endpoint-first observation, not a second cold process. The first traffic window at a new concurrency can
still include tiered compilation, connection creation and pool growth; all windows remain in the raw report.

Small-page working sets were approximately 69–79 MiB. Large-page working sets grew from 79 MiB at concurrency 1 to
144 MiB at 32 and 354 MiB at 128, retaining approximately those levels after one second idle. The final GC snapshot
at 128 showed about 669 MiB of managed heap and 531 MiB of LOH; these GC snapshots describe the last collection,
not a current live-object measurement, and need not equal resident working set. The process peak working set reached
354 MiB. This shows why warmed allocation/request alone is not a peak-memory estimate.

Runtime `GCAllocationTick` events sampled about 132 MiB of LOH allocation in the first 32-way large-page window and
377 MiB in the first 128-way window, versus no sampled LOH allocations in their final windows. The raw file retains
sample byte counts, event counts, last-GC LOH size, heap/committed memory, peak working set and idle working set.
These are sampled allocation events, not exact object counts; the event listener and metrics endpoint add measurement
overhead. One-second idle retention is not a memory-leak diagnosis or a guarantee about later pool trimming.
Application payload and concurrency limits still matter. The SSR limit bounds each SSR response, not total page-prop
memory or aggregate concurrent requests. This run establishes a local load baseline; no original-version load comparison,
multi-host load, long soak or production deployment was measured.

### Reproducing the runs

Run from the repository root:

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --render-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --ssr-probe
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --load artifacts/kestrel.json
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --filter '*PayloadBenchmarks*' '*SsrBufferingBenchmarks*' '*StateBenchmarks*' '*MiddlewareBenchmarks*' --inProcess --job short --warmupCount 1 --iterationCount 3 --iterationTime 100
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --filter '*RenderBenchmarks.Json20Props*' '*RenderBenchmarks.PartialReload*' '*RenderBenchmarks.Html20Props*' --inProcess --job short --warmupCount 2 --iterationCount 5 --iterationTime 500
```

Repeat measurement processes three times on an otherwise quiet host. Use the raw ranges and longer probes when
short-run timings disagree; investigate repeatable small-page regressions above 10% before expanding optimizations.

## Historical 1.x measurements

The following results and allocation-tuning history predate 1.1. In particular, the middleware now allocates a write tracker.

Run with:

```sh
cd tests/Inertia.Net.Benchmarks
dotnet run -c Release -- --filter '*' --job short --iterationCount 10
dotnet run -c Release -- --check   # prints what each render benchmark produces
```

**Environment.** BenchmarkDotNet 0.15.8, Windows 11 (10.0.26300), Intel Core i5-8265U 1.60 GHz (laptop, 4 cores/8 threads),
.NET SDK 10.0.401, .NET 10.0.12 (RyuJIT x86-64-v3), ShortRun job with 10 iterations. Laptop timings are noisy (expect ±10%);
the allocation numbers are exact and stable.

**What is measured.** Every render benchmark runs `InertiaResult.ExecuteAsync` on a reused `DefaultHttpContext` whose body is
`Stream.Null`: header parsing, shared props, the prop walk, the pooled page buffer, and the copy to the response. The services are
built once, like a running app: `AddInertia` with two shared props (one static, one per request), a source-generated
`JsonSerializerContext` chained into the HTTP JSON options, and a template root view with a Vite manifest.

The props are built once and reused, so the render rows show Inertia.Net's own cost. **Build 20 props** is the extra cost of a
handler creating the same `InertiaProps` on every request.

The 20 props mix literals (string, int, bool, decimal, DateTimeOffset), arrays, two nested dictionaries, a 10-item typed record
array, two lazy props, an async lazy prop, a Task prop, an always prop, an optional prop, three deferred props in two groups, a once
prop and a merge prop. The typed page is a POCO with seven members, including `Defer`, `Once` and `Merge` props.

## Results

| Benchmark | Mean | Allocated |
|---|---:|---:|
| JSON, 20 mixed props | 13.7 µs | 2,744 B |
| JSON, typed POCO props | 9.5 µs | 2,464 B |
| Partial reload, 2 of 20 props | 6.1 µs | 1,576 B |
| Deferred group load (2 props) | 4.7 µs | 1,584 B |
| HTML + Vite tags, 20 props (template view) | 14.7 µs | 2,784 B |
| *Reference: `JsonSerializer.Serialize` of the same page as plain data* | 9.3 µs | 312 B |
| *Build 20 props (handler side)* | 0.9 µs | 4,232 B |
| Middleware: endpoint only (baseline) | 40 ns | 0 B |
| Middleware: `UseInertia`, non-Inertia request | 193 ns | 0 B |
| Middleware: `UseInertia`, Inertia request (version check) | 345 ns | 0 B |
| Parse partial-reload headers (`InertiaRequest`) | 460 ns | 272 B |
| Match 20 dot paths against only + except filters | 190 ns | 0 B |

A full 20-prop render costs about 1.5 times what serializing the finished page as plain data costs, and it allocates about
2.7 KB per request regardless of payload size. The page JSON is written to a pooled buffer, not allocated. The middleware
allocates nothing.

## Allocation tuning (before and after)

The "before" numbers are from the same benchmarks run on the Phase 2 code (main @ 0577c2b).

| Benchmark | Before | After | Change |
|---|---:|---:|---:|
| JSON, 20 mixed props | 6.18 KB | 2.68 KB | −57% |
| JSON, typed POCO props | 3.98 KB | 2.41 KB | −39% |
| Partial reload, 2 of 20 | 4.98 KB | 1.54 KB | −69% |
| Deferred group load | 4.99 KB | 1.55 KB | −69% |
| HTML + Vite tags, 20 props | 6.41 KB | 2.72 KB | −58% |
| Parse partial-reload headers | 536 B | 272 B | −49% |
| Build 20 props (handler side) | 4.48 KB | 4.13 KB | −8% |
| JSON, 20 mixed props (time) | 18.5 µs | 13.7 µs | −26% |
| Partial reload, 2 of 20 (time) | 8.1 µs | 6.1 µs | −25% |

The changes, in the order they were measured:

1. **Round 1** (JSON 20 props: 6.18 KB → 3.44 KB; partial reload: 4.98 KB → 2.30 KB).
   - The prop entry list is sized up front.
   - A cached `errors` prop is used when there are no errors, instead of allocating a dictionary and an `Always` wrapper per request.
   - `InertiaProps`/`Dictionary` values are enumerated with the struct enumerator, not the boxed interface one.
   - `JsonTypeInfo.Properties` is walked with an index, because `foreach` over the `IList` boxes an enumerator.
   - Several `x ?? []` fallbacks are removed. For `List`/`Dictionary`, those allocate a new empty collection on every call (merge metadata, request shared props).
   - Sync `Func<T>` loaders are stored as they are, instead of being wrapped in a closure (−350 B on the handler side).
   - The `X-Inertia-Partial-*` list headers are parsed into an exact-size array, without an intermediate `List` (536 B → 272 B).
   - The template path is cached per root view name, instead of calling `Path.Combine` per request.
2. **Round 2** (JSON 20 props: 3.44 KB → 2.68 KB; partial reload: 2.30 KB → 1.54 KB). The key-to-position dictionary used for
   shared/page prop overrides is gone. Page prop keys are unique by construction, so an override can only hit one of the few
   errors/shared entries at the front of the list, and a linear scan of that prefix is enough.

What remains per request: the `InertiaResult`, the prop entry list, `Utf8JsonWriter`, the props walker, the `sharedProps` list,
the metadata paths that the page actually emits, and boxed value-type results of lazy props.

## Safe integer DOM serialization — 2026-11-04

The standalone `--bigint-dom-probe` writes an already-parsed `JsonElement` array containing 500 safe integers through
`BigIntegerConverters.WriteElement`. It reuses one 4 KiB output buffer and JSON writer, warms up for 1,000 operations, then
records three samples of 5,000 operations per child process. Four before/after pairs alternate execution order, giving twelve
samples per variant. Every sample verifies identical output. JSON parsing, buffer construction and reporting are outside the
measurement; allocation uses the synchronous thread's `GC.GetAllocatedBytesForCurrentThread` counter.

| Workload | Before B/op | After B/op | Before µs/op | After µs/op | Median paired time change |
|---|---:|---:|---:|---:|---:|
| 500 safe integer DOM tokens, reused writer | 15,920 | 0 | 124.483 | 31.874 | −73.9% |

Times are absolute medians; the paired change is the median of the four within-pair ratios of each child's median. The shortcut
avoids `GetRawText` and `BigInteger.TryParse` for safe `Int64` tokens, while still writing their original JSON token. Regression
tests cover both safe boundaries, negative zero, unsafe integers, decimals and exponent notation. The optimized path leaves
decimal and exponent tokens unchanged rather than rounding them through a `double`.

These four pairs are a smaller check than the 32-round measurements elsewhere in this report, with no confidence interval and
no CPU affinity. They establish the allocation saving for this reused-buffer DOM fixture, not a general rendering speed-up,
HTTP throughput, cold-start allocation or performance for unsafe integers and typed numeric props. Builds, tests and other
repository probes were paused during these timed pairs; virtual-host scheduling and frequency remain uncontrolled.

Environment: Ubuntu 24.04.5, Linux 6.8.0-147, x64 virtual machine reporting an AMD EPYC processor and eight logical CPUs,
SDK 10.0.403, net10.0 runtime configuration, no processor-count or GC environment overrides. The before converter source is
`79e83fd:src/Inertia.Net/BigIntegerConverters.cs`; the after source is `3258666:src/Inertia.Net/BigIntegerConverters.cs`.
Both builds use the same DOM probe source; other core and benchmark changes outside this isolated path are not exercised.
The [raw samples and summary](results/2026-11-review-bigint) include assembly SHA-256 hashes, environment and all pair results.

To reproduce one variant, build the current benchmark sources with the chosen converter source, then run from the repository
root. Use separate output directories for the before and after builds, and alternate their processes for the paired comparison.

```sh
dotnet build tests/Inertia.Net.Benchmarks/Inertia.Net.Benchmarks.csproj -c Release -warnaserror
dotnet tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll --bigint-dom-probe
```

## Small render allocation candidates — 2026-11-04

These measurements isolate phase 3.4 against the tested phase 2 adapter (`6ab0a71`), excluding the other phase 3 changes.
Two independent processes each run 32 alternating-order paired rounds after warmup. Both assembly contexts use a byte-identical
benchmark DLL; only the adapter differs. Absolute medians below are from run 2, while time changes are medians of within-round
ratios. They need not equal ratios of the displayed absolute medians.

| Workload | Before B/op | After B/op | Before ms/op | After ms/op | Run 1 paired time change | Run 2 paired time change |
|---|---:|---:|---:|---:|---:|---:|
| JSON, 20 mixed props (control) | 1,736 | 1,736 | 0.100652 | 0.093232 | −2.9% | −3.6% |
| One yielding sequential loader (control) | 1,576 | 1,536 | 0.042241 | 0.042242 | −1.0% | −3.7% |
| Eight scroll props, append wrappers | 6,664 | 6,088 | 0.072809 | 0.069501 | −2.2% | −3.4% |
| Eight scroll props, prepend wrappers | 6,880 | 6,112 | 0.032029 | 0.029354 | −6.2% | −5.4% |
| Eight custom-converter properties | 408 | 152 | 0.012327 | 0.011163 | −9.3% | −10.5% |
| Waiter attempts an already-owned fill | 96 | 0 | 0.000078 | 0.000026 | −63.5% | −66.3% |
| 32 synchronous planned cache hits | 1,688 | 1,688 | 0.041720 | 0.041642 | −0.6% | −1.3% |

Scroll metadata now passes its wrapper as a suffix instead of allocating a temporary list. Converter-bearing typed members
carry serializer metadata in pooled entries instead of boxing a wrapper per member; converter options still preserve instance
identity. The synchronous serializer helper and indexed entry loop avoid enlarging suspended loader state. A contending fill
checks for the existing completion source before allocating a candidate. The ordinary mixed JSON control remains unchanged
in allocated bytes. These targeted warm measurements do not establish a general rendering speed-up or HTTP throughput gain.
Pooled entries grow from 24 to 32 bytes, so the member saving does not imply a smaller cold or concurrent pool footprint.

The planned-hit memo candidate was rejected despite a measured 1,688 → 920 B saving for 32 hits. The default memory store boxes
its prop key per lookup, but keeping the earlier hit ignores invalidation by a sequential loader before that prop is written.
Both `RemovePropAsync` and `RemoveByTagAsync` regressions failed against the candidate; the final implementation preserves the
second lookup. General converter deduplication by type was also left unchanged because instances can carry different settings.

Environment: Ubuntu 24.04, Linux 6.8.0-147, x64 KVM virtual machine reporting an AMD EPYC processor and eight logical CPUs,
SDK 10.0.403, .NET 10.0.14, workstation GC. Each process uses CPU 7 and `DOTNET_PROCESSOR_COUNT=1`. Repository builds, tests
and other probes were paused during final pairs; idle docs/MCP servers remained. Virtual-host scheduling, frequency and unrelated
host activity are uncontrolled. Allocation uses process-wide `GC.GetTotalAllocatedBytes(true)` with warmed pools and reused props.
The [raw pairs, rejected-candidate evidence, environment and reproducible summary](results/2026-11-small-allocations) include DLL
hashes and bootstrap intervals. The unchanged JSON control still moves in time; avoid treating these synthetic ratios as a
production latency guarantee.

## Notes for apps

Most per-request allocation in a real handler is the props themselves (see "Build 20 props"), not the render.

## Review fixes: dictionary keys and render controls — 2026-11-04

Baseline is `2dd4a4b` (1.6.2); current contains phases 1–3. Both variants compile identical benchmark fixtures, including
`Dictionary<Guid, BenchRow>` with 500 entries. Two independent processes warm each variant and run 32 alternating-order paired
rounds. Task builds, tests and sample servers were stopped during measurement. CPU 7 was selected with `taskset -c 7` and
`DOTNET_PROCESSOR_COUNT=1`; unrelated idle host services remained. Environment and core/fixture DLL hashes are retained with
the samples. This is warm in-process rendering into `Stream.Null`, using reused contexts, not Kestrel throughput or production latency.

Absolute medians below use run 2; time changes are medians of within-round ratios, which need not equal ratios of the absolute medians.

| Workload | Before B/op | After B/op | Before ms/op | After ms/op | Run 1 paired time | Run 2 paired time |
|---|---:|---:|---:|---:|---:|---:|
| JSON, 20 mixed props | 1,736 | 1,736 | 0.089828 | 0.088965 | -1.6% | -0.6% |
| Partial reload, 2 of 20 | 568 | 568 | 0.037944 | 0.037323 | +4.3% | +2.7% |
| HTML + Vite, 20 props | 1,800 | 1,800 | 0.148665 | 0.146547 | +0.8% | -4.4% |
| Plain STJ control | 312 | 312 | 0.043368 | 0.037998 | -0.4% | -3.3% |
| Integer-key dictionary, 1,000 props | 176,592 | 166,688 | 2.483669 | 1.043381 | -52.2% | -53.7% |
| GUID-key dictionary, 500 rows | 140,712 | 140,304 | 1.816794 | 1.254569 | -28.5% | -33.0% |
| 20 immediately completed parallel loaders | 3,992 | 4,152 | 0.027631 | 0.028079 | -0.5% | +1.0% |
| 3 yielding parallel loaders | 3,720 | 3,704 | 0.043652 | 0.039732 | +1.1% | -3.1% |

The integer and GUID rows show consistent improvements in both runs. Their run 2 exploratory 95% bootstrap intervals are
−60.5% to −51.6% and −40.4% to −27.6%, respectively. Ordinary render allocation is unchanged; ordinary-render and parallel
timing intervals include zero. The untouched STJ control moves −3.3% in run 2, demonstrating host variation. These measurements
do not establish a general rendering speed-up or rule out every small regression.

Retaining failure paths adds 160 B per 20 immediately completed parallel loaders (8 B per planned entry); root path strings are
reused. Three yielding loaders show a net 16 B reduction: 24 B of added planner state is offset by the 40 B entry-loop saving.
Nested parallel paths may additionally allocate path strings and are not quantified by these rows. GUID names retain their exact
STJ spelling; common integer formatting also benefits from the runtime's small-integer string cache. Key-converter and read-only
date-format regressions compare names directly against STJ, and Native AOT smoke covers GUID and read-only date dictionaries.

The earlier standalone SSR cached/stale probe remains 664 B/request before and after; it measures hits while a refresh claim is
retained, not background execution. The gated HTTP/1.1 integration test establishes that response completion no longer waits for
the refresh. No network latency improvement is inferred from the cache probe.

Raw samples, deterministic 5,000-resample summary (seed 20261104), environment, and standalone render/cache probes:
[results/2026-11-review-fixes](results/2026-11-review-fixes). Reproduce the paired run with `--review-comparison <variants> <output>`,
where `<variants>/baseline` and `<variants>/current` contain the respective checkouts and identical fixtures, followed by
`python3 tests/Inertia.Net.Benchmarks/results/2026-11-review-fixes/summarize.py`. See the dedicated DOM and small-allocation
sections for their separately isolated measurements and rejected cache-hit memoization experiment.
