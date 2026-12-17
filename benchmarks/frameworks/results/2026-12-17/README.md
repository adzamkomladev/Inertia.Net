# Framework comparison: Inertia.Net 1.14.0 with embedded V8

Use the [source snapshot](https://github.com/adzamkomladev/Inertia.Net/tree/9429ef840ee1f88d03f219fcd7aa8ccea2c73c9b/benchmarks/frameworks) and [workflow](https://github.com/adzamkomladev/Inertia.Net/blob/9429ef840ee1f88d03f219fcd7aa8ccea2c73c9b/.github/workflows/framework-bench.yml), rather than the default .NET 10 / Node benchmark on `main`. Dispatch `framework-bench.yml` at this revision with `split=routes` and no extra arguments. The workflow selects .NET 11 for the comparison app and adds tuned builds for page routes and Node clusters for compute routes.

| Stack | Configuration |
|---|---|
| Inertia.Net | ASP.NET Core 11.0.1, Inertia.Net and Inertia.Net.Ssr.V8 1.14.0, React 19.3.1, Inertia React 3.11.0, Ubuntu Linux x64 |
| JIT | EF Core 11.0.1, Npgsql EF provider 11.0.0, pooled context, tracked insert and `SaveChangesAsync` |
| Native AOT | Npgsql 11.0.0, parameterized SQL with no EF change tracking |
| Next.js | 16.5.2, React 19.3.1 |
| TanStack Start | 1.170.1, TanStack Router 1.171.0, React 19.3.1 |
| Nuxt | 4.7.1, Vue 3.5.47 |
| Laravel | 13.48.0, Inertia Laravel 3.8.0, Octane 2.28.0, FrankenPHP 1.13.5, PHP 8.5 |

PostgreSQL 18.7 and Redis 8.8.4 run alongside the load generator and apps. Each route gets a separate GitHub runner. Apps run one at a time with 2 CPUs and 2 GB each. Throughput uses 16 connections, 5 s warmup and 10 s of measurement. The fixed-rate tests use 1 s warmup and 10 s of measurement. Scaling repeats the compute data requests with 1, 2 and 4 CPUs.

## EF Core verification

The [initial run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49947903612) measured only 1,869 valid submissions/s for JIT. The app already pooled `BenchDb` and projected read results to DTOs. Its logging configuration still emitted successful EF commands, and Npgsql did not automatically prepare repeated statements.

The [diagnostic run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49958429673) tested four [variants](https://github.com/adzamkomladev/Inertia.Net/tree/0281d83845dbb2ffeadbfa4793f62fbe7202d24c) on each of three runners, changing the order. The table uses the per-runner `part.md` artifacts. Each trial ran parity, valid POSTs and the 25-row list in SSR mode. Rates are requests per second. CPU is application CPU time per valid POST, not end-to-end latency.

| Cumulative change | Xeon 6973P-C | Xeon 8573C | EPYC 9V74 | Median valid POST/s | Median CPU µs | Median list HTML/s | Median list JSON/s |
|---|---:|---:|---:|---:|---:|---:|---:|
| Original | 2,860 | 2,067 | 2,834 | 2,834 | 639 | 2,982 | 5,049 |
| Log EF commands at Warning and above | 3,513 | 2,328 | 3,512 | 3,512 | 550 | 3,461 | 6,178 |
| Also prepare repeated statements | 4,070 | 2,883 | 4,618 | 4,070 | 461 | 3,370 | 6,177 |
| Also replace tracked write with `ExecuteSqlAsync` | 5,765 | 2,637 | 5,045 | 5,045 | 308 | 3,477 | 6,445 |

The comparison keeps the third configuration. It improved valid POST throughput on all three runners while retaining EF's normal tracked insert. The JIT connection pool still allows ten connections. Each connection can prepare up to 16 statements after three uses. The fourth variant changes the work done by the ORM and was slower than the third on the 8573C. Its fixed-rate p99 at 50 POST/s was 59.896 ms on that machine and 269.779 ms on the EPYC, versus 1.476 and 2.952 ms with tracked prepared writes. These short trials do not establish the cause of the outliers.

## Reading the full runs

| GitHub Actions | Merged report | JIT valid POST/s | AOT valid POST/s |
|---|---|---:|---:|
| [49959766208](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49959766208) | [Run 1](run-1.md) | 3,242 | 5,338 |
| [49959766232](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49959766232) | [Run 2](run-2.md) | 4,193 | 8,579 |
| [49959766375](https://github.com/adzamkomladev/Inertia.Net/actions/runs/49959766375) | [Run 3](run-3.md) | 5,831 | 9,371 |

All 27 route jobs passed parity. None of the 972 route rows or 162 scaling rows reported overload. The CPU models in each report show why even the same build can produce different rates. Use the paired diagnostic trials above to assess the EF changes, not a ratio between the initial run and the full runs.

The docs use the median of three measurements **per cell**, including the median of the runs' reported p50s, not pooled request samples. The initial run and EF diagnostic are excluded. Use the `Apps` section from the home runner, `SSR` rows for page and JSON throughput and form posts, and the `/compute?n=20000` JSON route for heavy work. For Node heavy work, use the cluster rows. A result marked `overloaded` is not a numeric measurement.

Baseline .NET SSR uses one embedded V8 worker without render caching. Tuned SSR uses two workers, a 60 s render cache with 5 min stale allowance, in-memory props and startup prewarming for `/`, `/todos?perPage=25`, `/todos?perPage=100`, `/dashboard` and `/todos/new`. The shared load warmup prevents attribution of warm throughput to startup prewarming alone. The other stacks use their own caches; Next.js explicitly caches todo and dashboard components and data, not the home or form pages. Writes and compute have no tuned variants.
