# K6 · Private prop cache under pressure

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
