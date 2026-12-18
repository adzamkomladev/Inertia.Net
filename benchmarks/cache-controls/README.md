# K2/K3 opt-in controls

Supplement to [cache-matched](../cache-matched/README.md). Compare **1.14.0 on
against 1.14.0 default** for the option effect. The 1.13.8 default arm
provides release context. Each trial starts a fresh app; K2 also starts a
fresh non-persistent Redis on an ephemeral loopback port and verifies its PID.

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
