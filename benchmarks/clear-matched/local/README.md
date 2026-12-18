# C4 · Direct local-tier tag invalidation

This is the optional L1 in front of a shared store, distinct from the
[memory store](../README.md). The baseline calls the merged
[`InertiaLocalCache.Offer` and `InvalidateTag`](../../../src/Inertia.Net/InertiaLocalCache.cs)
at `5c4291f5d8912bf0edff6a292237aad67b365e04` directly through a project reference.

## Results

| Props / 100,000 | Local tier | Clear ms | Clear p95 ms | Offer batch ms | Offer + clear ms |
|---:|---|---:|---:|---:|---:|
| 4,096 | Merged scan | 8.69 | 11.74 | 1.50 | 10.36 |
| 4,096 | Kind index | 0.84 | 1.23 | 1.30 | 2.16 |
| 100,000 | Merged scan | 42.38 | 51.98 | 75.39 | 118.66 |
| 100,000 | Kind index | 49.54 | 58.55 | 115.96 | 165.78 |

Across [12 processes](summary.csv) and [46,448 cycles](cycles.csv.gz),
the index reduced median sparse clear time by 90% but raised dense clear
time by 17%. The ranking held in all three rounds. At full match density
the second dictionary added work to both offers and removals without
skipping any candidates. These two mixes do not identify a crossover
point or justify a general switch to indexing.

## Indexed control

`index.py` builds a benchmark-only variant from the same source into
`obj/IndexedLocalCache.cs`. In addition to the primary dictionary it
maintains two concurrent dictionaries mapping keys to the same entry
objects, one per kind. Publication, replacement, removal and reset update
them under the original write lock. `InvalidateTag` traverses only the
requested kind for built-in tags, retaining the generation bump, tag
check, lock and reference-identity test. The control assumes only implied
tags; it does not handle a built-in tag attached to the opposite kind.
It is a comparison of this particular maintained index, not an optimized
lower bound. Index storage is extra heap outside the cache byte counter.

## Workload

Each process starts with three warmup cycles. Before every timed clear
the tier holds **100,000 fresh entries**: 4,096 props and 95,904 SSR
renders (sparse), or 100,000 props (dense). The 128-byte values are
encoded with `CacheEntry.EndProp` and `CreateRender`, then copied per
offer. Ten-character keys give a charge of 308 bytes per entry, or
30,800,000 bytes out of 32 MiB (91.8%). No expiry or trim is needed.
Only prop offers repeat. Time covers the prop copies and offers, then
separately `InvalidateTag(InertiaCacheTags.Props)`. Count, charged
bytes, one generation advance, a prop hit and rejection of a stale
offer are checked every cycle. At process end all prop misses and
surviving render bytes are checked. No backplane or concurrent writers.

## Reproduce

Same host and SDK as the [store study](../README.md#reproduce).
From this directory, with `dotnet` on PATH and `/tmp/opencode` present:

```sh
python3 ../verify.py --local          # offline verification
python3 run.py                       # rerun only C4
python3 ../verify.py --local --write
```

The runner uses the same exclusive lock, 30-second windows, three fresh
processes per arm and reversed second round. The .NET process runs on
CPUs 0–5, the driver on 6–7. Timings use monotonic nanoseconds.
Summaries use the same per-process medians and nearest-rank clear p95,
then medians across the three processes.
