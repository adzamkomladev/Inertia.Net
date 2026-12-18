# K4: who owns a decoded Redis prop?

This benchmark measures one hot compressed prop from Redis GET through
the final asynchronous write. It links the [test prototype](../../tests/Inertia.Net.Tests/DecodedCacheLease.cs)
directly. The harness is outside the solution and uses the existing benchmark
friend assembly name for access to `CacheEntry`.

## Results, 18 December 2026

**Borrowing through the write saved about 126 KB per operation at both
widths, but kept more LOH memory live at idle.** Taking a local copy
gave up the allocation saving. This supports investigating a narrow
write-only path; it doesn't justify pooling entries that need an owner.

[Raw counters](trials.jsonl) cover 1,821,641 validated writes in 18
processes at `5c4291f`, Linux x64 (8 virtual AMD EPYC CPUs), SDK 11.0.101,
.NET 10.0.16 and Redis 7.0.15. The compressed value was 10,581 bytes.
Cells below are medians of three trials except where marked. Collection
counts and pause milliseconds are per window; CPU is per completed write.

| Workers | Arm | Writes/s (range) | B/write | App µs | Redis µs | G0/G1/G2 | Pause ms |
|---:|---|---:|---:|---:|---:|---:|---:|
| 1 | ordinary | 742 (711–842) | 137,365* | 1,690 | 160 | 238/236/236 | 1,264 |
| 1 | leased | 909 (895–1,072) | 11,250 | 1,218 | 147 | 117/0/0 | 83 |
| 1 | owned | 801 (712–1,022) | 137,464 | 1,487 | 149 | 302/293/293 | 1,282 |
| 16 | ordinary | 4,147 (4,070–4,750) | 137,437 | 652 | 37 | 828/796/796 | 5,080 |
| 16 | leased | 8,798 (5,476–9,383) | 11,260 | 313 | 26 | 449/100/0 | 477 |
| 16 | owned | 5,471 (5,385–5,526) | 137,552 | 525 | 31 | 1,067/956/952 | 4,471 |

\* Serial ordinary allocation uses two readings. Round three reported
2,841,149,456 bytes for 25,259 writes (112,481 B/write), below even the
126,232-byte mandatory array per decode. Cause unknown. The verifier
flags this specific counter and omits it from allocation summaries only.
All rows remain in the file. Throughput varied substantially, especially
for 16 leased workers in round two. Treat these as host-specific ranges.
The three leased width-16 trials saw 1, 0 and 0 gen-2 collections.

| Workers | Arm | Idle before GC MiB | Idle live MiB | Idle live LOH MiB | After clearing slots, live LOH MiB | Idle committed MiB |
|---:|---|---:|---:|---:|---:|---:|
| 1 | ordinary | 10.75 | 0.97 | 0.56 | 0.56 | 10.70 |
| 1 | leased | 3.21 | 1.58 | 1.06 | 1.06 | 4.58 |
| 1 | owned | 2.72 | 1.59 | 1.18 | 1.18 | 13.05 |
| 16 | ordinary | 13.57 | 1.23 | 0.56 | 0.56 | 15.80 |
| 16 | leased | 8.37 | 4.47 | 3.68 | 3.68 | 9.41 |
| 16 | owned | 11.06 | 4.57 | 3.86 | 2.05 | 22.24 |

Clearing 16 owned slots reduced live LOH by the size of 15 arrays;
clearing one showed no reduction. The last copy can still be rooted
during the snapshot. No individual object lifetimes were traced.

## What changes between arms

Every client uses the same StackExchange.Redis multiplexer, GETs the same
key on every iteration and waits for the entire Redis value before decoding.
All arms use `StringGetAsync` to hold transport costs constant, rather
than the shipping single-read path's `StringGetLeaseAsync`. This isolates
ownership of the decoded array, not the transport buffer. The fixture is a deterministic
2,048-item array (126,210 JSON bytes; 126,232 including the prop header).
The shipping Redis encoder writes it once per process with threshold 1,024.
The benchmark binds internal Redis codec methods to delegates at startup.

| Arm | Work after the GET |
|---|---|
| ordinary | Shipping `RedisInertiaCacheStore.Decode` allocates an exact array, then `TryReadProp` and write. |
| leased | Read the length from the same Brotli envelope, `DecodeBrotli`, await `WritePropAsync`, then dispose (including zeroing the entire rental). |
| owned | Decode into the same lease, `Copy()` the entry into a local slot, dispose before parsing and writing the copy. Keep the last copy per worker through idle, check it against the original entry, then clear the slots. |

The owned arm models the cost of taking ownership on **every** read. It
doesn't model a local hit rate, admission policy or eviction. A worker
has one outstanding operation. Each worker's sink yields before consuming
the supplied memory, checks every byte against the original JSON and
counts the write only after validation. The sink doesn't copy to a second
output buffer. A miss, stale prop (logical time 0), decode error, invalid
write, count mismatch or corrupt retained copy aborts the trial.

## Reproduce

Use Linux x64 with CPUs 0–7 available, the SDK selected by `global.json`,
.NET 10, Python 3, util-linux and `redis-server`/`redis-cli` on PATH. Set
`DOTNET_ROOT`, PATH and `LD_LIBRARY_PATH` for private installations. From
this directory, with a writable shared lock location:

```sh
dotnet build -c Release -warnaserror
mkdir -p /tmp/opencode
flock /tmp/opencode/gap114.lock python3 run.py /tmp/opencode/lease-new.jsonl
python3 verify.py /tmp/opencode/lease-new.jsonl
```

Use a new output file for a new comparison. The driver skips an existing
ordered prefix to resume an interrupted run. It starts a private loopback
Redis on a temporary port, persistence disabled. The in-process clients
and application share CPUs 0–5; Redis and the Python launcher use 6–7.
Affinity constrains placement, not other host activity. Each round runs
width 1 then 16, ordinary → leased → owned, with the entire sequence
reversed in round two. Each cell has three fresh .NET processes, server
GC, a 3 s warm-up, a forced collection, 30 s of closed-loop starts and
drain. Rates include drain time. No HTTP, page rendering, cache misses,
timeouts or cancellation are modeled.

Check the committed evidence with `python3 verify.py` and
`python3 verify.py --ranges`. The verifier rebuilds the JSON independently,
checks its digest, matrix, CPU masks, duration, worker/write totals and
counter consistency. It cannot replay individual writes from aggregate rows.

## Counter definitions

* Process-wide managed allocation (`GetTotalAllocatedBytes(true)`), app
  and Redis process CPU, generation collection counts and total GC pause
  time are deltas around the workload, excluding the forced collections.
  CPU includes concurrent work and is distinct from elapsed time.
* `endBytes` and `idleBytes` are `GetTotalMemory(false)` at drain and
  after five seconds idle. They can include uncollected garbage.
* `baseline`, `idle` and `released` sample `GetGCMemoryInfo` after blocking
  full collections following warm-up, idle and clearing local slots.
  Live heap and LOH subtract fragmentation; `lohSize` includes it.
  Committed GC memory is neither live memory nor RSS. The original fixture,
  encoded bytes, sinks and connection stay rooted. The baseline already
  includes warmed pools and any owned slots. These snapshots show short-term
  retention, not peak LOH, a leak test or eventual pool trimming.
