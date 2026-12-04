# Caching, state and stores: performance research

Base revision `3bbe479` (main). Host: 8 vCPU AMD EPYC with SHA-NI, shared, load average 5–23 while measuring. Wall-clock and multi-thread
numbers are noisy. Instruction counts (`perf stat -e instructions:u`, the difference of two op counts, `DOTNET_TieredCompilation=0`
for A/B) and allocations are the reliable metrics. Raw outputs are in `raw/`. Probe source and wiring are in `probes/`.

Probes (in `tests/Inertia.Net.Benchmarks`, see `probes/benchmarks-project-wiring.patch`):
- `--perf-cache hit <case> <n>`: one render path n times after warm-up. Cases are json-plain, prop-*, multi-cached:N,
  html-nossr:S, ssr-cached:S, ssr-stale:S, ssr-render:S, ssrkey:S. `insn.sh` / `insn2.sh` give instructions per op.
- `--perf-cache sha`: SsrKey parts and alternatives by page size.
- `--perf-cache scale1|fixed ...`: InertiaCaching + MemoryInertiaCacheStore by thread count, with hot/uniform/Zipf keys,
  read-only or 10% invalidations. `scale-ab.sh` interleaves base/trial. `cpo.sh` gives cycles and instructions per hit.
- `--perf-cache stampede`: 64 concurrent misses with a 10 ms loader or render, and an expiry herd.
- `--perf-cache memory`: bytes retained per entry, and behavior at `Ssr.Cache.MaxBytes`.
- `--perf-store redis|pg <conn> [page|tags|codec]`: a dashboard of N cached props through the full render. It reports Redis
  commands per page (INFO commandstats), Npgsql commands per page (ActivitySource), tag invalidation and the Redis codec.
- `--perf-state <case> <n>`: the state cookie, the previous-URL cookie and antiforgery through a TestServer pipeline.

## Results

See the report text (mirrored below the tables in this file's sections) and the raw files:
- `raw/base-hit-insn.txt`, `raw/ab-ssrkey-insn.txt`, `raw/base-sha.txt`: hit path
- `raw/base-scale-*.txt`, `raw/ab-scale-mem.txt`: scaling, and the memory-store trial
- `raw/base-stampede.txt`: stampede
- `raw/base-memory.txt` (and the trial run in the report): memory per entry
- `raw/base-redis.txt`, `raw/base-pg.txt`, `raw/ab-remote-miss.txt`, `raw/ab-redis-mget.txt`: distributed stores
- `raw/base-state.txt`: state cookie, previous-URL cookie and antiforgery

## Patches (trial quality, not shipped)

| Patch | What |
|---|---|
| `trial-remote-miss-write-behind.patch` | On a remote store, skip the re-check read after claiming a fill. Store without awaiting; the fill claim ends when the store does. |
| `trial-memory-store-kind-tag.patch` | When the cache is a `MemoryCache`, do not index the implied kind tag; clear a kind by walking or clearing the cache. Untagged entries take no lock and no eviction callback. |
| `trial-redis-mget-lease.patch` | Redis implements `IInertiaBulkPropStore` with one MGET. Single GETs read into a lease and copy once. |
| `trial-ssrkey-alloc.patch` | A thread-static `IncrementalHash` and one `string.Create` for the SSR key. |

With all four applied, the `Inertia.Net.Tests` suite passed (1089/1089, net10.0). The Redis and Postgres suites were run with
`REDIS_URL`/`POSTGRES_URL` (see the report for counts).

## Caveats

- write-behind: the response can finish before the value is stored. A request that follows at once may miss and load again.
  Mutations still wait for stores under way, through `_storing`.
- skip-recheck: if a fill of the same key ends on this instance between this request's lookup and its claim, the value is
  loaded twice. The data is never wrong; the invalidation stamps still apply. An exact variant would need a per-key "fill
  ended" counter captured at lookup time.
- MGET needs the keys in one slot on Redis Cluster. The documented hash-tag KeyPrefix is already required for the scripts.
- memory-store trial: `IMemoryCache` implementations other than `MemoryCache` keep the current index path.
