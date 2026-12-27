# K7: second-visit SSR admission

Compare published Inertia.Net 1.13.8 default, 1.14.0 default and 1.14.0
with `Ssr.Cache.AdmitOnRepeat = static _ => true`. Compare the two 1.14.0
rows within each workload to isolate the option. Both use the same binary.
The defaults refer to admission: all three explicitly enable required SSR,
a five-minute render TTL and a 64 MiB private cache budget.

## Results · 18 December 2026

[Accepted trials](trials.jsonl.gz) · [Medians and ranges](summary.csv) · [Excluded baseline](excluded.jsonl.gz)

The 18 accepted trials completed 34,560 verified responses. Each row shows
the median of three trials with 1,920 visits each. Heap is whole-process
managed memory after idle and forced collection, not cache size.

| Traffic | Release | Admission | Hits | Hit rate | B/request | Heap MiB | p95 ms | p99 ms |
|---|---|---|---:|---:|---:|---:|---:|---:|
| Mixed | 1.13.8 | Default | 944 | 49.17% | 12,888 | 7.45 | 23.16 | 32.23 |
| Mixed | 1.14.0 | Default | 944 | 49.17% | 12,630 | 7.18 | 34.64 | 67.41 |
| Mixed | 1.14.0 | Repeat | 928 | 48.33% | 10,597 | 3.28 | 34.51 | 87.68 |
| Pairs | 1.13.8 | Default | 960 | 50.00% | 12,743 | 7.58 | 16.65 | 27.16 |
| Pairs | 1.14.0 | Default | 960 | 50.00% | 12,639 | 7.49 | 23.42 | 42.48 |
| Pairs | 1.14.0 | Repeat | 0 | 0.00% | 21,049 | 7.35 | 30.32 | 67.98 |

With mixed traffic, waiting for a repeat avoided storing one-offs and
cost one extra render for each of the 16 hot URLs. With exactly two visits,
the second request filled the cache but no third request used it. Allocation
rose by 67% on 1.14.0 and the heap ranges overlapped. Keep first-visit
admission for that pattern. Start lag reached 67.83 ms and p99 ranges
overlapped, so these results do not establish a latency ranking.

The initial ten-burst/s schedule stopped when 1.14.0 default missed
mixed burst 204. Its completed 1.13.8 baseline is excluded. We restarted
all arms at two bursts/s. The round-three 1.13.8 pairs trial missed burst
25 and was retried at the same rate from the last complete checkpoint.
The runner does not emit a row for an aborted trial. To check the
anonymized accepted archive recorded with Node 26.15.0:

```sh
mkdir -p out
gzip -dc trials.jsonl.gz > out/published.jsonl
node run.mjs verify full out/published.jsonl
```

## Reproduce

From this directory on the Linux benchmark host:

```bash
export DOTNET_ROOT=/root/.dotnet
export PATH="$DOTNET_ROOT:/root/.local/share/vite-plus/js_runtime/node/26.15.1/bin:$PATH"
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
matrix on the same Node version, recomputes metrics and emits one
compact row per trial. Preserve stderr for failed attempts; a late burst
aborts before checkpointing that trial. Resume requires the original host;
offline verification also accepts the anonymized archive label.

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
  Schedule 32 distinct URLs every 500 ms for 30 seconds (1,920 requests,
  64/s). Finish each burst before the next deadline, preventing same-key
  overlap and coalescing. A matched schedule does not imply zero start lag.
* **Mixed:** 16 fixed hot URLs and 16 new one-offs per burst. Expect 944
  default hits and roughly 928 opt-in hits. **Pairs:** repeat each burst
  once, then retire its URLs permanently. Expect 960 default hits and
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
