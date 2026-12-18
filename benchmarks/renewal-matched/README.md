# R5 — foreground SSR during one simultaneous renewal wave

## Results · 18 December 2026

[Raw trials and summary](trials.tar.gz) · [Paired latency ranges](paired.csv) · [Excluded attempts](excluded.tar.gz)

All 27,000 foreground requests rendered successfully at 100/s. Each
automatic run renewed all 512 targets without a drop, retry or failed
write. The last write arrived 109, 181 and 217 ms after the common
deadline. Only 11, 19 and 22 foreground requests began during those
waves. A full window contains 3,000 requests; the deadline second contains
100. Values below are medians of three trials, with latency in ms.

| Version and policy | Full p95 | Full p99 | Deadline second p95 | Deadline second p99 | Driver lag p99 | Idle RSS MiB |
|---|---:|---:|---:|---:|---:|---:|
| 1.13.8 startup | 3.90 | 7.33 | 3.08 | 4.18 | 2.30 | 153.1 |
| 1.14.0 startup | 4.21 | 7.16 | 3.57 | 6.48 | 2.34 | 154.0 |
| 1.14.0 automatic | 4.86 | 9.56 | 4.20 | 5.74 | 4.48 | 156.2 |

With renewal enabled, 13, 33 and 32 renders entered the slot queue
across both traffic classes. Median per-run p99 queue wait was 6.88 ms
and scheduler start lag p99 was 178.96 ms. Full-window foreground p99
ranges overlapped (7.00–7.84 ms startup only, 6.16–10.49 ms automatic
on 1.14.0). The short wave and variable driver lag preclude a latency
ranking. These observations do not establish behavior at saturation.

The original 600/s schedule at `8f6e96d` was abandoned. Its baseline
passed, but two startup-only 1.14.0 trials exceeded driver lag limits
and a third dropped two offers. We retained all four traces and restarted
every arm at 100/s with the same lag thresholds. One round-three 1.13.8
trial at 100/s also exceeded the limits (p99 35.14 ms, max 144.08 ms).
Only that trial was replaced at the same rate. The archives use generic
host and runtime directory labels. To verify the accepted results offline:

```sh
mkdir -p out/published
tar -xzf trials.tar.gz -C out/published
node run.mjs verify full out/published
python3 compare.py out/published | cmp - paired.csv
```

## Reproduce the study

Run on an otherwise idle Linux x64 host with CPUs 0–7 available, the repository SDK,
.NET 10, Node 26 and Python 3. From `benchmarks/renewal-matched`:

```bash
export DOTNET_ROOT=/root/.dotnet
export PATH="$DOTNET_ROOT:/root/.local/share/vite-plus/js_runtime/node/26.15.0/bin:$PATH"
for v in 1.13.8 1.14.0; do
  dotnet build -c Release -p:AdapterVersion="$v" --artifacts-path "out/$v" -m:1 || exit 1
done
taskset -c 6-7 node run.mjs run smoke out/smoke
node run.mjs verify smoke out/smoke
python3 compare.py out/smoke
```

Use `-p:NuGetAudit=false` for an offline build with cached packages. For the serialized study:

```bash
taskset -c 6-7 node run.mjs run full out/study
node run.mjs verify full out/study
python3 compare.py out/study > out/study/paired.csv
```

The manifest records source and host assembly hashes, versions, hardware and schedule.
Each fresh Kestrel process produces an atomic round/mode checkpoint (including raw
request and queue samples) before acceptance checks. Repeat the run command to resume
after interruption; it checks the manifest and revalidates existing files. A failed
checkpoint stops the schedule. Preserve rejected directories and use a new directory
for a fresh schedule. `verify` replays checks and compares all recomputed summaries;
`compare.py` independently checks latency tails and emits per-round values plus
min/median/max across rounds. Keep the manifest, checkpoints and summary together.

## Controls

- Three rounds: 1.13.8 startup-only (`old`), 1.14.0 startup-only (`off`), 1.14.0
  automatic (`on`); reverse round two. Compare `on` to `off` for the policy effect,
  `off` to `old` for the release change. Smoke runs one 3 s round at 600/s, due at 2 s,
  with 400 ms idle. Smoke results are functional checks only.
- App and packaged embedded V8 on 0–5, Node driver on 6–7; affinity checked.
  Two workers, two active slots, 128 queued, 2 s queue timeout. Required SSR
  renders a deterministic 256-row catalog from page JSON. Every response must
  contain the route-specific rendered body and final row. This is a synthetic
  table template, not a component-framework throughput study.
- All hosts populate 512 configured anonymous URLs. Only injected UTC is held
  during setup; monotonic time and timers run normally. Verify every cache hit,
  then warm with 256 uncached foreground renders. The arm request resets counters
  and releases UTC at real speed. The 40 s lifetime, 20 s lead and zero jitter
  produce one common deadline at +20 s, verified via public diagnostics. The
  actual scheduler revisits endpoints two at a time; each must advance its
  deadline and report `stored`. No invalidation, simulated render or manual refresh.
- Open-loop 100 requests/s for 30 s, identical uncached visitor IDs and absolute
  offsets in every mode. Linux monotonic time aligns the host and driver.
  Drain straddlers. At 128 outstanding or after window close count a driver drop;
  never shift the schedule. Reject drops, bad bodies, errors, unexpected SSR
  outcomes, missed stores, retries, incomplete waves, abnormal shutdown, drain
  ≥500 ms, driver lag p99 ≥10 ms (50 ms smoke) or max ≥100 ms.

## Reading the numbers

Nearest-rank milliseconds. Latency starts at dispatch and ends after reading and
checking the body. Scheduled latency includes dispatch lag. `due` uses offers in
[20,21) s. `wave` uses offers from the deadline through the last confirmed write
(exclusive), applying the same index range to both controls within each round.
Prefer the predeclared full and due slices; wave length is outcome-dependent and
small-sample p99 can equal the maximum. `overlapMs` is descriptive for `on`
only: actual dispatch during the wave. No pooling across rounds.

`queueMs` measures gateway slot waits that entered the queue across both kinds
of render (immediate admissions omitted). Scheduler lag is deadline to attempt;
store time is deadline to completion event. Raw events distinguish `dropped`,
timeouts, retries and other non-store outcomes; render reasons include overload.
Process CPU seconds cover arm through drain (Linux process ticks for app including
V8; Node user + system for driver). RSS KiB is pre-arm, sampled load peak
(100 ms), and after 5 s idle before diagnostics, without forced GC. Shutdown
is timed SIGTERM to exit after idle; this comparison does not inject cancellation
or measure shutdown with pending work.
