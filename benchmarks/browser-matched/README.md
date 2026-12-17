# Matched browser visits

## Browser results, 17 December 2026

[Raw trace](matched-2026-12-17.jsonl.gz) · [Ranges and medians](summary-2026-12-17.jsonl) · [Asset inventory](inventory-2026-12-17.json)

With 1.14.0, preloading Home's static imports moved the median cold SPA
mount about **88–99 ms earlier** than entry hints alone on the constrained
connection. Preloading just Home did not consistently help. The manual
static hints on 1.13.8 showed a similar benefit. `PreloadPageImports`
automates those hints using the Vite manifest.

The table shows cold Home visits with 80 ms simulated latency and a
10 Mbit/s download limit. Each cell gives milliseconds for **entry / page /
static** hints, rounded from the median of three per-window medians.
Mount is the framework callback. First contentful paint (FCP) measures
when the browser first paints content.

| Client | Rendering | Package | Mount (ms) | FCP (ms) |
|---|---|---|---:|---:|
| React | SPA | 1.13.8 | 506 / 498 / 404 | 516 / 504 / 416 |
| React | SPA | 1.14.0 | 496 / 509 / 401 | 508 / 524 / 416 |
| React | SSR | 1.13.8 | 484 / 490 / 403 | 120 / 126 / 124 |
| React | SSR | 1.14.0 | 479 / 478 / 422 | 120 / 120 / 130 |
| Vue | SPA | 1.13.8 | 416 / 413 / 314 | 432 / 428 / 334 |
| Vue | SPA | 1.14.0 | 414 / 405 / 315 | 430 / 424 / 332 |
| Vue | SSR | 1.13.8 | 413 / 409 / 310 | 120 / 124 / 124 |
| Vue | SSR | 1.14.0 | 414 / 409 / 309 | 124 / 124 / 120 |
| Svelte | SPA | 1.13.8 | 395 / 392 / 306 | 408 / 408 / 324 |
| Svelte | SPA | 1.14.0 | 399 / 394 / 312 | 418 / 412 / 326 |
| Svelte | SSR | 1.13.8 | 399 / 395 / 311 | 120 / 120 / 124 |
| Svelte | SSR | 1.14.0 | 404 / 399 / 310 | 124 / 120 / 124 |

With SSR the browser painted content well before mount, and static hints
did not consistently move FCP earlier. On unshaped loopback the 1.14.0
cold SPA mount ranges for entry and static hints overlapped for every
client. Compare within a client and network profile; the apps use
different bundles.

The 216 windows covered 6,974 cold/warm pairs: 2,180 React, 2,318 Vue and
2,476 Svelte. All 13,948 journeys transferred the expected paths. Every
warm journey transferred only Home HTML and Contacts JSON. The summary
includes warm timings, click-to-form latency and transferred bytes.

Verify the timed trace from this directory without starting any hosts:

```sh
gzip -dc matched-2026-12-17.jsonl.gz | node summarize.mjs inventory-2026-12-17.json > checked.jsonl
cmp checked.jsonl summary-2026-12-17.jsonl
```

## Smoke verification, 17 December 2026

The [diagnostic trace](smoke-2026-12-17.jsonl.gz) contains 72 cold/warm
pairs on Chromium 156.0.8078.4. A Vue SSR host missed its startup deadline
before pair 46. Recovery preserved the first 45 pairs byte for byte and
completed the remaining 27 with the same build fingerprint and Node 26.15.0.

Cold Home visits transferred five JavaScript assets for React, three for
Vue and four for Svelte. Each cold Contacts navigation transferred one
additional chunk. Warm journeys transferred only the HTML and the Contacts
JSON. These are asset checks, not timing comparisons.

Verify the saved trace from this directory without starting any hosts:

```sh
gzip -dc smoke-2026-12-17.jsonl.gz | node summarize.mjs --smoke inventory-2026-12-17.json
```

## Reproduce

Run from the repository root with Node 24.2+ (or 22.18+), the repo SDK,
`tests/e2e` Playwright and its Chromium installed. Use a quiet host, with
loopback port 13714 free. The first two commands only inspect local files:

```sh
node benchmarks/browser-matched/fixtures.mjs --check
node benchmarks/browser-matched/run.mjs --plan
```

`--check` needs existing sample Vite builds; it verifies the Home instrumentation
anchors and walks the JS import graphs. It is optional. **After other measurements
finish**, prepare isolated copies, smoke-test all cells, then run the comparison:

```sh
node benchmarks/browser-matched/fixtures.mjs --build-recorded
node benchmarks/browser-matched/fixtures.mjs --inventory > inventory.json
taskset -c 6-7 node benchmarks/browser-matched/run.mjs --smoke
node benchmarks/browser-matched/summarize.mjs --smoke inventory.json < benchmarks/browser-matched/results/smoke-TIMESTAMP.jsonl
taskset -c 6-7 node benchmarks/browser-matched/run.mjs --run
node benchmarks/browser-matched/summarize.mjs inventory.json < benchmarks/browser-matched/results/matched-TIMESTAMP.jsonl > summary.jsonl
```

Use the results paths printed by `--smoke` and `--run` in place of the
timestamped examples. `--smoke` verifies one pair per configuration without
computing performance summaries.
The summary checks all 216 windows and recomputes transfer counts from each
timeline. It reports the range and median of the three per-process medians.

The [December fixture inventory](inventory-2026-12-17.json) records the
client package versions, hinted paths, Home and Contacts asset sets and
SHA-384 integrity values. `--inventory` checks the built files against the
manifest and both templates. Pass the corresponding inventory to the
summarizer to check which assets loaded before and after each click, even
without rebuilding the samples.

After an interruption, use `taskset -c 6-7 node benchmarks/browser-matched/run.mjs --resume FILE`
with the interrupted full run's JSONL path. The runner checks the host, builds,
settings and window order, copies complete windows to a new file, and starts
the unfinished window in a fresh process. Keep the original file for diagnosis.
The runner allows up to three host launches per window if the listener
never becomes ready. It logs each retry before any browser visits. A failed
visit or validation stops the run immediately.

Use Linux with CPUs 0–7 available. The host and managed SSR inherit CPUs 0–5
from the runner's `taskset` launch; the driver and Chromium share CPUs 6–7.

`--build-recorded` uses Git and tar to read the three sample trees at
[`50d14d1`](https://github.com/adzamkomladev/Inertia.Net/commit/50d14d1283be42f6cae5e1ff4e8b5414b7190edc),
including the Vite 8.3.6 lockfiles. Fetch that commit first in a shallow
checkout. Use `--build` for a separate experiment with current samples.
Both modes run `npm ci` and the sample build scripts in `obj/`, add SHA-384
integrity metadata to the copied manifests and build the same small .NET 10
host against exact published packages. Both versions use identical client and
managed Node SSR bundles. Rebuild after sample changes. This isolates loading
from sample backend differences, live subscriptions and waterfall prefetch.
It does not benchmark MVC, FastEndpoints, live transport or next-page prefetch.

- React, Vue and Svelte × SPA and required SSR × unshaped loopback and CDP
  80 ms latency / 10 Mbit/s down / 5 Mbit/s up × three hint sets. `entry`
  includes the entry's own static imports; `page` adds Home; `static` also
  hints Home's static JS closure. **1.13.8 static is a manual template control**;
  1.14.0 uses `PreloadPageImports`. Hints are checked against the manifest.
- Each version and cell gets a fresh server and Chromium process, one untimed
  HTTP warmup and repeated pairs. Cold is a fresh context. Warm is a new tab
  in that context after the complete cold journey. Both visit `/` then click
  Contacts and require an Inertia JSON response and the form. Cache status is
  checked for both pages' chunks. Cold refers to browser cache, not server JIT.
- Smoke is one pair per cell (144 visits), diagnostic only. Full runs alternate
  version order across three rounds, at least 30 seconds and three pairs per
  window (216 windows, at least 108 minutes plus startup and drain). Windows
  cover whole paired journeys, not separate 30-second cold and warm streams.
- `results/*.jsonl` has one record per completed pair. Keep only complete runs;
  the first failed check aborts, leaving partial data for diagnosis. Reject
  failed requests, missing or repeatedly transferred JS, incorrect hints,
  CSP/SRI violations, SSR fallback, hydration errors and full-page navigation.
  `mounted` is the Home framework mount callback, not pure hydration CPU time;
  SSR FCP can precede it. `navigation` measures click to form DOM insertion,
  not a second FCP. All times are milliseconds from navigation except durations.
- `timeline` uses same-origin Navigation/Resource Timing. `requests` counts
  entries, including cache; `networkRequests` counts positive transfer sizes.
  `encodedBytes` sums encoded bodies for those transfers, excluding headers;
  `transferBytes` includes Chromium's estimated header cost. Compare per-round
  medians, counts and ranges within each client/render/cache/network combination;
  extend or repeat noisy cells before drawing conclusions.
