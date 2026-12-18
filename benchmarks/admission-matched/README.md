# K7: second-visit SSR admission

Compare published Inertia.Net 1.13.8 default, 1.14.0 default and 1.14.0
with `Ssr.Cache.AdmitOnRepeat = static _ => true`. Compare the two 1.14.0
rows within each workload to isolate the option. Both use the same binary.
The defaults refer to admission: all three explicitly enable required SSR,
a five-minute render TTL and a 64 MiB private cache budget.

## Reproduce

From this directory on the Linux benchmark host:

```bash
export DOTNET_ROOT=/root/.dotnet
export PATH="$DOTNET_ROOT:/root/.local/share/vite-plus/js_runtime/node/26.15.0/bin:$PATH"
lock=/tmp/opencode/gap114.lock
flock "$lock" bash build.sh
flock "$lock" taskset -c 6-7 node run.mjs run smoke out/smoke.jsonl
flock "$lock" taskset -c 6-7 node run.mjs verify smoke out/smoke.jsonl
```

Smoke uses one round of one-second windows and one second idle. It exercises
all six combinations and is diagnostic only. For the separate full study:

```bash
flock "$lock" taskset -c 6-7 node run.mjs run full out/full.jsonl
flock "$lock" taskset -c 6-7 node run.mjs verify full out/full.jsonl > out/verified.jsonl
```

Each successful trial flushes one JSON line with its plan, process snapshots,
burst start lags, individual latencies and derived metrics. Repeat the same
`run` command to resume a validated prefix. Use a new filename to start over.
Inspect partial lines before recovery. `verify` requires the complete ordered
matrix on the same host and Node version, recomputes metrics and emits one
compact row per trial. Preserve stderr for failed attempts; a late burst
aborts before checkpointing that trial. Report interruptions and retries.

## Method

* Each workload gets three rounds in the order above, reversed in round two.
  Each trial starts a fresh .NET 10 Kestrel process on CPUs 0–5. Node on
  6–7 issues HTTP/1.1 GETs over loopback with keep-alive. No `X-Inertia`,
  output cache or prop caching. Only the SSR transport is substituted: the
  counting handler parses the adapter's page JSON and returns an article
  containing its URL and 4,096 ASCII payload bytes. Every HTML response must
  contain that exact article. Costs include the synthetic renderer on misses,
  not a JS engine or a network hop to an SSR service.
* Warm 32 separate URLs with four consecutive visits each and one parallel
  pass. Require 32 default or 64 opt-in renders. Collect before baseline.
  Schedule 32 distinct URLs every 100 ms for 30 seconds (9,600 requests,
  320/s). Finish each burst before the next deadline, preventing same-key
  overlap and coalescing. A matched schedule does not imply zero start lag.
* **Mixed:** 16 fixed hot URLs and 16 new one-offs per burst. Expect 4,784
  default hits and roughly 4,768 opt-in hits. **Pairs:** repeat each burst
  once, then retire its URLs permanently. Expect 4,800 default hits and
  approximately zero opt-in hits: second visits pay for admission but there
  is no third visit. The budget is sized to avoid capacity pressure.
  Fingerprint collisions can affect opt-in counts; verification requires
  positive mixed hits below default and fewer than 1% pair hits.
* Hit rate is `(handlers − renders) / handlers` using window deltas; handler
  count must equal demand. CPU microseconds and managed allocated bytes per
  request use process deltas across the window, including stats overhead.
  Nearest-rank p95/p99 in ms run from scheduled burst time to full response,
  including driver lag. After five idle seconds record working set and
  unforced managed heap, then take a separate forced-GC heap estimate (all
  bytes, whole process including warm state). Compare medians and ranges
  of per-trial metrics, not pooled latencies or peak throughput.
