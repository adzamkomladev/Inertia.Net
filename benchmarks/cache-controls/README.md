# K2/K3 opt-in controls

Supplement to [cache-matched](../cache-matched/README.md). Compare **1.14.0 on
against 1.14.0 default** for the option effect. The 1.13.8 default arm
provides release context. Each trial starts a fresh app; K2 also starts a
fresh non-persistent Redis on an ephemeral loopback port and verifies its PID.

## Results · 18 December 2026

[Raw trials](trials.jsonl) · [Medians and ranges](summary.csv)

All 36 windows met the burst deadlines. Of 26,460 responses, 25,920
succeeded and 540 were the expected injected leader errors. K2 used
Redis 7.0.15; K3 used private memory. Each row gives the median of
three fresh trials. GETs and producer calls are counts per 30-second
window. Latency is for successful responses only.

| Case | Release | Option | Redis GETs | Producers | Allocated B/request | p95 ms | p99 ms |
|---|---|---|---:|---:|---:|---:|---:|
| Serial | 1.13.8 | Default | 60 | 0 | 9,040 | 17.13 | 44.87 |
| Serial | 1.14.0 | Default | 60 | 0 | 11,138 | 13.18 | 33.95 |
| Serial | 1.14.0 | On | 60 | 0 | 11,148 | 11.49 | 14.55 |
| Hot | 1.13.8 | Default | 960 | 0 | 7,317 | 14.51 | 37.32 |
| Hot | 1.14.0 | Default | 960 | 0 | 7,892 | 12.00 | 14.59 |
| Hot | 1.14.0 | On | 65 | 0 | 6,290 | 10.83 | 16.96 |
| Unique | 1.13.8 | Default | 960 | 960 | 13,660 | 17.58 | 23.90 |
| Unique | 1.14.0 | Default | 4,800 | 960 | 18,202 | 23.36 | 33.14 |
| Unique | 1.14.0 | On | 4,800 | 960 | 19,557 | 18.93 | 43.36 |
| Recovery | 1.13.8 | Default | — | 960 | 13,855 | 60.72 | 69.28 |
| Recovery | 1.14.0 | Default | — | 960 | 14,839 | 69.20 | 75.40 |
| Recovery | 1.14.0 | On | — | 120 | 7,974 | 79.11 | 84.51 |

Sharing pending reads reduced overlapping hot-key GETs by about 93%
(64–67 versus 960). It saved no GETs for serial or independent requests.
Unique-key GETs include coordination reads inside scripts. Sharing recovery
reduced each 16-caller wave to one failed producer and one replacement.
The median first-retry delay rose from 0.45 to 15.35 ms on 1.14.0.
Fewer calls do not imply faster responses: start lag reached 202 ms,
and serial p99 is the slowest of just 60 requests.

To check the anonymized archive offline, run `node run.mjs verify trials.jsonl`.

## Reproduce the study

Run here on Linux with CPUs 0–7 available, the repository SDK, .NET 10,
Node 26 and `redis-server` on PATH. Use the same Redis build throughout.

```sh
export DOTNET_ROOT=/root/.dotnet
export PATH="$DOTNET_ROOT:/root/.local/share/vite-plus/js_runtime/node/26.15.0/bin:$PATH"
for v in 1.13.8 1.14.0; do
    dotnet publish -c Release -p:AdapterVersion="$v" -o "out/$v" || exit 1
done
flock /tmp/opencode/gap114.lock taskset -c 6-7 node run.mjs run smoke.jsonl --smoke
node run.mjs verify smoke.jsonl --smoke

# Independent full checkpoint (36 trials)
flock /tmp/opencode/gap114.lock taskset -c 6-7 node run.mjs run controls.jsonl
node run.mjs verify controls.jsonl
```

`run` validates and resumes the ordered JSONL prefix; use a new file to
start over. Completed trials failing validation go to `FILE.rejected.jsonl`
and stop the run. Keep rejections with the results. A transport or payload
failure aborts before checkpointing. Smoke is diagnostic only (one round,
one second per arm). Full rounds run forward, reverse, forward for each
case, with four untimed warm bursts per process. Apps and Redis share
CPUs 0–5. The driver schedules two bursts per second for 30 seconds; every
burst must finish before the next deadline, including the last. Compare
only within a case. Latencies include driver lag from scheduled dispatch.

* **K2** enables only `SharePendingCacheReads`. Use a primed Redis hit
  at width 1 (`serial`) or 16 (`hot`), then independent cold keys at
  width 16 (`unique`). Check `redis.commands.cmdstat_get` against offered
  requests on hits. Overlap depends on actual timing. Unique-key GETs
  include script reads; they are not round trips. Producers must be zero
  on hits and one per unique key.
* **K3** enables only `Props.ShareCacheRecovery` with the memory store.
  Each width-16 burst uses a fresh key. The first producer waits for all
  handlers plus 25 ms, then throws a dedicated exception mapped to one
  validated 503. Replacement producers take 20 ms. All other responses
  must contain the expected 2 KiB prop. `waves` records attempts including
  the failed leader and each retry start relative to the throw, in ms.
  `firstRetryMs` includes exception handling and scheduling as well as
  backoff; the 5–25 ms jitter is not an upper bound on observed time.
  The opt-in must yield one replacement per wave.

Rows separate success and injected-error latency, start lag, logical cache
counters, producer counts, app and Redis CPU deltas (ms), app allocation
delta, ending heap/RSS and process peaks (bytes). Redis `peak` is peak
used memory. Peaks include warmup; snapshots include stats overhead.
