# Same-host SPA and EF comparison

## Results, 17 December 2026

[Raw trials](2026-12-17/trials.csv) · [Ranges and medians](2026-12-17/summary.csv) · [Environment and package hashes](2026-12-17/environment.json)

The 198 fresh processes completed **1,058,402 timed responses** on the
same Linux x64 AMD EPYC VM, .NET 10.0.16 JIT, workstation GC, six app CPUs
and two driver CPUs. All 66 configurations passed three rounds with no
rejected attempts. The driver offered 200 requests/s, or 80/s for text.
The table shows median managed bytes allocated per request, rounded to the
nearest byte. The response hashes matched across equivalent variants.

| Request | 1.13.8 | 1.14.0 | 1.14.0 with `SegmentLargeStrings` |
|---|---:|---:|---:|
| 1,000-row pagination only, eager list | 337,685 | 337,083 | — |
| 1,000-row pagination only, lazy list | 2,562 | 2,564 | — |
| Authenticated stats only, eager list | 116,846 | 116,230 | — |
| Authenticated stats only, lazy list | 89,986 | 90,239 | — |
| 256 KiB text | 10,450 | 9,754 | 10,060 |
| 350 KiB text | 1,084,897 | 1,085,060 | 7,423 |
| 512 KiB text | 2,110,481 | 2,110,316 | 11,202 |
| 1 MiB text | 3,164,479 | 3,163,905 | 1,195,803 |

For a pagination-only visit, putting the list behind `Prop` avoided building
1,000 rows while sending the same 178 bytes. The authenticated stats reload
went from two SQL queries to one and kept the same 131-byte JSON. Both
versions support these patterns. Upgrading alone did not skip the eager work.

The 1.14.0 segmentation option reduced allocations for the 350 KiB, 512 KiB
and 1 MiB fixtures. At 256 KiB the ranges overlapped. These fixtures use
prebuilt ASCII strings. They do not measure retained buffers or establish
a universal threshold for enabling segmentation.

Latency varied even at the same offered rate. For example, the default
1.14.0 1 MiB p95 ranged from 7.056 to 79.031 ms across processes; the
segmented range was 7.638 to 18.255 ms. These measurements do not establish
a consistent latency advantage. Check the recorded data without a rebuild:

```sh
python3 benchmarks/spa-matched/verify.py benchmarks/spa-matched/2026-12-17
```

## Reproduce

Linux, Bash, Git with `5e87522` available, Python 3.10+, `taskset`, the repository SDK, .NET 10 runtime and NuGet access. Run from the repository root on an idle host. Check the allowed CPU list and adjust `--server` and `--client` to disjoint sets if needed.

```sh
python3 benchmarks/spa-matched/run.py --list
bash benchmarks/spa-matched/build.sh
# Short diagnostic only
python3 benchmarks/spa-matched/run.py --rounds 1 --warmup 1 --seconds 2
# Full matched suite, or just the authenticated comparison
python3 benchmarks/spa-matched/run.py --server 0-5 --client 6-7 --text-rate 80
python3 benchmarks/spa-matched/verify.py benchmarks/spa-matched/results/TIMESTAMP --build
python3 benchmarks/spa-matched/run.py --cases '^ef-' --rate 200
```

The build takes the raw HTTP/1.1 driver, data, SQLite model/seed and HTML template from [HostingProbe at 5e87522](https://github.com/adzamkomladev/Inertia.Net/tree/5e87522/tests/Inertia.Net.HostingProbe). It builds the same Release JIT consumer against exact NuGet versions in separate output and intermediate directories. The 1.13.8 binary drives both servers. The runner checks resolved package versions, process identity, workstation GC and affinity. Use `--port` to change the loopback port (52891). The fixture signs in a synthetic user without credentials; run locally.

The optional `--build` check compares the adapter DLLs in both local build
outputs to the SHA-256 digests of `lib/net10.0/Inertia.Net.dll` extracted
from the published packages. It also checks the run settings and NuGet
content hashes in `environment.json` against the dependency manifests.
Omit it to check the CSV files alone.

The default schedule uses three rounds, reversing the entire order on even rounds, one fresh process per trial, 16 connections, 5 s warmup, 30 s timed at 200 requests/s **total**. The full 198 trials take at least 116 minutes. Replace `TIMESTAMP` with the run directory printed at startup. The verifier expects the full 200/s and 80/s comparison above. Increase `--seconds` for more samples in separate studies. Rates outside ±2% fail; lower the target for both versions if needed. `--rate 0` is separate closed-loop saturation, not matched offered load. Short runs are diagnostics. Inspect ranges, rerun noisy cases and avoid inferring wins from overlapping ranges or fixed-rate throughput.

The initial two-second diagnostic completed 439 requests in the 1 MiB segmented
case at a target of 400. The comparison above therefore uses 80/s across all
text variants and 200/s elsewhere. `rejected.jsonl` preserves every out-of-band
rate measurement. A rate miss gets one fresh-process repeat at unchanged settings.
Two misses leave that group incomplete and suppress the summary. Response, SQL
and work mismatches still abort immediately.

- `keys` reuses literal 5–20 prop controls and 1,000/1,024/2,048-key narrow selects. `nested` selects or excludes 50 evenly spaced children of 1,000. `text` uses prebuilt ASCII KiB; `text-segmented` is an additional **1.14.0-only** opt-in against its own default.
- `rows` uses fresh 25/1,000-row fixtures, full HTML and JSON, eager/lazy pagination-only and lazy list exclusion. `ef` signs in user 1 of 10, verifies the initial 25 rows and deferred group, then measures stats-only reloads. The async EF reader interceptor requires one count plus one eager or zero lazy list queries per visit. Compare releases **within** a handler; lazy loading exists in both.
- `deferred`, `once`, `validation` and `live` exercise grouped reloads, previously loaded props, validation errors on a partial response and live-triggered HTTP refresh shape. No browser, form submission, live transport, SSR, TLS, compression, Vite bundle or Native AOT. HTML uses the probe's standalone shell. Historical [JSON and SQLite hashes](../../docs/evidence/perf-2026-12-16/README.md) are controls, not timing baselines.

`results/<timestamp>/` contains `environment.json`, accepted `trials.csv` rows and, only on completion, `summary.csv` (min/median/max of trial metrics, not pooled percentiles). Each trial checks response contracts and byte hashes before and after load; timed traffic checks status, not every body. Wrong work totals, SSR outcomes or mismatches abort. Body bytes exclude headers. Loaded latency uses the probe histogram and includes time overdue on busy connections. Timed counts include completions in the window, including requests already in flight, excluding drain. SQL, handler/loader totals, process-wide managed allocation and GC deltas include warmup and drain and small metrics overhead. They exclude setup and reference visits. No native memory, peak RSS or retained heap measurement.
