# Matched browser visits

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
node benchmarks/browser-matched/fixtures.mjs --build
node benchmarks/browser-matched/fixtures.mjs --inventory > inventory.json
taskset -c 6-7 node benchmarks/browser-matched/run.mjs --smoke
taskset -c 6-7 node benchmarks/browser-matched/run.mjs --run
node benchmarks/browser-matched/summarize.mjs inventory.json < benchmarks/browser-matched/results/matched-TIMESTAMP.jsonl > summary.jsonl
```

Use the results path printed by `--run` in place of `matched-TIMESTAMP.jsonl`.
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

`--build` runs `npm ci` and the sample build scripts in `obj/`, adds SHA-384
integrity metadata to the copied manifests and builds the same small .NET 10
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
