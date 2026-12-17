# Mixed SSR cache hits and startup warmup

## Results, 17 December 2026

[Raw trials](mixed-hit-6-2.csv) · [Ranges and medians](mixed-hit-ranges-6-2.csv)

Across all six renderer layouts, **30 of 30** first visits with HTML
prewarming hit the cache. Without it, all 132 first visits required a
render, including the 12 trials that warmed workers alone. Use HTML
prewarming when the first visitor should receive cached HTML. Warming
workers prepares the renderer for a miss.

The 162 trials scheduled 486,000 requests: 484,104 completed within the
30-second windows and 1,896 during drain. Server counters recorded
307,080 cache hits and 178,920 renders. Every trial matched its target
hit count, including drain. All dispatched responses in these completed
trials passed byte validation.

| Renderer | Trials | Cache hits | Renders | Timed completions | Drain | Late trials |
|---|---:|---:|---:|---:|---:|---:|
| V8 | 39 | 74,520 | 42,480 | 116,963 | 37 | 32 |
| QuickJS | 39 | 74,520 | 42,480 | 115,191 | 1,809 | 38 |
| Managed Node | 24 | 44,010 | 27,990 | 71,986 | 14 | 13 |
| Node sidecar | 18 | 35,010 | 18,990 | 53,981 | 19 | 18 |
| Managed Bun | 24 | 44,010 | 27,990 | 71,989 | 11 | 16 |
| Bun sidecar | 18 | 35,010 | 18,990 | 53,994 | 6 | 12 |

In 129 of 162 trials, p99 driver delay exceeded the 10 ms between
scheduled arrivals. Don't use these timings to rank engines or choose
between fixed and adaptive pools.

## Embedded startup

The fixed-pool 50% comparison used three fresh processes for each of four
startup settings on both embedded engines.

The table gives median milliseconds across those three processes. Readiness
includes startup work; the first visit starts **after** readiness.

| Worker warmup | HTML prewarm | V8 ready | V8 first visit | QuickJS ready | QuickJS first visit |
|---|---|---:|---:|---:|---:|
| Off | Off | 580.5 | 189.6 | 1,671.8 | 531.2 |
| On | Off | 1,500.1 | 110.7 | 1,116.6 | 91.3 |
| Off | On | 1,315.5 | 33.1 | 1,037.4 | 40.2 |
| On | On | 2,458.6 | 51.6 | 1,281.8 | 42.6 |

For V8, prewarming HTML alone moved work before the first visitor: median
readiness rose from 581 to 1,316 ms while the median first visit fell from
190 to 33 ms. The QuickJS HTML-only readiness observations ranged from
842 to 10,590 ms. Host contention makes the timings diagnostic; the cache
outcomes are the more reliable guide to which feature to use.

## Run history and limitations

The third-round Node sidecar trial at 0% hits reached the driver's
10-second socket timeout after 134 completed windows. The interrupted
attempt produced no complete counters and is excluded from the CSV.
The host's default Node installation changed during the initial run.
The runner did not capture a per-process Node version, so the first two
Node rounds cannot be attributed to a single patch version. Recovery
pinned Node 26.15.0 and retained the original request deadline. The final
28 windows resumed at the interrupted configuration. The first 134 rows
remained byte-for-byte identical.

## Reproduce

Use the [worker sweep's host build and prerequisites](worker-sweep.md).
Run from the repository root with six CPUs for the app and renderers and
two for the Python driver. Pin the runtime binaries on `PATH` for the
entire campaign, including resumes. Each output path must be new.

```sh
host=artifacts/worker-host/Inertia.Net.HostingProbe.dll
bench=benchmarks/ssr-memory-results
python3 "$bench/mixed-hit.py" "$host" smoke.csv --smoke
python3 "$bench/mixed-hit.py" "$host" mixed.csv
python3 "$bench/mixed-hit.py" mixed.csv --check --summary ranges.csv
```

The smoke check uses 22 one-second windows at 50% hits. The full schedule
uses 54 configurations and three fresh-process rounds, reversing the second
round. After an interruption, repeat the full command with `--resume` on
the same machine and build. It checks the completed prefix before appending.
`--check` reads the CSV without starting any hosts.

## What the measurements include

- Each pool has a cap of four. V8 and QuickJS use fixed and experimental
  adaptive pools. Managed and sidecar Node and Bun use fixed pools.
  The base schedule targets 0%, 50%, 90%, 99% and 100% cache hits.
- At 50%, compare each fixed pool with and without HTML prewarming.
  Embedded and managed pools also exercise worker warmup alone and together
  with HTML prewarming. External sidecars have no managed worker warmup.
  `ready_ms` includes process startup and waiting for the configured warmup.
  Compare it alongside `first_ms`, the first external `/todos` request.
  That request must hit the cache only when HTML prewarming was enabled.
- The first visit establishes the reference HTML and primes the cache.
  `burst_ms` measures time to finish 16 concurrent hot requests. Neither
  the first visit nor this burst counts toward the timed hit ratio.
- The driver schedules 100 requests/s for 30 seconds. Each block of 100
  permutes hot `/todos` visits and unique `?visit=N` misses. The driver
  checks the exact rendered bytes including the URL. Server counters must
  confirm the expected hits and renders, including requests finishing in
  drain. The full schedule requires 307,080 hits and 178,920 renders.
- The driver queues work for up to 16 threads without dropping arrivals.
  `completed` and `rps` exclude drain. Latencies include driver delay and
  drain, measured from scheduled arrival to response completion.
  `late_trials` counts windows where p99 start delay exceeded the 10 ms
  interval between arrivals. Inspect those before comparing tails.
- CPU averages and peak sampled process-tree RSS include drain. Embedded
  renderers count toward app CPU. `queue_ms` is cumulative server queue
  time across `queue_samples`, not an average. `serial_p50_ms` is the
  median of nine subsequent hot requests, outside the load window.
