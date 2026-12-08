# Packaged V8 versus the prototype

[GitHub Actions](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48160019965) · [All 162 rounds](preview-rounds.csv) · [Medians](preview-summary.csv) · [Interactive comparison](../native-v8-results/comparison.html)

Each GitHub Linux runner tested all three worker counts for one framework. The two V8 builds use the same 128 MiB heap setting per isolate, the same fixtures and the same HTTP load. The preview uses V8 15.8.62.23 with the normal .NET entry point and the worker recovery logic. The prototype uses V8 15.8.62.84-v8go and its custom launcher. Differences include the V8 revision, configuration, bridge and host packaging.

The table shows medians from three fresh runs per cell. The load used 64 concurrent clients, a three-second warm-up and ten seconds of measurement.

- React on Intel(R) Xeon(R) 6975P-C
- Vue on AMD EPYC 9V74 80-Core Processor
- Svelte on Intel(R) Xeon(R) 6975P-C

| Framework | Workers | Host | SSR off peak MiB | Prototype peak MiB | Preview peak MiB | Preview extra peak MiB | Prototype req/s | Preview req/s | Preview p99 ms |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|
| React | 1 | Native AOT | 115.6 | 154.4 | 164.3 | +48.7 | 32,640 | 31,449 | 2.63 |
| React | 1 | JIT | 169.5 | 212.3 | 220.1 | +50.6 | 33,600 | 32,557 | 2.93 |
| React | 4 | Native AOT | 115.6 | 189.9 | 211.2 | +95.6 | 58,821 | 55,591 | 1.86 |
| React | 4 | JIT | 169.4 | 246.8 | 266.9 | +97.5 | 61,752 | 58,376 | 1.99 |
| React | 10 | Native AOT | 115.4 | 258.2 | 308.0 | +192.6 | 59,689 | 59,032 | 2.27 |
| React | 10 | JIT | 169.6 | 314.9 | 363.6 | +194.0 | 60,793 | 59,433 | 2.39 |
| Vue | 1 | Native AOT | 51.6 | 123.9 | 132.0 | +80.4 | 11,523 | 10,718 | 10.91 |
| Vue | 1 | JIT | 105.5 | 179.4 | 186.0 | +80.5 | 12,867 | 12,078 | 10.28 |
| Vue | 4 | Native AOT | 51.6 | 248.6 | 249.0 | +197.4 | 22,347 | 20,826 | 5.75 |
| Vue | 4 | JIT | 105.6 | 306.6 | 316.3 | +210.7 | 23,000 | 21,616 | 5.89 |
| Vue | 10 | Native AOT | 51.6 | 497.2 | 493.1 | +441.5 | 24,188 | 23,207 | 6.42 |
| Vue | 10 | JIT | 105.7 | 548.1 | 552.6 | +446.9 | 24,425 | 23,521 | 6.70 |
| Svelte | 1 | Native AOT | 115.6 | 153.8 | 157.9 | +42.3 | 52,900 | 52,131 | 1.78 |
| Svelte | 1 | JIT | 169.5 | 211.6 | 218.3 | +48.8 | 53,078 | 52,911 | 1.92 |
| Svelte | 4 | Native AOT | 115.6 | 185.6 | 196.3 | +80.7 | 78,937 | 77,933 | 1.29 |
| Svelte | 4 | JIT | 169.5 | 238.1 | 254.7 | +85.2 | 84,694 | 82,434 | 1.34 |
| Svelte | 10 | Native AOT | 115.6 | 208.8 | 268.6 | +153.0 | 81,018 | 80,916 | 1.69 |
| Svelte | 10 | JIT | 169.4 | 266.9 | 323.5 | +154.1 | 83,914 | 81,922 | 1.81 |

Relative to the prototype, the paired median changes were +6.1% peak RSS, -3.4% throughput, -2.5% p99. Compare each pair within its runner and .NET mode.

Vue Native AOT at four workers reached 90% of the ten-worker throughput and used about half the peak RSS on this runner. Ten workers also raised p99 from 5.75 ms to 6.42 ms. Size to the application's own traffic and memory budget.

The [Laravel Rust PR](https://github.com/laravel/rust-framework/pull/838) reports its Vue starter at 124 MB with one worker and 449 MB with ten. These are peak RSS figures from a different app and machine. The PR has no four-worker or SSR-off result.
