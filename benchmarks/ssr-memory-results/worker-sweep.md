# Matched offered load: fixed and adaptive workers

This is separate from the [closed-loop chart](README.md).

## Embedded results, 17 December 2026

The [72 primary trials](worker-sweep-6-2.csv) cover two engines, six caps,
two pool policies and three fresh processes per combination. The JIT host
used the 1.14.0 adapter code, published native libraries and the same React
bundle as the 6+2 chart. Across 1,814,400 scheduled arrivals, 1,681,625
finished inside the window and 617 during drain. The driver skipped 132,158
arrivals. No dispatched request failed response validation.

| Engine | Timed successes | Drain | Skipped | Workers added / retired | Replacements |
|---|---:|---:|---:|---:|---:|
| V8 | 1,500,069 | 341 | 119,590 | 57 / 57 | 0 |
| QuickJS | 181,556 | 276 | 12,568 | 43 / 43 | 103 |

All 100 extra workers retired during idle. At a cap of ten, the adaptive
pools used fewer workers than the fixed pools even **before** retirement:
V8 had six or seven workers and QuickJS had four or five. The table shows
the median and range of RSS after 15 seconds idle across three runs.

| Cap ten | Fixed MiB | Adaptive MiB |
|---|---:|---:|
| V8 | 313.14 (309.01–318.37) | 228.48 (215.32–233.61) |
| QuickJS | 141.20 (140.28–141.39) | 112.27 (111.21–118.01) |

This difference includes both lower peak worker counts and retirement.
It does not isolate memory returned per retired worker. Avoid ranking the
policies by throughput or latency: p99 driver lag exceeded 25 ms in 19 of
72 trials. We repeated both policies at every affected cap, keeping the
[V8](worker-repeat-v8.csv) and [QuickJS](worker-repeat-quickjs.csv)
observations separate. Fourteen of 20 repeats also exceeded that threshold.
Use the raw counts and ranges when assessing the offered-load shortfall.

## HTTP results, 17 December 2026

The [72 HTTP trials](worker-http-6-2.csv) used one active slot per endpoint
and 800 scheduled requests/s. Each layout has 18 fresh processes across the
six worker counts. Of 1,728,000 arrivals, 1,537,122 completed in the window,
721 drained and 190,157 were skipped. All dispatched responses passed
validation. No renderer was replaced.

| Renderer | Timed successes | Drain | Skipped | Trials with p99 arrival lag >25 ms |
|---|---:|---:|---:|---:|
| Managed Bun | 367,063 | 214 | 64,723 | 11 |
| Bun sidecar | 387,211 | 193 | 44,596 | 11 |
| Managed Node | 396,736 | 164 | 35,100 | 12 |
| Node sidecar | 386,112 | 150 | 45,738 | 9 |

Increasing the number of endpoints reduced median queue time between one
and ten workers in all four layouts. It also raised summed idle RSS:

| Renderer | Queue ms, 1 → 10 | Idle MiB, 1 → 10 |
|---|---:|---:|
| Managed Bun | 48.23 → 0.67 | 169.17 → 752.95 |
| Bun sidecar | 55.76 → 0.54 | 166.58 → 740.74 |
| Managed Node | 39.32 → 0.10 | 216.00 → 1,012.73 |
| Node sidecar | 45.47 → 0.45 | 192.89 → 969.23 |

These are medians of three trials per endpoint count. Arrival lag exceeded
the threshold in 43 of 72 trials. The skipped arrivals changed the traffic
reaching the app; the figures do not establish an optimum worker count.

## Reproduce

Use the same Linux machine and bundle throughout. Build the React client and embedded SSR bundle
as in the chart instructions, then publish the JIT host with both native engines.
Verify that the output contains `ssr/embedded.js`, `ssr-embedded.mjs`, the
client manifest and both released native libraries. Run one command at a time
from the repository root with .NET 10, Python 3.11+, Node and Bun on PATH.

```sh
dotnet publish tests/Inertia.Net.HostingProbe -c Release -warnaserror \
  -p:HostingProbeEmbeddedSsr=true -o artifacts/worker-host
host=artifacts/worker-host/Inertia.Net.HostingProbe.dll
bench=benchmarks/ssr-memory-results
python3 "$bench/worker-sweep.py" "$host" workers.csv
python3 "$bench/check-workers.py" workers.csv
python3 "$bench/check-workers.py" workers.csv --csv > worker-ranges.csv
python3 "$bench/worker-sweep.py" "$host" http.csv --http
python3 "$bench/check-workers.py" http.csv --http
python3 "$bench/check-workers.py" http.csv --http --csv > http-ranges.csv
```

Each command creating a CSV requires a new path. The validator requires all
three rounds, including the reversed second round. A partial CSV or short
diagnostic does not qualify. Compare paired runs within an engine. Report
ranges as well as medians and inspect dropped arrivals before comparing tails.
After an interruption, `--resume` skips accepted rows in the same CSV. Use
only with the same host, binaries, affinity and settings. The initial validator
rejected an otherwise successful first QuickJS attempt for four normal worker
replacements. The revised runner records `replacements` across the whole
process, including warmup. QuickJS recycles by default after 1,000 renders per
worker. The 12 preceding V8 trials passed a zero-replacement check.
`--csv` reports each metric's minimum, median and maximum across processes.
`high_lag_trials` counts trials where p99 arrival lag exceeded 25 ms.
Keep flagged trials in the primary dataset and report any repeat pairs separately.

## Design

- Six CPUs for app and renderers, two for the controller and Node load driver.
  On the December host these are 0–5 and 6–7. The probe uses workstation GC,
  required SSR and no HTML cache. Every successful `/todos` response must match
  the driver's reference HTML with 25 rendered rows. Reconcile requests with
  server `rendered/ok` counts after drain.
- Fresh hosts at 1, 2, 4, 6, 8 and 10 workers. Embedded `MaxActive` equals
  the cap. The adaptive minimum is one. A one-second cooldown and five-second
  idle timeout exercise retirement within a 15-second idle observation.
  These are accelerated test settings. The cap-one pair controls for the
  overhead of enabling the experimental policy without permitting growth.
  HTTP pools use one active slot **per endpoint**, independent of pool size.
- Three seconds of warmup, then a fresh driver for 30 seconds. V8: 1,500/s;
  QuickJS: 180/s; managed and sidecar Node and Bun: 800/s. Each driver first
  fetches an untimed reference. Arrivals follow a fixed schedule, with at most
  32 outstanding. `dropped` counts slots skipped at the cap or after the
  deadline. These are unserved arrivals, not successful responses or HTTP
  errors. A matched schedule does not imply matched delivered traffic.
- `completed` counts successes before the deadline. `drain` counts later
  successes. `offered = completed + drain + dropped` is required with no
  errors. Percentiles cover all dispatched successes, including drain, from
  scheduled arrival through receipt; `lag_p99_ms` measures scheduling lag.
  Missed slots have no latency sample. This differs from the chart's timed
  completion cohort.
- `queue_samples` counts gateway waits after immediate slot acquisition
  failed. `queue_mean_ms` divides total gateway wait by all measured driver
  renders including its one reference; immediate acquisition contributes zero.
  `queue_ge_1ms` counts waits of at least one millisecond. Worker counters
  separate warmup growth, subsequent growth, retirements through drain and
  retirements during idle. The validator checks that all extra workers retired.
- CPU is average cores, not percent. App and separate HTTP renderer CPU use
  `/proc` user and system deltas around the driver process, including startup
  and drain. Embedded CPU is part of app CPU. Driver CPU is its process usage
  from scheduling through drain divided by nominal window length. `peak_mib`
  samples summed RSS about every 50 ms; `end_mib` and `idle_mib` are snapshots
  after drain and after idle, without forced collection. Shared pages can be
  counted multiple times. Idle RSS is not a live-object or leak measurement.
