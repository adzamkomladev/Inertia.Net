# Native V8 SSR results, 8 December 2026

On the uncached React 25-row fixture, four native V8 workers delivered 8.4 times
QuickJS throughput for 61% more peak RSS. They used 67% less summed peak RSS than
four Node sidecars with similar median throughput. The Node throughput range was
wide enough that these data cannot establish a throughput winner between Node and V8.

| Engine | Workers | Renders/s (range) | CPU ms/render | p50 ms | p99 ms | Median RSS MiB | Peak RSS MiB |
|---|---:|---:|---:|---:|---:|---:|---:|
| QuickJS | 1 | 17.2 (12.8–42.7) | 66.98 | 60.56 | 145.05 | 84.3 | 84.3 |
| Native V8 | 1 | 235.1 (160.8–348.5) | 5.78 | 2.44 | 14.71 | 117.6 | 127.1 |
| Node | 1 | 151.7 (126.5–176.4) | 12.83 | 4.59 | 21.71 | 185.0 | 187.3 |
| QuickJS | 4 | 67.3 (55.6–75.1) | 66.18 | 49.85 | 126.70 | 97.4 | 98.9 |
| Native V8 | 4 | 562.9 (450.6–642.1) | 7.68 | 4.16 | 28.88 | 154.5 | 159.5 |
| Node | 4 | 540.1 (157.4–880.3) | 7.61 | 5.18 | 32.03 | 474.9 | 487.2 |

Each metric is the median of three fresh-process runs. Peak RSS is the median of
the three sampled maxima. Node includes .NET and all managed sidecars, so shared
resident pages may count multiple times. All 23,563 measured results matched the
fixture. See [raw observations](react.csv) and [methodology](README.md).

## Environment and scope

- Inertia.Net 2b5bfe4, Release net10.0, SDK 11.0.100, runtime 10.0.15.
- Ubuntu 22.04 under WSL2, Intel i5-8265U, eight logical CPUs, 7.7 GiB RAM.
- V8 15.8.62.84-v8go, Clang 22.1.8, Node 26.14.0, Linux x64 QuickJS native library
  from Inertia.Net.Ssr.QuickJs 1.12.1 with the managed engine built from source.
- Two seconds of warmup, five seconds of measurement, one client per worker.
  No background compiler or other benchmark launched intentionally during timing.
- The host was shared and noisy. The third four-worker Node run fell to 157.4
  renders/s from 880.3 in round two. The single-worker QuickJS runs included only
  64–214 measured renders each. Treat latency tails and exact ratios as provisional.

The strongest case for another engine is a single-process deployment with expensive
uncached React rendering. QuickJS retained the smallest footprint in every round.
A dedicated-host rerun with longer warmups, more pages, steady-state memory sampling
and the stock Node bundle would help decide whether to maintain a V8 package.
These data do not isolate ClearScript overhead and should not be compared directly
with the earlier research or the Rust PR's different machines and workloads.
