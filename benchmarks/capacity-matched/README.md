# K6 · Private prop cache under pressure

## Results · 18 December 2026

[18 raw trials](trials/) · [All medians and ranges](summary.csv)

All 6,480,000 lookups completed. The table reports medians of three fresh
processes per row. Wait is aggregate managed contention across threads in
one 30-second window. Concurrent waits overlap, so the sum can exceed 30 s.

| Workload | Version and accounting | Hits | Retained MiB | Hit percentage points/MiB | Repeat misses | Wait s | Late batches |
|---|---|---:|---:|---:|---:|---:|---:|
| Hot | 1.13.8 default | 79.79% | 4.74 | 16.82 | 53,568 | 0.65 | 0 |
| Hot | 1.14.0 default | 79.79% | 4.75 | 16.79 | 53,568 | 0.71 | 0 |
| Hot | 1.14.0 cost | 79.79% | 2.09 | 38.22 | 53,568 | 94.19 | 39 |
| Shift | 1.13.8 default | 44.52% | 3.56 | 12.49 | 175,147 | 2.84 | 0 |
| Shift | 1.14.0 default | 45.97% | 3.57 | 12.94 | 169,930 | 2.18 | 7 |
| Shift | 1.14.0 cost | 61.22% | 2.28 | 26.58 | 115,041 | 36.17 | 8 |

**The smaller working set came with more contention.** In the hot case
the opt-in kept the same hit percentage, but aggregate wait rose from
0.47–1.62 s to 80.90–105.78 s on 1.14.0. In the shifting case it avoided
repeat misses, but aggregate wait still rose. The most delayed hot trial
had 175 late batches out of 3,600, close to the 5% rejection threshold.
These controls change the cap and accounting together. They do not prove
that a specific lock caused the difference or that the opt-in reduces
request latency. The configured 2 MiB limit applies to charged entries,
not the entire live heap.

To reproduce the published CSV offline, run `python3 study.py verify --dir trials`.

## Reproduce the study

Linux, .NET 10, Python 3 and `taskset`. Run from this directory on an otherwise
idle host with CPUs 0–7 available. The runner pins itself to 6–7 and each
fresh .NET process (including its six load threads) to 0–5. Run one study
at a time. Paths passed to `--dir` are relative to this directory.

```sh
export DOTNET_ROOT=/root/.dotnet PATH=/root/.dotnet:$PATH
taskset -c 6-7 python3 study.py build
python3 study.py run --smoke
python3 study.py verify --smoke

# Separate production matrix
python3 study.py run
python3 study.py verify > out/summary.csv
```

`build` resolves exact NuGet versions. Keep both `out/<version>` builds,
including `.deps.json`, with the raw checkpoints, host details and runtime
settings. `run` writes one validated JSON file by atomic rename per process
under `out/full` (`out/smoke` for diagnostics). Repeat the command to resume;
existing trials are rechecked. Use a fresh `--dir` for a new series and pass
it to `verify` too. Verification requires a complete matrix, consistent runtime
and build identities, unique PIDs, correct configuration, affinity, trace
counts, positive contention and retained memory, and bounded idle occupancy.
The host aborts on any wrong byte or length. Record failed trials separately;
investigate before retrying. Smoke uses one round of two seconds, with
one-second idle periods. It is not performance evidence.

## Trace and comparison

Three sequential rounds of hot then shift. Each case runs published 1.13.8,
1.14.0 default, then 1.14.0 cost (reverse those three in round two). Each
process warms a separate store for one second, then starts empty for 30 s.
All arms use `IInertiaCacheStore` directly with a private 2 MiB prop budget.
Default means payload-only accounting. Cost enables `CacheAccountForOverhead`
and `CacheMaxEntries = 1536` together. This isolates the store from HTTP,
serialization and producer coordination. No storage meter is enabled.

Six dedicated threads each issue 100 operations every 50 ms, 360,000 total.
Disjoint key partitions avoid duplicate writers. Every fifth lookup scans
3,072 keys per thread cyclically. The rest cycle through 128 popular keys
per thread, fixed for hot or moving to the next of eight banks every 500 ms
for shift. Each miss writes one newly allocated value, TTL one hour, with
the implied tag and one of 64 group tags. Hot uses 512-byte values so the
entry cap binds first; shift uses 1,024 bytes so the byte limit binds first.
Compare arms **within** a case. Even the smaller universe (19,200 keys)
exceeds default capacity. Late batches start at least one period behind;
no work is dropped. Reject full windows with over 5% late starts or 500 ms
overrun. Inspect late counts even below those cutoffs.

## Reading the CSV

* `writes` counts misses. `repeatMisses` excludes the first lookup of each
  key. `lostOrRejected` is writes minus idle residents: combined displacement
  and refusal, not an eviction counter. No read-back on insert: that would
  mark probationary entries reused. Every hit and every resident in the final
  exhaustive scan is checked against its key-specific bytes.
* `waitMs` sums runtime ContentionStop (event 91, duration ns) observed during
  load. `waitUsPerOp` divides aggregate wait by **all** operations. This is
  process-wide managed contention including cache callbacks, runtime and
  harness activity, not lock hold time or attribution to one lock. Concurrent
  waits overlap and asynchronous event delivery can smear window boundaries.
* After five idle seconds record RSS and forced-GC live heap, then scan all
  keys. Check payload or estimated charge (payload + 732 bytes for these
  fixed key/tag lengths) and applicable count limit at rest, not transient
  peaks. After disposing and dropping the app, wait another five seconds
  and collect again. Both samples subtract fragmented bytes from full blocking
  GC heap size after draining finalizers. Reject differences below resident
  payload bytes. `retainedMiB` is the heap difference, an estimate that
  includes releasable DI and harness state and GC noise. `hitPctPerMiB` is
  hit percentage points divided by this delta, not the configured budget.
  `idleMiB` is absolute live managed heap with the store. Allocation, CPU
  and GC pause deltas cover load only.
* Report per-arm medians and ranges with sample counts. Review individual
  trials, rerun noisy series and avoid declaring wins across overlapping ranges.

## Isolating the entry cap in 1.15.2

Build the current checkout from the repository root with `dotnet build benchmarks/capacity-matched -c Release -p:AdapterVersion=local -o artifacts/capacity`. Run `dotnet artifacts/capacity/Capacity.dll hot count 5`. The second argument accepts `default`, `overhead`, `count` or `cost` (both switches). Use `shift` in place of `hot` for the moving working set.

The count-capped path used to read the cache count on every eviction probe. The change counts successful probes locally and checks actual capacity after the batch. Three alternating runs per build on Linux x64 and .NET 10.0.16 used six workers, a five-second window and 60,000 operations per run. Each run recorded 47,232 hits. The table shows aggregate managed contention in seconds across threads. Independent workloads ran on this machine, so these short probes are directional and do not replace the longer trials above.

| Limits | Original runs | Revised runs | Median before | Median after |
|---|---|---|---:|---:|
| Count | 5.314, 11.012, 16.200 | 2.602, 3.224, 3.063 | 11.012 | 3.063 |
| Count and overhead | 7.439, 11.043, 6.873 | 4.635, 3.910, 4.409 | 7.439 | 4.409 |

The initial single-switch probe found 0.111 seconds of wait in the default hot case and 0.043 with only overhead enabled. That comparison motivated changing the count-capped path. Cache reads, tag invalidation and accounting still use their existing synchronization.
