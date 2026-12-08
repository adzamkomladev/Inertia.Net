# V8 foreground task experiment

Keep foreground task pumping disabled by default. It lowered peak RSS in all six Vue Home comparisons, with the largest savings at ten workers. The one-worker JIT case lost 5.5% throughput, beyond the roadmap's proposed 5% limit. The ten-worker Native AOT case warrants a follow-up on the packaged V8 engine.

## HTTP results

Each pair shows **V8 128 → V8 128 with one nonblocking foreground task before each render**. Both profiles use the same 128 MiB heap setting. Values are medians of three fresh-process rounds. Percentages are relative to V8 128, calculated before rounding.

| .NET host | Workers | Peak RSS, MiB | Change | Requests/s | Change | p99, ms | Change |
|---|---:|---:|---:|---:|---:|---:|---:|
| JIT | 1 | 243.0 → 237.8 | −2.1% | 20,394.0 → 19,280.4 | −5.5% | 11.79 → 9.66 | −18.1% |
| Native AOT | 1 | 188.7 → 181.7 | −3.7% | 20,143.0 → 19,210.4 | −4.6% | 11.91 → 9.75 | −18.1% |
| JIT | 4 | 371.7 → 349.4 | −6.0% | 36,474.7 → 35,270.1 | −3.3% | 4.38 → 4.44 | +1.4% |
| Native AOT | 4 | 309.5 → 291.5 | −5.8% | 35,157.4 → 34,478.7 | −1.9% | 4.17 → 4.24 | +1.7% |
| JIT | 10 | 611.2 → 547.0 | −10.5% | 35,101.9 → 34,996.2 | −0.3% | 5.15 → 4.83 | −6.2% |
| Native AOT | 10 | 563.2 → 505.3 | −10.3% | 34,998.4 → 35,422.6 | +1.2% | 4.82 → 4.51 | −6.4% |

- **Throughput** stayed within the proposed 5% loss in five of six comparisons.
- **p99 latency** stayed within the proposed 10% increase in all six comparisons.
- **Peak RSS** fell 64.2 MiB for ten JIT workers and 57.9 MiB for ten Native AOT workers. One-worker savings were 5.2 and 7.0 MiB.
- **All 36 timed rounds** verified the expected Vue Home response and exited cleanly. The prototype uses trusted fixtures. Production worker recovery and sustained memory require separate verification.

All cells ran on one Ubuntu 24.04 x64 VM with four logical CPUs on an Intel Xeon 6975P-C. The .NET 10 probe used the direct V8 prototype (v8go V8 15.8.62.84). The load generator used oha 1.17.0, 64 clients, a three-second warm-up and ten seconds under load. The sampler took RSS measurements every 100 ms. These figures apply to this run and fixture.

## Heap diagnostic

The fixed-render probe observed 20.05 MiB peak physical V8 heap for V8 128 and 18.80 MiB with foreground pumping. This run rendered 4,000 times in one isolate and forced two collections for diagnosis. The HTTP rounds never forced collection. Physical heap covers a different quantity than process RSS.

[GitHub Actions run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48158850787) · [All 36 HTTP rounds](foreground-rounds.csv) · [Medians](foreground-summary.csv) · [Heap samples](foreground-heap.csv) · [Earlier HTTP comparison](comparison.html)
