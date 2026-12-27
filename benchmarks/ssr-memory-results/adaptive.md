# Throughput as an embedded pool grows

The [scheduled-load sweep](worker-sweep.md) varied the worker **cap**.
Here each fresh JIT host keeps one adaptive pool with a minimum of one,
maximum of ten and `MaxActive` of ten. Both engines use the published
1.14.0 packages, the same embedded React bundle and required, uncached
SSR for `/todos` (25 rows). Workstation GC; Linux CPUs 0–5 for the app
including the renderer, 6–7 for the controller and Node 26.15.0 driver.

## Measurement context

The December 18, 2026 run used .NET 10.0.16 on an AMD EPYC Linux x64 VM.
The shared-store campaign (PID 2337294, started 03:26:51 UTC) also used
CPUs 0–5 and 6–7. Its process lifetime identifies overlap, not continuous
load. The traces record UTC at each observation and monotonic timings
within each process. Interpret these as observations on a shared host;
the runs do not establish uncontended capacity.

## Results

[Raw traces](adaptive.jsonl) cover 07:44:39–07:49:18 UTC on December 18, 2026.
The shared-store campaign process was alive throughout. Each cell gives
the median (minimum–maximum) across three fresh processes.

| Engine | Workers | Responses/s | App cores | Peak RSS (MiB) |
|---|---:|---:|---:|---:|
| v8 | 1 | 652.71 (521.66–673.00) | 1.37 (1.36–1.38) | 134.62 (134.20–135.97) |
| v8 | 2 | 1156.77 (957.71–1485.04) | 1.82 (1.69–2.00) | 160.11 (157.12–160.54) |
| v8 | 4 | 2705.74 (1892.22–2942.82) | 2.97 (2.66–2.98) | 202.78 (201.50–203.61) |
| v8 | 6 | 3625.57 (1459.58–4224.67) | 3.71 (2.46–3.85) | 240.59 (239.48–241.21) |
| v8 | 8 | 4769.40 (3302.10–5661.53) | 4.25 (3.65–4.53) | 276.52 (272.37–277.17) |
| v8 | 10 | 5966.96 (5406.91–6278.65) | 4.68 (4.51–4.71) | 310.65 (308.24–312.20) |
| quickjs | 1 | 105.36 (103.39–115.98) | 1.28 (1.27–1.29) | 92.63 (92.31–92.81) |
| quickjs | 2 | 232.56 (217.35–238.40) | 1.96 (1.95–1.96) | 98.13 (98.06–98.31) |
| quickjs | 4 | 443.95 (406.75–459.23) | 3.75 (3.70–3.84) | 111.06 (110.01–111.31) |
| quickjs | 6 | 562.34 (450.80–632.78) | 4.69 (4.46–4.71) | 121.81 (120.76–122.81) |
| quickjs | 8 | 592.51 (590.78–730.11) | 5.11 (5.03–5.20) | 133.43 (131.63–138.31) |
| quickjs | 10 | 711.28 (657.13–751.04) | 5.44 (5.33–5.62) | 148.06 (147.63–148.94) |

All 54 growth transitions and 36 windows passed verification.
There were 308,456 timed completions and 186 drain completions.
Including references, warmup and growth bursts, the driver checked
517,057 responses. QuickJS reported 41 replacements across its three runs.

## What a window measures

- Start at one worker. Between windows send waves of up to 32 concurrent
  requests for V8 or 16 for QuickJS for 55 ms, drain, check metrics and pause 35 ms if still waiting
  for growth. The library samples queue pressure and checks headroom. The
  probe uses its one-second cooldown and five-second idle timeout. No pool
  settings change during a run.
  An [earlier V8 attempt](adaptive-excluded.jsonl) with 16 clients per wave reached nine workers
  but did not observe a tenth within 30 seconds. Its partial windows
  are excluded.
- Each `growth` record brackets a single observed `worker/grow` increment
  between `previous.from` and `next.to` (monotonic milliseconds relative
  to the driver origin). These are observation bounds, not exact event
  timestamps. The initial minimum plus successful additions gives pool size.
  Retirement, failed growth, skipped counts or unexpected worker events
  invalidate the run. QuickJS replacements are counted separately: a slot
  can be temporarily unavailable while its runtime is rebuilt.
- At 1, 2, 4, 6, 8 and 10 observed workers, use that many closed-loop
  clients for one second of warmup and five seconds of measurement.
  Before warmup and after drain the worker count must match. Every HTTP
  response must be 200 and byte-identical to the checked SSR reference.
  Reconcile all responses including the reference, bursts, warmup and
  drain against `rendered/ok` at every snapshot.
- Throughput counts verified completions during the measured interval,
  including requests in flight at its start, excluding drain. Use actual
  monotonic elapsed time for both responses/s and average app CPU cores
  (`/proc` user + system ticks divided by ticks/s and elapsed seconds).
  Peak RSS is the largest process RSS sample at either boundary or
  about every 50 ms in between. RSS includes prior steps and native
  allocations; it is not incremental memory per worker.
- Window order, client concurrency, pool size and process age change
  together. This does not isolate a worker effect or establish saturation.
  Rounds use fresh processes and reverse engine order in round two.

## Reproduce from the repository root

Use Linux x64, Python 3.11+, the repository SDK, .NET 10 and Node 26.15.1.
Start a new trace directory when changing Node versions.

```sh
(
  cd tests/Inertia.Net.HostingProbe/ClientApp
  npm ci --no-audit --no-fund
  npx vite build
  npx vite build --mode embedded-ssr
)
dotnet publish tests/Inertia.Net.HostingProbe -c Release -warnaserror \
  -p:HostingProbeEmbeddedSsr=true -p:HostingProbePackageVersion=1.14.0 -o artifacts/adaptive
bench=benchmarks/ssr-memory-results
out=artifacts/adaptive-traces
python3 "$bench/adaptive.py" artifacts/adaptive/Inertia.Net.HostingProbe.dll "$out"
cat "$out"/{1-v8,1-quickjs,2-quickjs,2-v8,3-v8,3-quickjs}.jsonl > adaptive.jsonl
python3 "$bench/check-adaptive.py" < adaptive.jsonl
```

Use a new directory. To resume with identical settings, archive any
`.partial` file outside it and rerun. Completed processes are skipped.
The verifier requires all six traces in launch order, including all
54 observed transitions and 36 windows.
