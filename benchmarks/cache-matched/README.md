# Same-host cached prop comparison

## Shared cache results, 17–18 December 2026

[Accepted trials](shared-2026-12-18/accepted.jsonl.gz) · [Rejected schedules](shared-2026-12-18/rejected.jsonl.gz) · [Ranges and medians](shared-2026-12-18/summary.jsonl.gz)

All 111 groups matched across 1.13.8 and 1.14.0. Each group contains three
fresh trials per version. The 666 accepted trials completed 1,618,740
responses within their 30-second windows. Both versions returned equal
response sizes in every pair. A matched schedule means every burst met
its deadline, not that every burst started on time.

| Store | Accepted trials | Timed responses | Trials with maximum start lag over 10 ms | Rejected schedules |
|---|---:|---:|---:|---:|
| Redis | 144 | 275,760 | 41 | 15 |
| Local + Redis | 144 | 409,860 | 55 | 6 |
| Redis Cluster | 144 | 253,080 | 49 | 17 |
| PostgreSQL | 144 | 385,200 | 25 | 11 |
| Injected outage | 90 | 294,840 | 25 | 3 |

Both versions ran at the first matched rate: 54 groups at five bursts/s,
50 at two and seven at one. The 52 rejected schedules contain 312 rows,
214 missed burst deadlines and 71 responses completed during drain.
Compare versions within each group. Different rates and scheduling delays
make these unsuitable for ranking peak throughput.

The Linux x64 host used six vCPUs (0–5) for apps and stores and two (6–7)
for the Node 26.15.0 driver. Redis 8.12.2 ran without persistence.
PostgreSQL 18.7 used `pg_stat_statements`. The adaptive worker study
shared these CPUs during part of the outage tests, including the width-64
pairs and width-1 shift groups (07:44:39–07:49:18 UTC on 18 December).
Other development work also overlapped the outage tests.

Verify the archives from this directory using Python and Node:

```sh
dir=shared-2026-12-18
python3 verify-shared.py "$dir/accepted.jsonl.gz" "$dir/rejected.jsonl.gz" "$dir/summary.jsonl.gz"
```

## Shared cache: reading Redis command counts

The standalone Redis 8.12.2 trials below used the same six app/store CPUs
and two driver CPUs. The table shows medians of three fresh processes
per version. Each hot trial started with a new measured key; the driver
warmed a different key. Each unique request used a separate key.

| Workload | Width | Bursts/s | Requests | Producers (both) | GET 1.13.8 | GET 1.14.0 | EVALSHA 1.14.0 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Hot | 1 | 2 | 60 | 1 | 60 | 64 | 2 |
| Hot | 16 | 2 | 960 | 1 | 960 | 964 | 2 |
| Hot | 64 | 2 | 3,840 | 1 | 3,840 | 3,844 | 2 |
| Unique | 1 | 5 | 150 | 150 | 150 | 750 | 300 |
| Unique | 16 | 2 | 960 | 960 | 960 | 4,800 | 1,920 |
| Unique | 64 | 2 | 3,840 | 3,840 | 3,847 | 19,202 | 7,680 |

Both versions executed one `SET` per producer. The 1.14.0 counts include
the cost of checking for intervening writes or invalidation. On this path,
the [observation and conditional publication scripts](https://github.com/adzamkomladev/Inertia.Net/blob/v1.14.0/src/Inertia.Net.Redis/RedisCacheCoordination.cs)
each read the generation and entry. That accounts for four extra `GET`
commands per producer, not per hit. Redis command statistics include
commands executed **inside** a script. The 750 `GET` counts for 150 unique
keys do not represent 750 client round trips.

Logical lookups can also exceed request counts. At width 64, the three
1.14.0 unique-key trials recorded 3,842, 3,841 and 3,842 logical lookups
for 3,840 requests each. The median of 19,202 `GET` commands comprises
3,842 lookups plus 15,360 script reads. Both versions ran exactly 3,840
producers in each of these trials. The command breakdown applies to these
single-prop standalone Redis cases, not to bulk reads or local-cache hits.

The two-prop partial reloads illustrate why lookup counts are different
from producer counts. At width 16 on standalone Redis, each 1.14.0 trial
made 960 requests, issued 960 `MGET` commands and looked up 1,920 props.
Of 32 misses, 29 joined work already in progress. Only three producers
ran, one for each selected key (`a`, `b`, `c`). The 1.13.8 trials also
ran three producers; they did not report the same join counter.

### Redis Cluster: one slot on three primaries

The three Redis 8.12.2 primaries reported all 16,384 slots healthy. The
fixture uses the `{matched}` hash tag, so every trial targets slot 16,145.
The host checks the topology and sums command statistics across primaries.
This tests same-slot operations, not throughput spread across shards.

At width 64 and five bursts per second, each unique-key trial completed
9,600 requests with 9,600 producers and 9,600 `SET` commands on both
versions. Median `GET` counts were 9,643 on 1.13.8 and 48,003 on 1.14.0.
The latter comprised 9,603 logical lookups and 38,400 script reads.
Standalone Redis used two bursts per second for that group, so the raw
command totals are not directly comparable across topologies.

### Local copies of a hot Redis key

With the 32 MiB local cache enabled, each width-64 trial served 9,600
requests at five bursts per second. Both versions ran one producer and
issued one Redis `SET` per trial. Redis counted 125, 124 and 128 `GET`
commands in the three 1.13.8 trials and 132, 130 and 132 in 1.14.0.
The standalone hot trials above ran at a different rate.

The local cache fills on reads. Concurrent readers can offer copies of
the same value. In round two on 1.14.0, the 130 `GET` commands break down
into 40 misses, 86 reads that offered a local copy and four script reads.
Of those 86 offers, 62 were admitted and 24 rejected. These counts measure
write attempts for one key, not the number of distinct keys retained.

For width-64 partial reloads at five bursts per second, both versions
produced three values per 9,600 requests. Redis recorded 64 `MGET` calls
in each 1.13.8 trial and 128, 127 and 125 in 1.14.0. Counting only
`MGET` omits single-key reads: Redis also recorded 3, 3 and 63 `GET`
commands in 1.13.8 and 12 script reads in each 1.14.0 trial.

### Allocation and memory after load

On 1.14.0, adding a local copy reduced median managed allocation from
10,542 to 6,978 bytes per request for the shifting workload, which reuses
eight keys and sends every fifth request to a new key. Unique keys gave
the local cache no opportunity for reuse. On that workload, both store
configurations allocated more per request on 1.14.0 than on 1.13.8.

All rows below used two bursts of 64 requests per second, with 3,840
responses per trial. Values are medians of three trials. RSS measures the
app process after five idle seconds. The managed heap measurement follows
a forced collection. Neither includes Redis server memory.

| Workload | Store | Version | Allocated B/request | Idle RSS (MiB) | Collected heap (MiB) |
|---|---|---|---:|---:|---:|
| Unique | Redis | 1.13.8 | 14,623 | 124.51 | 3.14 |
| Unique | Redis | 1.14.0 | 19,144 | 134.59 | 3.18 |
| Unique | Local + Redis | 1.13.8 | 14,817 | 123.88 | 3.14 |
| Unique | Local + Redis | 1.14.0 | 19,169 | 138.39 | 3.35 |
| Shift | Redis | 1.13.8 | 9,359 | 122.46 | 3.12 |
| Shift | Redis | 1.14.0 | 10,542 | 120.27 | 3.07 |
| Shift | Local + Redis | 1.13.8 | 5,793 | 115.40 | 3.11 |
| Shift | Local + Redis | 1.14.0 | 6,978 | 116.22 | 3.11 |

### Redis peer writes

At widths 16 and 64, two processes split traffic equally and shared one
cold key. Each row totals six trials per version (three per width).
The rates matched between versions within each group but varied across
stores. The counts describe concurrent writes, not relative throughput.

| Store | Bursts/s at 16 / 64 | Producers 1.13.8 | `SET` 1.13.8 | Producers 1.14.0 | `SET` 1.14.0 |
|---|---|---:|---:|---:|---:|
| Redis | 2 / 2 | 12 | 12 | 12 | 6 |
| Local + Redis | 5 / 5 | 11 | 11 | 12 | 6 |
| Redis Cluster | 2 / 1 | 10 | 10 | 12 | 6 |

In all 18 trials on 1.14.0 the two processes each ran one producer.
The store counters recorded one admitted write and one rejected write
per trial. Conditional publication prevented a second write in these
races; it did not prevent the second process from computing the value.
On 1.13.8, three trials had only one producer. Whenever both ran, both
wrote the value.

### Expiry and explicit clears

Across 108 matched trials on all three Redis configurations, both
versions ran one producer per expiry or clear at widths 1, 16 and 64.
With a 250 ms TTL and two bursts per second, each 30-second trial recorded
60 producers and 60 Redis `SET` commands. Clearing once per second produced
30 values. Redis counted 30 `SET` commands on 1.13.8 and 60 on 1.14.0:
`ClearPropsAsync` deletes the generation key, so the first observation
after each clear also stores a new generation.

The driver aborted seven trial attempts when the gap after the preceding
burst fell below 270 ms. Each restart continued at the first missing
trial at the same rate. The table lists the number of completed rows at
each interruption, in order. A repeated count means the retry stopped
before completing another trial.

| Store | Width | Completed rows at each interruption |
|---|---:|---|
| Redis | 64 | 4, 4, 5 |
| Local + Redis | 16 | 3 |
| Local + Redis | 64 | 1, 3 |
| Redis Cluster | 1 | 0 |

The initial eight saved rows across the first three groups survived a
restart on fresh Redis instances. All six nonempty checkpoints matched
the corresponding prefixes of the final raw files byte for byte. Aborted
attempts contributed no timings.

### PostgreSQL: cost of publishing a new key

On PostgreSQL 18.7, a hot key needed one producer per trial. With a new
key for every request, 1.14.0 executed more SQL statements and allocated
more managed memory in the app. Each row shows medians of three trials
at width 64. Compare versions within a workload: the hot group ran at
five bursts per second and the unique group at two.

| Workload | Version | Requests | Producers | `SELECT` | `INSERT` | `WITH` | Allocated B/request |
|---|---|---:|---:|---:|---:|---:|---:|
| Hot | 1.13.8 | 9,600 | 1 | 9,600 | 1 | 0 | 9,903 |
| Hot | 1.14.0 | 9,600 | 1 | 9,602 | 0 | 1 | 10,221 |
| Unique | 1.13.8 | 3,840 | 3,840 | 3,840 | 186 | 0 | 16,940 |
| Unique | 1.14.0 | 3,840 | 3,840 | 11,521 | 0 | 3,840 | 26,935 |

The harness groups `pg_stat_statements` calls by leading keyword. These
are statement counts, not row counts.
[1.13.8 batches queued writes](https://github.com/adzamkomladev/Inertia.Net/blob/v1.13.8/src/Inertia.Net.Postgres/PostgresInertiaCacheStore.cs)
into multi-row inserts. In [1.14.0](https://github.com/adzamkomladev/Inertia.Net/blob/v1.14.0/src/Inertia.Net.Postgres/PostgresCacheCoordination.cs),
each producer reads the generation and entry, then attempts conditional
publication with a statement starting with `WITH`. The median 11,521
`SELECT` statements comprise 3,841 lookups and 7,680 observation reads.
Each unique-key trial also recorded six `DELETE` statements for cleanup.

For partial reloads at width 64, each 1.14.0 trial selected two props per
request. PostgreSQL handled 19,200 logical lookups with 9,600 batch reads
and six observation reads. Of 128 misses, 125 joined work in progress.
Only three producers ran. The same three keys were produced on 1.13.8,
with 9,621, 9,600 and 9,600 `SELECT` calls across the three trials.

In all six 1.14.0 PostgreSQL peer trials at widths 16 and 64, two
producers ran. App counters recorded two publication attempts, one
admission and one rejection per trial. `pg_stat_statements` reported
one `WITH` call per trial. Use the app counters to count attempts.
Both versions ran 60 producers per expiry trial and 30 per clear trial.

### Injected store failures

The outage fixture throws immediately on every read and write. At width
64 and five bursts per second, each hot-key trial returned 9,600 valid
responses. The three 1.14.0 trials ran 4,248, 3,858 and 4,244 producers.
The other 5,352, 5,742 and 5,356 requests joined work already in progress.
Every attempted write failed. Joining reduced duplicate computations
while requests overlapped; it could not provide a later cache hit.

With unique keys, all six width-64 trials ran one producer per request
at two bursts per second. The read error counter includes rechecks, so
it can exceed the response count. These results cover immediate exceptions,
not the time spent waiting for a network timeout.

### Interrupted runs

The [two earlier Redis rows](interrupted-redis-2026-12-17.jsonl) came
from an incomplete attempt under Node 26.15.1. Both missed burst
deadlines (30 and 2 respectively). A host exited during the next trial,
and a local-plus-Redis timeout left no complete row. Neither attempt
contributes to the matched results or the rejected full schedules.
The matched campaign used Node 26.15.0. The expiry recoveries described
above preserved completed rows from that campaign.

## Matched memory results, 17 December 2026

[Accepted trials](memory-matched-2026-12-17.csv) · [Ranges and medians](memory-summary-2026-12-17.csv) · [Rejected retries](memory-rejected-2026-12-17.csv)

All 21 groups met every burst deadline after recovery: **126 trials and
203,940 timed responses**. Each version ran three fresh processes per
group. Both versions ran one producer for a hot key, one per distinct
key for adjacent pairs, and one per revision for clear and expiry. The
partial reloads used only three producers for the alternating `a,b` and
`a,c` selections. These counts held at widths 1, 16 and 64.

At width 64, the table shows medians across the three processes per
version. Allocation is managed bytes per request through drain. Idle RSS
is process memory after five seconds idle, before forced collection.

| Scenario | Bursts/s | Producers per process, both versions | B/request 1.13.8 | B/request 1.14.0 | Idle MiB 1.13.8 | Idle MiB 1.14.0 |
|---|---:|---:|---:|---:|---:|---:|
| Hot | 2 | 1 | 2,560 | 2,585 | 99.6 | 100.2 |
| Unique | 2 | 3,840 | 10,023 | 10,282 | 121.4 | 124.4 |
| Pairs | 1 | 960 | 6,690 | 6,826 | 101.9 | 103.0 |
| Shift | 1 | 392 | 4,408 | 4,403 | 99.0 | 99.7 |
| Partial | 2 | 3 | 4,101 | 4,088 | 98.6 | 99.0 |
| Clear | 2 | 30 | 2,802 | 2,798 | 98.9 | 98.7 |
| Expiry | 2 | 60 | 3,155 | 3,113 | 98.8 | 99.3 |

The width-64 unique-key workload retained more memory than the hot key
on both versions. These 30-second trials do not establish long-term memory
bounds. In 77 trials at least one burst started more than 10 ms late,
with a worst delay of 235 ms. Avoid inferring a latency winner.

The accepted CSV keeps four groups from the first pass, including the
width-16 partial group at 10 bursts/s. Three groups needed 1 burst/s:
width-64 pairs and shift, and width-1 clear. All other groups ran at 2.
The three rejected 2-burst/s retries missed 18 deadlines. A separate
width-1 hot retry timed out before recording a trial. The first-pass,
rejected and accepted counts overlap; do not sum them.

Check the recorded schedule, counts and 1,386 summary fields without
starting either host, from this directory:

```sh
python3 verify-memory.py memory-matched-2026-12-17.csv memory-summary-2026-12-17.csv
```

## Reproduce

Linux, repository SDK, .NET 10 runtime and Node 22+; no npm dependencies.
After other benchmarks finish, from the repository root:

```bash
cd benchmarks/cache-matched
for v in 1.13.8 1.14.0; do
  dotnet publish CacheMatched.csproj -c Release -p:AdapterVersion="$v" \
    --artifacts-path "$PWD/out/build-$v" -o "$PWD/out/$v" || exit 1
done

# Short diagnostic only. stdout is JSONL; keep stderr separate.
ROUNDS=1 SECONDS_PER_TRIAL=3 IDLE_SECONDS=1 WIDTHS=1 CASES=hot node run.mjs > smoke.jsonl
node summarize.mjs < smoke.jsonl

# Adjust CPU sets for this machine. Default widths 1,16,64; 3 rounds of 30 s.
APP_CPUS=0-5 STORES=memory taskset -c 6-7 node run.mjs > memory.jsonl
node summarize.mjs < memory.jsonl

# Check the three-round, 30-second memory matrix. Append --run to retry
# missing or unmatched groups at 2 then 1 burst/s on the same host.
python3 recover-memory.py memory.jsonl out/retries
python3 export-memory.py memory.jsonl > memory.csv
# After recovery, check every group and recompute the 42 summaries.
node summarize.mjs --memory < out/retries/accepted.jsonl
python3 export-memory.py out/retries/accepted.jsonl > matched.csv
python3 verify-memory.py matched.csv summary.csv --write
# Pass only complete rejected retry groups, for example:
python3 export-memory.py --rejected out/retries/pairs-64-2.jsonl > rejected.csv
```

### First memory pass, 17 December 2026

The [first-pass CSV](memory-first-2026-12-17.csv) retains all 126 trials,
including missed deadlines. All 903,960 requests completed within the timed
windows, but 186 bursts finished after the next burst was due. A later burst
can catch up before the window ends. Only 75 individual trials and four of
21 complete six-trial groups met every burst deadline. Use `groupMatched`,
not just `timed`, to identify comparable groups. High driver lag can still
affect latency even when a burst meets its deadline.

The matched partial group at width 16 ran three producers per process on
both versions: `a`, `b` and `c`. All three expiry widths ran 60 producers
per process for 60 bursts, including the 64-request bursts. Those counts
verify that the responses with a changed revision were refreshed and that
the number of producers did not scale with the burst width in these runs.
The early pass alone does not establish a latency improvement.

`export-memory.py` retains per-trial counters, byte counts, latency and
memory snapshots. `sampledPeakKiB` is the maximum of the one-second RSS
samples, distinct from the lifetime process peak in bytes. The local raw
JSONL also contains the host identifier, per-instrument counters and RSS
time series.

The project pins all three adapter packages to exact NuGet versions. Use the repository
NuGet.org configuration and a clean package cache if local packs may have shadowed a release.
Save both `.deps.json` files, CPU placement (including store processes), hardware, GC
settings, runtime, database versions/configuration and driver version with the raw rows.

Use **dedicated disposable services**. PostgreSQL uses and clears all prop entries in
`cache_matched`, auto-creating tables as needed. Redis uses a random prefix within one
fixed hash slot per trial, with five-minute TTLs; allow `INFO`, scripts, scans and deletes.
Reserve enough space for prior trials, disable eviction and check store memory separately.
Configure `pg_stat_statements` and set `CACHE_PG_STATS=1` for statement counts.

```bash
export CACHE_REDIS='localhost:6379,allowAdmin=true'
export CACHE_CLUSTER='localhost:7000,localhost:7001,localhost:7002,allowAdmin=true'
export CACHE_PG='Host=localhost;Database=cachebench;Username=cachebench'
export CACHE_PG_STATS=1
APP_CPUS=0-5 BURSTS_PER_SECOND=5 STORES=redis,local,cluster,postgres \
  CASES=hot,unique,pairs,shift,partial,peers,expiry,clear \
  taskset -c 6-7 node run.mjs > shared.jsonl
node summarize.mjs < shared.jsonl
APP_CPUS=0-5 BURSTS_PER_SECOND=5 STORES=outage CASES=hot,unique,pairs,shift,partial \
  taskset -c 6-7 node run.mjs > outage.jsonl
```

For the shared campaign, start at `BURSTS_PER_SECOND=5` (expiry caps
at 2). Retry missed groups at 2 then 1 burst/s. Concatenate one accepted
six-trial group per store, scenario and width, including outage, and run
`node summarize.mjs --shared < accepted-shared.jsonl`. It expects 111
groups (666 trials). The two matrix modes check the recorded app CPU set,
round order, offered and completed work, cache errors, per-process counters
and RSS sample counts. Without a flag, the summarizer accepts individual
groups and diagnostics. Discard partial summaries on a nonzero exit.

For checkpointed runs, save each group as `STORE-CASE-WIDTH-HZ.jsonl`
(for example `redis-hot-16-5.jsonl`) in one directory. Keep all six
trials together, including any missed bursts. `python3 collect-shared.py DIR`
lists the next missing rate or incomplete file for each outstanding group.
It stops at the first successful rate per group. Once complete, pass
`--export NEW_DIR` to write the audited trials, rejected schedules and
summaries with the machine name replaced by `host-1`. Keep original logs
and interrupted files separately.

After an interruption, `--resume FILE` checks the saved prefix against the
host, configuration and version order. It prints only the missing trials
for one store, scenario, width and rate. Use the same binaries and store
configuration, keep the original file and combine it with the suffix:

```bash
file=redis-expiry-64-2.jsonl
APP_CPUS=0-5 STORES=redis CASES=expiry WIDTHS=64 BURSTS_PER_SECOND=2 \
  taskset -c 6-7 node run.mjs --resume "$file" > suffix.jsonl
cat "$file" suffix.jsonl > complete.jsonl
node summarize.mjs < complete.jsonl
```

Run `python3 verify-shared.py NEW_DIR/accepted.jsonl NEW_DIR/rejected.jsonl NEW_DIR/summary.jsonl`
to verify the exported files offline. The verifier also reads `.jsonl.gz`.
It checks the higher-rate attempts preceding each accepted retry, equal
traffic to both hosts in peer trials and the summary ranges. For standalone
Redis and same-slot Cluster hot, unique, pairs, shift and partial trials
it also checks producers and reconciles logical lookups with `GET`,
two-key `MGET` and script reads.
For local-plus-Redis trials other than expiry and clear, it checks backing
writes and, on 1.14.0, reconciles reads with misses, local offers and
script reads across both hosts. These command checks assume the dedicated
Redis instance and the measured package versions. For PostgreSQL the
verifier checks SQL calls against lookup, producer and publication
counts across all eight workloads. It recomputes the summaries from
the raw trials in both Python and Node.

`memory` is private memory capped at 32 MiB; `local` adds a 32 MiB local copy
to standalone Redis. `peers` alternates requests between two fresh processes
sharing a store without a backplane; it skips memory. `outage` injects immediate
read/write failures via the public store interface, skipping peers, clear and
expiry. It does not simulate network timeouts or reconnection.

Each version gets fresh processes, ten warmup bursts on a separate key, then the
same deterministic schedule. Odd rounds run 1.13.8 first; even rounds reverse.
Each burst launches `WIDTHS` requests together, waiting for completion before
the next burst. `BURSTS_PER_SECOND` defaults to 10 (per-width offered rate =
width × frequency). Expiry caps it at 2 for a 250 ms TTL. Pairs are adjacent
requests, potentially concurrent. Shift rotates eight popular keys once a second
with 20% one-offs. Partial requests alternate `a,b` and `a,c` from four cached
props. Clear runs before each second's first burst. Clear and expiry change the
expected revision without changing the cache key. Every response must have the
expected status, Inertia header, URL, component, selected fields and full 2 KiB
values. Invalid reads abort the run. These are drained barriers, not clear races.

Latency runs from scheduled burst time through body receipt, including driver
lag and any clear. Timed counts exclude drain; bytes, work and allocation cover
all offered requests through drain, including small snapshot overhead. Reject
`matched:false`, incomplete pairs, unexpected errors, growing memory without a
plateau or material driver lag. Lower the frequency for **both** versions if
bursts overrun. Extend sparse windows and rerun noisy groups. Summaries give
min/median/max across trials, not pooled percentiles. At matched load compare
latency and cost, not a throughput win. No claims from short or overlapping runs.

`servers` separates producer/handler counts, process allocation, CPU, GC pauses,
collections, lifetime peak RSS, end-of-load and idle heap/RSS, then forced-GC
heap/RSS. `rssKiB` samples each host once per scheduled second. Inspect longer
runs for growth; a short run cannot establish a memory bound. `metrics` records
logical lookups by outcome, not physical calls. Admission, transferred and
decoded bytes depend on published instruments (missing is **unknown**, especially
on 1.13.8). Do not sum admission layers or count `unconfirmed` as admitted.
`calls` contains Redis primary command deltas (includes script subcommands and
monitor traffic) or optional PostgreSQL statement deltas by leading keyword.
These are server-wide/database observations, not network round trips. No
internal-store wrappers, decode CPU attribution, SSR or output-cache coverage.
