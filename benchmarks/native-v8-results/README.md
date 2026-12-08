# Inertia.Net SSR on Linux · 8 December 2026

[All nine comparison tables](tables.md) · [Interactive comparison](comparison.html) · [Medians and ranges](medians.csv) · [Raw rounds](linux.csv) · [Actions run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48125234159)

Download the HTML and open it locally to switch metrics, worker counts and fixtures. The measurements are embedded in the file.

**Native AOT reduced peak RSS in 130 of 135 matched comparisons.** The median saving was 46.7 MiB. Across the 27 Native AOT workloads, QuickJS always used the least peak memory and direct V8 always delivered the highest throughput. Native AOT describes the .NET host. The JavaScript engines keep their own execution models.

| Renderer | Lower AOT peak | Median peak saving | Median typical saving | Median throughput change |
|---|---:|---:|---:|---:|
| QuickJS | 27/27 | 45.3 MiB | 44.1 MiB | +0.3% |
| Direct V8 | 27/27 | 46.0 MiB | 43.6 MiB | −0.7% |
| ClearScript V8 | 27/27 | 43.4 MiB | 40.2 MiB | −2.9% |
| Node | 24/27 | 54.5 MiB | 52.3 MiB | +6.7% |
| Bun | 25/27 | 52.9 MiB | 51.7 MiB | +7.4% |

Each comparison pairs JIT and AOT on the same framework, page, engine and worker count. Savings are JIT minus AOT. Throughput changes are paired percentage changes. Small differences can be noise.

## Can Native AOT match Laravel Rust's memory figures?

Home pages, median sampled peak RSS. The Rust figures are from the [PR author's benchmark](https://github.com/laravel/rust-framework/pull/838), preserved in [this CSV](laravel-rust.csv). The author reported MB and published no four-worker result. Inertia.Net reports MiB. One MiB is 1.048576 decimal MB.

| Framework | Host and renderer | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| React | QuickJS Native AOT | 69.1 MiB | 129.4 MiB | 160.6 MiB |
| React | Direct V8 Native AOT | 161.9 MiB | 230.2 MiB | 276.6 MiB |
| React | Laravel Rust V8 | 98 MB | Unreported | 221 MB |
| Vue | QuickJS Native AOT | 58.2 MiB | 94.9 MiB | 163.9 MiB |
| Vue | Direct V8 Native AOT | 187.7 MiB | 535.5 MiB | 1,029.3 MiB |
| Vue | Laravel Rust V8 | 124 MB | Unreported | 449 MB |
| Svelte | QuickJS Native AOT | 113.2 MiB | 123.9 MiB | 139.5 MiB |
| Svelte | Direct V8 Native AOT | 156.3 MiB | 219.6 MiB | 245.2 MiB |
| Svelte | Laravel Rust V8 | 84 MB | Unreported | 142 MB |

QuickJS came in below the reported Rust figures for React and Vue. Svelte was higher at one worker and close at ten. Direct V8 was higher at both shared worker counts for all three frameworks. These comparisons are directional. The PR used HTTP requests to its own starter pages, concurrency 64, a 10-core Apple M1 Max running macOS, 10-second rounds and 100 ms RSS sampling. Inertia.Net measured gateway renders on different pages and hardware. The two throughput columns in the [full tables](tables.md) have different denominators and cannot establish a cross-framework winner.

## Choosing a renderer

For tight memory budgets, use QuickJS with Native AOT and check the actual page cost. For uncached React tables, direct V8 is worth further development. On React with 25 rows and four workers, Native AOT delivered 9,651 renders/s at 415.9 MiB for direct V8, 505 at 57.4 MiB for QuickJS and 5,345 at 524.5 MiB for Node. On Vue, direct V8 sometimes consumed more than ClearScript, particularly with ten workers.

Four workers were a better starting point than ten on these four-vCPU runners. Across the nine direct V8 Native AOT workloads, the median ten-to-four worker ratio was 1.00× throughput and 1.89× peak memory. This is not a sizing rule for a ten-core machine.

## Verification and limits

- [Commit c5810ac](https://github.com/adzamkomladev/Inertia.Net/commit/c5810ac4a54cd6a7da21af171e369ba467f046de), Linux x64, Ubuntu 24.04, .NET 10.0.15, Node 26.14.0, Bun 1.3.14, ClearScript 7.5.1.1, direct V8 15.8.62.84, QuickJS native library from 1.12.1. See the [harness](../native-v8/README.md) and [workflow](../../.github/workflows/native-v8-benchmark.yml).
- All 810 timed runs passed without retries. They produced 56,976,761 verified renders across 270 configurations. Every configuration has three fresh-process rounds of five seconds after two seconds of warmup. The host checks its compilation mode and verifies head and body bytes on every render. The three CSVs in the harness directory and [first JIT-only run](first-jit.csv) are separate from this matrix.
- Each framework and page had its own four-vCPU machine. React and Svelte Home ran on Intel Xeon 6975P-C. Vue and Svelte 25 used AMD EPYC 7763. Svelte 100 used AMD EPYC 9V45. Compare engines within each workload. These short runs cannot establish long-term memory stability.
- Peak and typical memory are the medians of three sampled maxima and three within-run medians, respectively. Samples sum process RSS, including the Node or Bun children, every 50 ms nominally. This may double-count shared pages. Results measure runtime memory, not disk footprint.
- ClearScript Native AOT generated trim and AOT warnings. Its Svelte Home preflight returned output and then exited with SIGSEGV. One retry succeeded. Keep this configuration experimental.
- A previous run had intermittent Bun HTTP connection failures around the first health probe. The final run used a 30-second liveness interval for both sidecars and a 60-second Bun idle timeout. Startup health checks still ran. This does not isolate the cause or validate production defaults. The direct V8 prototype loads the compiled Native AOT shared library from the C++ launcher. The earlier static-link experiment crashed and is excluded.
