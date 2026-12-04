# Startup, memory at rest, live fan-out, wrappers — research notes

Checkout: detached `main` 3bbe479, Release, .NET 10.0.x runtime, Linux 6.8, 8 vCPU shared VM. Load average 6–26 during runs,
so wall-clock times are reported but not relied on; CPU time, JIT counts, RSS/PSS, allocations and instructions are the evidence.

## Files

- `t1-lazy-dataprotection-keyring.patch` — AddInertia drops `DataProtectionHostedService` when it is the one adding data protection.
- `l1-sse-stream-loop-no-per-event-alloc.patch` — SSE stream loop waits on the queue only; the idle ping goes through the queue.
- `probes/StartupProbe` — minimal app (plain | inertia), phase marks + JIT counts; `drive.py N label=dir:mode[:ENV=V]...` runs fresh
  processes interleaved; `summarize.py` prints medians [min-max]. Flags: `PROBE_DP=1` (plain + AddDataProtection),
  `PROBE_NODPHS=1` (remove the DP hosted service), `PROBE_ASMTRACE=1` (assembly-load stacks), `NO_INERTIA`/`PLAIN_DEPS` (AOT size).
- `probes/LiveProbe` — N subscribers running the real `StreamAsync` + `SseFormatter` into a counting stream; publishes through
  `IInertiaLive` → relay → `SseLiveConnections`. Needs `probes/harness-internalsvisibleto.patch` (harness only).
- `probes/WrapperProbe` — one app, same Users page via Minimal API / MVC / FastEndpoints plus plain JSON per framework; `drive.py`
  measures server allocated bytes (`GC.GetTotalAllocatedBytes(true)`), CPU and `perf stat instructions:u` per request.
- `raw/` — `run1.json` (attribution variants, n=15), `run-t1.json`, `run2.json`/`run2.md` (final base vs T1 vs R2R, n=20),
  `files.json` (per-mapping RSS), `live-runs.txt` (base vs L1, 5 interleaved runs), `wrap.txt`, `wrap-razor.txt`, `aot.json`.

## Startup / at rest (run2.md, n=20 interleaved, JIT, server GC)

| | plain | Inertia base | base again | T1 | base R2R | T1 + R2R |
|---|---:|---:|---:|---:|---:|---:|
| RSS MB | 64.7 | 78.8 | 79.0 | **68.8** | 79.5 | 69.7 |
| PSS MB | 23.4 | 28.4 | 29.0 | 25.7 | 29.4 | 26.0 |
| Private dirty MB | 18.6 | 22.3 | 22.5 | 20.5 | 22.1 | 20.1 |
| CPU ms to ApplicationStarted | 260 | 380 | 375 | 340 | 360 | 325 |
| methods JITted at started / at rest | 234 / 915 | 488 / 1438 | 491 / 1440 | 459 / 1408 | 328 / 1017 | 297 / 986 |
| assemblies loaded | 83 | 95 | 95 | 92 | 95 | 92 |
| timers / threads | 0 / 27 | 0 / 27 | | 0 / 27 | | |

RSS delta by mapping (files.json, inertia minus plain, KB): libcrypto 3624, System.Private.Xml 3092, JIT code
(memfd:doublemapper) 2280, System.Security.Cryptography 948, System.Net.Http 880, native heap 848, DataProtection 572,
Xml.Linq 508, Diagnostics.Process 324, Extensions.Http 296, libssl 288, Channels 284, RateLimiting 256, Caching 284.

Who loads what (PROBE_ASMTRACE): Caching/Net.Http/Extensions.Http/DataProtection.Abstractions at `AddInertia` registration;
Xml + Cryptography by the framework's DataProtectionHostedService (key ring load at startup); Channels by InertiaRefreshQueue ctor;
Diagnostics.Process by `ViteDevServer.StartAsync` (async state machine, even with StartDevServer off); RateLimiting by `SsrEndpoint`
built in the `SsrGateway` ctor on the first HTML render even with SSR off.

## Live fan-out (live-runs.txt) — see report tables. Wrapper overhead — wrap.txt / wrap-razor.txt.

## Tests run on the trials (both patches applied)

`dotnet build Inertia.Net.slnx -c Release -warnaserror` clean; `Inertia.Net.IntegrationTests` net10.0 938/938 passed (includes
LiveSse stream, ping, expiry and resync tests); `Inertia.Net.Tests` net10.0 1089/1089 passed. net11.0 targets not run.
