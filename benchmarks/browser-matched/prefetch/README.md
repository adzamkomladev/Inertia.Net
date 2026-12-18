# P8: Home → Contacts prefetch

## Results · 18 December 2026

[Raw windows](matched.jsonl.gz) · [Per-round counts, medians and ranges](summary.jsonl)

Across 72 windows, 2,103 cold SPA journeys passed validation. With a correct
prediction and 500 ms dwell on the constrained connection, the Contacts
script transferred before the click. Only the JSON request remained on
the network after it. The table shows medians of three window medians
on 1.14.0, **off → on**. Bytes are encoded bodies, excluding headers.

| Client | Home FCP ms | Click to form ms | Initial transfers | Initial bytes | After-click bytes | Whole journey bytes |
|---|---:|---:|---:|---:|---:|---:|
| React | 504 → 496 | 194.0 → 107.5 | 6 → 7 | 147,859 → 148,840 | 877 → 164 | 148,736 → 149,004 |
| Vue | 430 → 428 | 197.3 → 112.6 | 4 → 5 | 92,415 → 93,599 | 1,082 → 165 | 93,497 → 93,764 |
| Svelte | 408 → 416 | 193.0 → 110.3 | 5 → 6 | 82,166 → 83,554 | 1,283 → 165 | 83,449 → 83,719 |

The form appeared about 83–87 ms sooner, close to one simulated round trip.
The 1.13.8 global allowlist also moved the form forward (React 194.9 → 109.7,
Vue 198.9 → 112.0, Svelte 196.4 → 112.2 ms). This is a benefit of fetching
the right script early, not an upgrade speedup. Unconstrained 1.14.0
navigation medians changed by at most 5 ms. Home FCP did not consistently
improve. A visitor who never clicks still pays for the early transfer.

The 12 separate data-saver smoke controls verified suppression on 1.14.0
and the original waterfall on 1.13.8. The archive substitutes a common
host label for the machine name and preserves the original fingerprint.
To reproduce the summary from this directory:

```sh
gzip -dc matched.jsonl.gz > /tmp/prefetch-windows.jsonl
node verify.mjs /tmp/prefetch-windows.jsonl | cmp - summary.jsonl
```

## Reproduce the study

Run from the repository root with the [matched browser prerequisites](../README.md#reproduce),
Node 26.15.0, Playwright 1.64.1 and its Chromium. Use an otherwise idle host.

```sh
p=benchmarks/browser-matched/prefetch
node benchmarks/browser-matched/fixtures.mjs --build-recorded
node "$p/run.mjs" --build
node "$p/run.mjs" --plan
taskset -c 6-7 node "$p/run.mjs" --smoke
node "$p/verify.mjs" --smoke "$p/results/smoke-TIMESTAMP.jsonl"
taskset -c 6-7 node "$p/run.mjs" --run
node "$p/verify.mjs" "$p/results/matched-TIMESTAMP.jsonl" > "$p/results/summary.jsonl"
```

Use the paths printed by the runner. Skip `--build-recorded` if the matched
fixtures already exist. `--build` and each run check the copied clients against
the [recorded inventory](../inventory-2026-12-17.json), including SHA-384 hashes,
templates, package versions and import graphs from revision `50d14d1`.
The verifier only needs the repository, Node and the JSONL file.

Each flushed line checkpoints one complete window. After interruption:

```sh
taskset -c 6-7 node "$p/run.mjs" --resume "$p/results/matched-TIMESTAMP.jsonl"
```

This validates the ordered prefix, including the host, settings, driver,
fixture and DLL fingerprint, copies complete lines unchanged into a new file
and restarts the unfinished window from scratch. Keep the original file.
Smoke traces cannot substitute for timed windows.

## What is compared

- Cold SPA Home on React, Vue and Svelte, with entry hints, integrity, nonce
  CSP, response compression and immutable assets. Both packages run with
  prefetch off and with waterfall concurrency one. **1.13.8 on** uses a
  global `PrefetchEntries` allowlist for Contacts/Create; it also queues its
  static dependencies shared with Home. **1.14.0 on** selects Contacts/Create
  only from Home via `PrefetchEntriesForPage`, with `PrefetchMaxFiles = 1`.
  This measures the two configurations together, not the selector in isolation.
- Unshaped loopback and CDP 80 ms latency, 10 Mbit/s down, 5 Mbit/s up.
  Three rounds reverse both package and off/on order in round two. Each
  of 72 windows starts a fresh .NET host (CPUs 0–5) and Chromium process
  (driver and browser on 6–7), warms the host with one HTTP GET and repeats
  whole journeys in new browser contexts for ≥30 s and ≥3 journeys.
  Allow at least 36 minutes plus startup and drain.
- Wait for Home mount, title and first contentful paint (FCP), then allow
  500 ms of dwell in **both** arms before clicking Contacts. Require Inertia
  JSON and the form in the same document. `navigation` is click to form DOM
  insertion, not paint. Times are milliseconds. This measures a successful
  prediction with time to finish, not immediate clicks or prediction accuracy.
- Smoke visits each cell once plus an extra on visit with
  `navigator.connection.saveData` forced true. Expect suppression on 1.14.0
  and the original waterfall on 1.13.8. Smoke is diagnostic only.
- Validate the manifest paths, low-priority links, completed pre-click
  transfers and subsequent script use. Contacts JS must transfer exactly
  once: by link before click when active, otherwise after click. Contacts
  JSON always transfers after click. Browser, CSP and request errors abort.
- `initial` covers all Navigation/Resource Timing entries starting before
  click, including speculation; `later` covers the rest. `total` spans the
  journey. `requests` includes cache hits, `networkRequests` counts positive
  transfer sizes, `encodedBytes` sums transferred encoded bodies and
  `transferBytes` includes Chromium's estimated headers. Initial bytes
  include the waterfall script in HTML. Compare within client and network
  using each window's medians and the min/median/max of those three medians.
