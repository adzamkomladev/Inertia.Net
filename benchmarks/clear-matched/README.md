# I2 · Cost of clearing cached props in memory and Redis stores

The [earlier memory probe](../../docs/evidence/perf-2026-12/findings-cache.md)
measured the write and space savings of dropping the implied tag index.
The [shared cache trials](../cache-matched/README.md#expiry-and-explicit-clears)
counted producers during periodic clears. Neither timed a kind clear with
100,000 live keys. This study uses the stores at `5c4291f5d8912bf0edff6a292237aad67b365e04`
through project references. No release implementation is patched.

For the optional L1, see the [direct `InertiaLocalCache.InvalidateTag`
comparison](local/README.md). Run `python3 verify.py --local` for its
separate dataset.

## Results

[24 processes](summary.csv) · [17,066 timed cycles](cycles.csv.gz).
Times in milliseconds; medians across the three processes per row.

| Store / arm | Clear | Clear p95 | Fill | Fill + clear | SCAN calls |
|---|---:|---:|---:|---:|---:|
| Memory sparse scan | 13.35 | 15.66 | 0.78 | 14.29 | — |
| Memory sparse index | 1.43 | 10.13 | 7.23 | 10.18 | — |
| Memory dense scan | 50.67 | 63.25 | 99.88 | 151.22 | — |
| Memory dense index | 106.35 | 153.16 | 318.74 | 441.26 | — |
| Redis small | 31.58 | 55.96 | 45.14 | 76.20 | 4 |
| Redis scan | 187.50 | 250.78 | 58.56 | 245.44 | 98 |
| Redis index | 50.73 | 69.38 | 111.25 | 162.43 | 0 |
| Redis empty | 152.05 | 223.54 | — | — | 98 |

With the same 4,096 props to delete, adding 95,904 unrelated Redis keys
raised clear time nearly sixfold. Even a clear with no matches among
100,000 keys took 152 ms. The explicit tag avoided the scan but nearly
doubled refill time compared with the equally populated untagged case.
In memory, the index saved time clearing a sparse subset but cost more
to fill. With every entry a match, both filling and clearing were slower
with the index. The fill-plus-clear numbers assume a clear after every
fill batch; rare clears give much less opportunity to recover index costs.

## What the controls measure

Each process repeats a closed cycle: fill a fixed set of absent props,
check occupancy, await one `IInertiaCacheStore.RemoveByTagAsync`, then
check occupancy again. Each prop gets a new 128-byte zero array and a
10-minute TTL. Unrelated `app:` strings are populated once with 128-byte
values. All target keys and options are prepared before the trial.

* **Memory:** `sparse` has 4,096 props and 95,904 unrelated entries;
  `dense` has 100,000 props only. `scan` uses the actual shared
  [MemoryInertiaCacheStore](../../src/Inertia.Net/MemoryInertiaCacheStore.cs)
  over `MemoryCache`. `index` wraps the same cache as a non-enumerable
  `IMemoryCache` in this harness only. That selects the store's existing
  per-tag dictionary for the sole tag `inertia:props`, including locked
  publication, identity checks and eviction callbacks. This measures a
  maintained per-kind index, not a prebuilt list of known keys. Removal
  returns before asynchronous callbacks necessarily finish; callback work
  may overlap later cycles. Writes are sequential.
* **Redis:** `small` and `scan` both clear 4,096 props through the merged
  [RedisInertiaCacheStore](../../src/Inertia.Net.Redis/RedisInertiaCacheStore.cs)
  (SCAN hint 1,024; Lua batches of up to 256). Only `scan` has 95,904
  unrelated keys. `empty` clears the same kind with zero matches among
  100,000 unrelated keys, including fence and final tag work. `index`
  adds a synthetic `study:props` tag to the same 4,096 props among 95,904
  unrelated keys and clears that tag instead. It uses the real tag
  deletion script without SCAN, paying for 4,096 reverse indexes and
  one additional set. It is a cost control, not a replacement for kind
  invalidation under concurrent writes. Redis `SetAsync` calls run in
  groups of up to 256. These are store writes, not `SET NX` miss fills.

Each Redis clear is bracketed by `INFO commandstats` outside the timer.
`UNLINK` counts calls, **not** keys freed or time until memory reclamation.
For each scanned clear StackExchange.Redis sends one `UNLINK` for the
generation fence even if absent. Lua issues one more per matching prop
for the entry and index together: 4,097 calls for 4,096 props, one for
zero matches. The indexed clear issues 4,096 and handles fences with
`DEL` inside Lua. The verifier checks these counts exactly. The scripts
also check memberships and delete index keys.
The no-match and indexed cases bound different work; subtracting timings
doesn't isolate a pure SCAN or UNLINK instruction cost. The harness
rejects unexpected command counts, wrong pre/post counts or a failed
last-key hit/miss check, and verifies every unrelated value at the end.
It uses a fresh loopback Redis per process with persistence off.

## Reproduce

Linux x64, eight virtual CPUs (AMD EPYC), .NET SDK 11.0.101, runtime
10.0.16, Redis 7.0.15, Python 3.10+, `gzip` and `taskset`. From this directory:

```sh
python3 verify.py                  # offline: check cycles and reproduce summary

# Full rerun replaces cycles.csv.gz and summary.csv
mkdir -p /tmp/opencode
export DOTNET_ROOT=/root/.dotnet PATH=/root/.dotnet:$PATH
# If Redis isn't on PATH, set REDIS_SERVER to its absolute executable path
# and LD_LIBRARY_PATH to the directory containing its shared libraries.
python3 run.py
python3 verify.py --write
python3 verify.py
```

The runner takes an exclusive `flock` on `/tmp/opencode/gap114.lock`
for each process, pins .NET to CPUs 0–5 and Redis to 6–7, and uses the
listed runner order, reversed in round two. Three fresh processes per
arm, each with three untimed warmup cycles and a 30-second window,
finishing the last cycle. Checks are inside the window but outside
operation timings. `cycles.csv.gz` contains only counters, labels and
relative timings. `summary.csv` reports per-process medians and
nearest-rank clear p95s, then medians across the three processes without
pooling. Fill plus clear is summed within each cycle before aggregation.
The first attempt at `redis-small` and the `redis-empty` warmup stopped
on assertions that missed the fence command. `run.py` resumed from
completed windows in `cycles.csv.tmp`; no completed window was repeated.
The final verifier checks every saved cycle with the corrected expectation.
This tests quiescent prop-store maintenance, not live traffic, SSR,
the optional L1 backplane, cluster topology or logical invalidation.
