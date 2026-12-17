Each app in Docker with --cpus 2 --memory 2g; 16 keep-alive connections, 5 s warmup, 10 s measured.

Split run: each part ran on its own GitHub runner, so numbers from different parts come from different machines.
- Part 1 (--routes home): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 2 (--routes todos25): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 3 (--routes todos100): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 4 (--routes dashboard): 4 CPUs, Intel(R) Xeon(R) 6975P-C
- Part 5 (--routes new): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 6 (--routes create): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 7 (--routes invalid): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 8 (--routes compute): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 9 (--routes parallel): 4 CPUs, Intel(R) Xeon(R) 6975P-C

"overloaded": at least one request failed or (SSR) was not server-rendered.

## Apps

| Framework | Mode | Image MB | Cold start ms | Memory at rest MB |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | SSR | 136 | 799 | 41 |
| Inertia.Net (JIT) | SPA | 111 | 583 | 30 |
| Inertia.Net (JIT, tuned) | SSR | 136 | 562 | 73 |
| Inertia.Net (JIT, tuned) | SPA | 111 | 450 | 26 |
| Inertia.Net (Native AOT) | SSR | 94 | 298 | 29 |
| Inertia.Net (Native AOT) | SPA | 70 | 233 | 18 |
| Inertia.Net (Native AOT, tuned) | SSR | 94 | 285 | 38 |
| Inertia.Net (Native AOT, tuned) | SPA | 70 | 228 | 17 |
| Next.js | SSR | 63 | 947 | 85 |
| Next.js | SPA (nearest) | 63 | 814 | 74 |
| Next.js (tuned) | SSR | 63 | 950 | 85 |
| Next.js (tuned) | SPA (nearest) | 63 | 806 | 74 |
| Next.js (cluster) | SSR | 63 | 1192 | 166 |
| Next.js (cluster) | SPA (nearest) | 63 | 1068 | 150 |
| TanStack Start | SSR | 60 | 374 | 30 |
| TanStack Start | SPA | 60 | 372 | 28 |
| TanStack Start (tuned) | SSR | 60 | 381 | 30 |
| TanStack Start (tuned) | SPA | 60 | 379 | 29 |
| TanStack Start (cluster) | SSR | 60 | 389 | 78 |
| TanStack Start (cluster) | SPA | 60 | 393 | 72 |
| Nuxt | SSR | 61 | 876 | 136 |
| Nuxt | SPA | 61 | 372 | 138 |
| Nuxt (tuned) | SSR | 61 | 881 | 136 |
| Nuxt (tuned) | SPA | 61 | 393 | 134 |
| Nuxt (cluster) | SSR | 61 | 953 | 284 |
| Nuxt (cluster) | SPA | 61 | 468 | 182 |
| Laravel (Octane, FrankenPHP) | SSR | 103 | 1075 | 154 |
| Laravel (Octane, FrankenPHP) | SPA | 81 | 953 | 100 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | 103 | 1168 | 154 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | 81 | 975 | 100 |

## Routes

`page` is a first visit (HTML); `json` is the data a client-side navigation fetches (an Inertia visit, or the app's /api route).
`POST` rows are the new-todo form: `valid` validates and inserts a row, `invalid` fails validation on all four fields.

| Framework | Mode | Route | Response | Req/s | p50 ms | p99 ms | CPU µs per request | Peak memory MB | p50 / p99 ms at 50 req/s | p50 / p99 ms at 200 req/s |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Inertia.Net (JIT) | SSR | `/` | page | 9699 | 1.476 | 3.819 | 160 | 64 | 0.441 / 0.606 | 0.315 / 0.63 |
| Inertia.Net (JIT) | SSR | `/` | json | 21516 | 0.696 | 1.696 | 73 | 75 | 0.362 / 0.497 | 0.264 / 0.334 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | page | 1557 | 9.881 | 20.969 | 1131 | 99 | 1.26 / 2.52 | 0.974 / 1.391 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | json | 4738 | 3.196 | 6.649 | 357 | 113 | 1.034 / 1.337 | 0.815 / 1.567 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | page | 1109 | 13.037 | 33.067 | 1651 | 120 | 1.391 / 2.52 | 1.26 / 1.836 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | json | 3943 | 3.896 | 7.488 | 442 | 113 | 1.054 / 1.663 | 0.9 / 1.26 |
| Inertia.Net (JIT) | SSR | `/dashboard` | page | 9495 | 1.26 | 7.947 | 199 | 102 | 0.606 / 1.364 | 0.477 / 1.311 |
| Inertia.Net (JIT) | SSR | `/dashboard` | json | 22497 | 0.669 | 1.567 | 81 | 119 | 0.517 / 1.141 | 0.424 / 1.235 |
| Inertia.Net (JIT) | SSR | `/todos/new` | page | 9007 | 1.63 | 3.973 | 201 | 72 | 0.416 / 0.9 | 0.315 / 0.974 |
| Inertia.Net (JIT) | SSR | `/todos/new` | json | 21700 | 0.696 | 1.663 | 71 | 82 | 0.328 / 0.416 | 0.253 / 0.303 |
| Inertia.Net (JIT) | SSR | `POST /todos` | valid | 3242 | 2.674 | 57.57 | 393 | 100 | 0.831 / 122.18 | 0.669 / 140.347 |
| Inertia.Net (JIT) | SSR | `POST /todos` | invalid | 6567 | 1.948 | 8.774 | 263 | 69 | 0.424 / 0.594 | 0.408 / 0.559 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | page | 1028 | 13.835 | 48.172 | 1932 | 68 | 1.63 / 2.57 | 1.506 / 2.422 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | json | 1185 | 12.531 | 39.518 | 1673 | 75 | 1.536 / 2.57 | 1.419 / 2.282 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | page | 973 | 13.835 | 52.143 | 2045 | 72 | 1.164 / 6.782 | 1.097 / 6.022 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | json | 1063 | 10.078 | 54.249 | 1870 | 82 | 1.187 / 6.022 | 0.955 / 6.266 |
| Inertia.Net (JIT) | SPA | `/` | page | 32976 | 0.45 | 1.285 | 36 | 45 | 0.285 / 0.369 | 0.216 / 0.264 |
| Inertia.Net (JIT) | SPA | `/` | json | 22468 | 0.669 | 1.764 | 71 | 63 | 0.341 / 0.408 | 0.258 / 0.362 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | page | 3293 | 3.973 | 19.372 | 574 | 80 | 0.9 / 1.26 | 0.753 / 0.993 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | json | 4824 | 3.133 | 6.519 | 353 | 85 | 1.054 / 1.364 | 0.815 / 1.141 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | page | 2475 | 4.941 | 35.792 | 782 | 86 | 0.936 / 1.836 | 0.815 / 1.447 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | json | 4033 | 3.819 | 7.638 | 429 | 91 | 0.955 / 1.391 | 0.865 / 1.476 |
| Inertia.Net (JIT) | SPA | `/dashboard` | page | 28766 | 0.517 | 1.391 | 56 | 81 | 0.424 / 1.141 | 0.341 / 1.119 |
| Inertia.Net (JIT) | SPA | `/dashboard` | json | 22698 | 0.669 | 1.447 | 80 | 91 | 0.497 / 1.187 | 0.408 / 1.311 |
| Inertia.Net (JIT) | SPA | `/todos/new` | page | 33484 | 0.441 | 1.26 | 34 | 44 | 0.264 / 0.348 | 0.204 / 0.258 |
| Inertia.Net (JIT) | SPA | `/todos/new` | json | 21828 | 0.682 | 1.73 | 72 | 58 | 0.334 / 0.4 | 0.253 / 0.441 |
| Inertia.Net (JIT) | SPA | `POST /todos` | valid | 3750 | 3.133 | 23.152 | 464 | 92 | 0.815 / 33.067 | 0.669 / 90.782 |
| Inertia.Net (JIT) | SPA | `POST /todos` | invalid | 8680 | 1.447 | 7.056 | 222 | 58 | 0.424 / 0.606 | 0.408 / 0.517 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | page | 1183 | 11.577 | 51.12 | 1682 | 48 | 1.476 / 2.374 | 1.364 / 2.151 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | json | 1191 | 12.531 | 39.518 | 1666 | 56 | 1.567 / 2.674 | 1.419 / 2.238 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | page | 1031 | 9.497 | 61.094 | 1934 | 52 | 0.936 / 6.649 | 0.9 / 5.564 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | json | 1253 | 12.285 | 38.743 | 1580 | 60 | 1.187 / 6.391 | 0.936 / 6.266 |
| Inertia.Net (JIT, tuned) | SSR | `/` | page | 30068 | 0.497 | 1.364 | 43 | 84 | 0.285 / 0.348 | 0.216 / 0.274 |
| Inertia.Net (JIT, tuned) | SSR | `/` | json | 22136 | 0.682 | 1.73 | 72 | 103 | 0.334 / 0.392 | 0.258 / 0.297 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | page | 15735 | 0.918 | 2.622 | 99 | 92 | 0.497 / 0.618 | 0.334 / 0.477 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | json | 12981 | 1.164 | 2.57 | 138 | 102 | 0.548 / 1.013 | 0.416 / 0.571 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | page | 13379 | 1.075 | 3.011 | 122 | 93 | 0.594 / 0.753 | 0.348 / 0.441 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | json | 12084 | 1.26 | 2.894 | 145 | 103 | 0.468 / 0.753 | 0.355 / 0.487 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | page | 51382 | 0.28 | 0.918 | 27 | 85 | 0.369 / 0.831 | 0.258 / 0.768 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | json | 36601 | 0.4 | 1.419 | 46 | 104 | 0.408 / 0.955 | 0.321 / 0.882 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | page | 30517 | 0.487 | 1.391 | 42 | 84 | 0.291 / 0.468 | 0.212 / 0.285 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | json | 22273 | 0.682 | 1.73 | 71 | 106 | 0.328 / 0.384 | 0.253 / 0.303 |
| Inertia.Net (JIT, tuned) | SPA | `/` | page | 33250 | 0.45 | 1.187 | 36 | 40 | 0.274 / 0.328 | 0.212 / 0.285 |
| Inertia.Net (JIT, tuned) | SPA | `/` | json | 21652 | 0.696 | 1.73 | 74 | 49 | 0.334 / 0.4 | 0.258 / 0.297 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | page | 18186 | 0.799 | 2.328 | 84 | 65 | 0.459 / 0.582 | 0.315 / 0.432 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | json | 13231 | 1.141 | 2.728 | 135 | 82 | 0.527 / 0.682 | 0.376 / 0.538 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | page | 17114 | 0.848 | 2.422 | 91 | 69 | 0.348 / 0.459 | 0.303 / 0.45 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | json | 12615 | 1.211 | 2.622 | 143 | 77 | 0.4 / 0.517 | 0.362 / 0.696 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | page | 57485 | 0.244 | 0.865 | 23 | 60 | 0.315 / 0.768 | 0.258 / 0.831 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | json | 36849 | 0.4 | 1.364 | 46 | 80 | 0.4 / 0.848 | 0.315 / 0.848 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | page | 33391 | 0.45 | 1.211 | 35 | 40 | 0.274 / 0.432 | 0.204 / 0.269 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | json | 21703 | 0.696 | 1.73 | 72 | 49 | 0.328 / 0.392 | 0.248 / 0.392 |
| Inertia.Net (Native AOT) | SSR | `/` | page | 10655 | 1.447 | 2.952 | 175 | 49 | 0.468 / 0.643 | 0.334 / 0.487 |
| Inertia.Net (Native AOT) | SSR | `/` | json | 19573 | 0.768 | 1.91 | 87 | 52 | 0.369 / 0.487 | 0.274 / 0.321 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | page | 2873 | 5.455 | 8.268 | 577 | 56 | 1.26 / 1.764 | 0.9 / 1.187 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | json | 5199 | 2.894 | 6.143 | 287 | 52 | 1.034 / 1.391 | 0.768 / 1.187 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | page | 1776 | 8.774 | 11.808 | 1038 | 71 | 1.63 / 2.194 | 1.285 / 1.764 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | json | 4269 | 3.599 | 7.197 | 379 | 58 | 1.034 / 1.948 | 0.848 / 1.054 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | page | 10819 | 1.26 | 11.35 | 180 | 64 | 0.582 / 1.506 | 0.497 / 1.337 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | json | 21149 | 0.71 | 1.598 | 89 | 56 | 0.507 / 1.506 | 0.424 / 1.211 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | page | 8590 | 1.8 | 3.133 | 220 | 50 | 0.45 / 0.63 | 0.348 / 0.507 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | json | 19516 | 0.768 | 1.987 | 85 | 55 | 0.355 / 0.571 | 0.269 / 0.376 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | valid | 5338 | 2.151 | 18.255 | 202 | 37 | 0.799 / 63.562 | 0.655 / 73.012 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | invalid | 9319 | 1.598 | 4.475 | 203 | 36 | 0.477 / 0.783 | 0.459 / 0.571 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | page | 839 | 17.546 | 55.334 | 2369 | 54 | 2.027 / 3.133 | 1.872 / 2.838 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | json | 887 | 16.21 | 53.186 | 2251 | 47 | 1.948 / 3.011 | 1.8 / 2.782 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | page | 867 | 13.298 | 55.334 | 2301 | 55 | 1.311 / 7.341 | 1.187 / 2.238 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | json | 969 | 13.835 | 56.441 | 2036 | 48 | 1.187 / 2.151 | 1.034 / 1.987 |
| Inertia.Net (Native AOT) | SPA | `/` | page | 29102 | 0.517 | 1.364 | 45 | 21 | 0.328 / 0.424 | 0.234 / 0.297 |
| Inertia.Net (Native AOT) | SPA | `/` | json | 19766 | 0.768 | 1.948 | 87 | 31 | 0.392 / 0.538 | 0.28 / 0.334 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | page | 6195 | 2.47 | 4.941 | 221 | 26 | 0.974 / 1.164 | 0.738 / 1.034 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | json | 5374 | 2.838 | 5.675 | 288 | 25 | 1.075 / 1.285 | 0.831 / 1.097 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | page | 4761 | 3.26 | 6.519 | 318 | 37 | 0.9 / 1.187 | 0.799 / 1.187 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | json | 4217 | 3.599 | 7.638 | 381 | 37 | 0.918 / 1.419 | 0.848 / 1.164 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | page | 27356 | 0.559 | 1.26 | 61 | 48 | 0.468 / 1.285 | 0.362 / 1.097 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | json | 21206 | 0.71 | 1.567 | 88 | 49 | 0.497 / 1.285 | 0.441 / 1.187 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | page | 29820 | 0.507 | 1.364 | 42 | 21 | 0.297 / 0.362 | 0.225 / 0.291 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | json | 19988 | 0.753 | 1.872 | 84 | 30 | 0.348 / 0.594 | 0.264 / 0.669 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | valid | 5679 | 2.108 | 16.21 | 201 | 26 | 0.799 / 15.275 | 0.63 / 12.285 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | invalid | 9531 | 1.567 | 3.973 | 203 | 25 | 0.477 / 0.606 | 0.459 / 0.571 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | page | 882 | 15.581 | 58.721 | 2256 | 30 | 1.872 / 3.133 | 1.764 / 2.674 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | json | 888 | 17.202 | 46.301 | 2239 | 24 | 1.91 / 2.894 | 1.8 / 2.674 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | page | 969 | 13.564 | 58.721 | 2010 | 27 | 1.141 / 6.143 | 0.993 / 1.91 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | json | 1080 | 14.112 | 42.775 | 1836 | 24 | 1.187 / 6.918 | 1.013 / 1.872 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | page | 26471 | 0.559 | 1.447 | 56 | 39 | 0.321 / 0.4 | 0.239 / 0.285 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | json | 19723 | 0.768 | 1.8 | 87 | 49 | 0.355 / 0.416 | 0.274 / 0.321 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | page | 14614 | 1.034 | 2.422 | 112 | 39 | 0.538 / 0.696 | 0.376 / 0.571 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | json | 11969 | 1.285 | 2.894 | 158 | 48 | 0.571 / 0.753 | 0.408 / 0.974 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | page | 12485 | 1.211 | 2.838 | 129 | 39 | 0.432 / 0.682 | 0.369 / 0.507 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | json | 11073 | 1.391 | 3.072 | 169 | 49 | 0.459 / 0.738 | 0.392 / 0.783 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | page | 46636 | 0.309 | 0.955 | 33 | 39 | 0.341 / 0.783 | 0.285 / 0.865 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | json | 33068 | 0.441 | 1.391 | 53 | 49 | 0.416 / 0.955 | 0.341 / 0.9 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | page | 26756 | 0.559 | 1.419 | 54 | 39 | 0.309 / 0.376 | 0.234 / 0.285 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | json | 19687 | 0.768 | 1.836 | 85 | 48 | 0.348 / 0.606 | 0.269 / 0.321 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | page | 29121 | 0.517 | 1.285 | 45 | 20 | 0.303 / 0.362 | 0.229 / 0.274 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | json | 19475 | 0.783 | 1.836 | 87 | 29 | 0.362 / 0.424 | 0.274 / 0.315 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | page | 16466 | 0.918 | 2.194 | 97 | 29 | 0.468 / 0.682 | 0.355 / 0.538 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | json | 11321 | 1.337 | 3.011 | 159 | 21 | 0.571 / 0.738 | 0.4 / 0.571 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | page | 15277 | 0.993 | 2.282 | 107 | 21 | 0.424 / 0.71 | 0.334 / 0.441 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | json | 10905 | 1.391 | 3.196 | 169 | 21 | 0.45 / 0.594 | 0.384 / 0.517 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | page | 51912 | 0.28 | 0.848 | 27 | 25 | 0.328 / 0.753 | 0.28 / 0.783 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | json | 35031 | 0.416 | 1.211 | 51 | 28 | 0.416 / 0.9 | 0.341 / 0.936 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | page | 29735 | 0.507 | 1.26 | 44 | 19 | 0.291 / 0.355 | 0.225 / 0.309 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | json | 19605 | 0.768 | 1.836 | 85 | 29 | 0.362 / 0.487 | 0.269 / 0.321 |
| Next.js | SSR | `/` | page | 487 | 31.783 | 55.334 | 2864 | 185 | 3.599 / 8.105 | 3.072 / 11.577 |
| Next.js | SSR | `/` | json | 2459 | 5.564 | 14.976 | 516 | 185 | 0.753 / 1.337 | 0.507 / 0.799 |
| Next.js | SSR | `/todos?perPage=25` | page | 240 | 63.562 | 92.597 | 5818 | 185 | 6.022 / 12.531 | 7.341 / 158.053 |
| Next.js | SSR | `/todos?perPage=25` | json | 1018 | 14.682 | 32.418 | 1223 | 186 | 1.663 / 3.011 | 1.26 / 3.528 |
| Next.js | SSR | `/todos?perPage=100` | page | 163 | 94.449 | 129.659 | 8967 | 193 | 6.782 / 15.581 | 1057.841 / 1735.5 |
| Next.js | SSR | `/todos?perPage=100` | json | 722 | 20.969 | 44.503 | 1719 | 195 | 2.374 / 4.301 | 1.91 / 5.14 |
| Next.js | SSR | `/dashboard` | page | 485 | 31.159 | 57.57 | 3021 | 193 | 3.599 / 8.602 | 3.391 / 15.892 |
| Next.js | SSR | `/dashboard` | json | 2946 | 4.749 | 14.976 | 456 | 199 | 0.993 / 1.91 | 0.831 / 1.536 |
| Next.js | SSR | `/todos/new` | page | 451 | 34.403 | 57.57 | 3156 | 178 | 4.217 / 9.311 | 3.325 / 14.394 |
| Next.js | SSR | `POST /api/todos` | valid | 1379 | 9.881 | 33.728 | 878 | 175 | 1.211 / 15.275 | 0.918 / 7.638 |
| Next.js | SSR | `POST /api/todos` | invalid | 1406 | 9.687 | 28.222 | 915 | 176 | 0.882 / 2.838 | 0.882 / 2.374 |
| Next.js | SSR | `/compute?n=20000` | page | 142 | 110.663 | 143.154 | 8398 | 189 | 8.949 / 15.581 | 1841.726 / 3206.49 |
| Next.js | SSR | `/compute?n=20000` | json | 195 | 75.962 | 154.954 | 5469 | 189 | 5.455 / 6.782 | 148.937 / 801.711 |
| Next.js | SSR | `/compute/parallel?n=20000` | page | 205 | 74.473 | 117.436 | 9722 | 293 | 6.143 / 11.35 | 7.791 / 108.493 |
| Next.js | SSR | `/compute/parallel?n=20000` | json | 334 | 46.301 | 82.224 | 5974 | 297 | 3.528 / 5.348 | 3.133 / 11.808 |
| Next.js | SPA (nearest) | `/` | page | 3239 | 4.387 | 10.28 | 347 | 159 | 0.606 / 0.831 | 0.432 / 0.559 |
| Next.js | SPA (nearest) | `/` | json | 2594 | 5.348 | 13.835 | 480 | 161 | 0.682 / 1.311 | 0.538 / 1.235 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | page | 2059 | 6.782 | 16.865 | 581 | 165 | 0.955 / 1.567 | 0.655 / 1.164 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | json | 1079 | 13.564 | 32.418 | 1169 | 170 | 1.696 / 3.072 | 1.164 / 2.894 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | page | 1957 | 7.056 | 17.546 | 612 | 165 | 1.187 / 2.067 | 1.054 / 1.663 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | json | 769 | 19.372 | 43.631 | 1601 | 159 | 2.238 / 4.217 | 1.987 / 4.387 |
| Next.js | SPA (nearest) | `/dashboard` | page | 3375 | 4.217 | 10.695 | 338 | 158 | 0.643 / 1.141 | 0.571 / 1.034 |
| Next.js | SPA (nearest) | `/dashboard` | json | 2995 | 4.656 | 13.298 | 454 | 168 | 1.187 / 5.14 | 0.955 / 2.674 |
| Next.js | SPA (nearest) | `/todos/new` | page | 2975 | 4.749 | 11.35 | 383 | 149 | 0.974 / 1.91 | 0.477 / 0.753 |
| Next.js | SPA (nearest) | `POST /api/todos` | valid | 1115 | 9.687 | 140.347 | 866 | 167 | 1.211 / 51.12 | 0.974 / 92.597 |
| Next.js | SPA (nearest) | `POST /api/todos` | invalid | 1514 | 9.311 | 24.087 | 858 | 167 | 0.848 / 1.536 | 0.753 / 1.337 |
| Next.js | SPA (nearest) | `/compute?n=20000` | page | 3026 | 4.749 | 11.35 | 375 | 161 | 0.724 / 2.282 | 0.517 / 1.311 |
| Next.js | SPA (nearest) | `/compute?n=20000` | json | 196 | 75.962 | 154.954 | 5371 | 149 | 5.348 / 7.638 | 134.897 / 1145.041 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | page | 2924 | 4.844 | 12.044 | 390 | 182 | 0.71 / 1.26 | 0.655 / 1.211 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | json | 336 | 45.393 | 73.012 | 5956 | 269 | 3.391 / 6.519 | 3.133 / 7.791 |
| Next.js (tuned) | SSR | `/` | page | 535 | 28.787 | 47.227 | 2622 | 180 | 3.196 / 7.341 | 2.952 / 9.311 |
| Next.js (tuned) | SSR | `/` | json | 2514 | 5.455 | 14.112 | 494 | 185 | 0.682 / 1.447 | 0.507 / 1.097 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | page | 248 | 62.315 | 102.235 | 5808 | 182 | 5.564 / 13.298 | 6.266 / 82.224 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | json | 1293 | 10.695 | 28.222 | 998 | 192 | 1.337 / 2.894 | 0.882 / 1.663 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | page | 163 | 92.597 | 143.154 | 8942 | 199 | 7.056 / 17.202 | 1289.502 / 2289.955 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | json | 1114 | 12.531 | 31.159 | 1137 | 204 | 1.187 / 2.622 | 1.013 / 1.987 |
| Next.js (tuned) | SSR | `/dashboard` | page | 454 | 34.403 | 58.721 | 3176 | 187 | 3.459 / 7.791 | 3.325 / 10.485 |
| Next.js (tuned) | SSR | `/dashboard` | json | 1790 | 8.105 | 17.202 | 689 | 188 | 0.993 / 1.696 | 0.783 / 1.663 |
| Next.js (tuned) | SSR | `/todos/new` | page | 475 | 31.783 | 57.57 | 3029 | 178 | 3.671 / 8.602 | 3.196 / 14.682 |
| Next.js (tuned) | SPA (nearest) | `/` | page | 3221 | 4.475 | 10.28 | 349 | 156 | 0.606 / 0.882 | 0.432 / 0.618 |
| Next.js (tuned) | SPA (nearest) | `/` | json | 2568 | 5.348 | 14.394 | 486 | 158 | 0.655 / 0.831 | 0.477 / 0.696 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | page | 2018 | 6.782 | 18.255 | 589 | 165 | 0.936 / 1.235 | 0.655 / 0.9 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | json | 1321 | 10.485 | 27.669 | 961 | 167 | 1.211 / 2.282 | 0.865 / 1.764 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | page | 2013 | 6.918 | 17.202 | 592 | 164 | 0.815 / 1.364 | 0.643 / 0.993 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | json | 1107 | 12.531 | 30.548 | 1146 | 172 | 1.536 / 2.952 | 1.054 / 2.194 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | page | 3458 | 4.134 | 10.485 | 331 | 161 | 0.918 / 1.447 | 0.571 / 1.054 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | json | 1755 | 8.268 | 16.865 | 728 | 167 | 1.141 / 1.696 | 0.738 / 1.235 |
| Next.js (tuned) | SPA (nearest) | `/todos/new` | page | 2979 | 4.749 | 11.808 | 378 | 149 | 0.643 / 1.187 | 0.459 / 1.187 |
| Next.js (cluster) | SSR | `/compute?n=20000` | page | 191 | 79.031 | 185.185 | 10458 | 391 | 9.311 / 14.394 | 112.876 / 216.973 |
| Next.js (cluster) | SSR | `/compute?n=20000` | json | 329 | 48.172 | 112.876 | 6088 | 372 | 5.904 / 8.268 | 6.266 / 22.698 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | page | 184 | 85.546 | 158.053 | 10888 | 439 | 8.774 / 16.21 | 958.119 / 1770.21 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | json | 309 | 31.159 | 98.265 | 6465 | 459 | 6.022 / 9.128 | 5.789 / 15.581 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | page | 4083 | 2.838 | 22.253 | 489 | 309 | 0.882 / 1.764 | 0.606 / 1.987 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | json | 346 | 43.631 | 100.23 | 5788 | 321 | 5.675 / 7.947 | 5.789 / 13.564 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | page | 4044 | 3.011 | 23.615 | 494 | 323 | 0.815 / 1.447 | 0.682 / 1.285 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | json | 309 | 51.12 | 82.224 | 6473 | 407 | 5.789 / 8.949 | 5.789 / 11.808 |
| TanStack Start | SSR | `/` | page | 2662 | 5.039 | 13.037 | 485 | 123 | 0.682 / 1.987 | 0.559 / 1.696 |
| TanStack Start | SSR | `/` | json | 7334 | 1.987 | 6.391 | 158 | 114 | 0.4 / 1.337 | 0.321 / 0.594 |
| TanStack Start | SSR | `/todos?perPage=25` | page | 915 | 16.534 | 35.792 | 1450 | 124 | 1.872 / 3.459 | 1.311 / 3.133 |
| TanStack Start | SSR | `/todos?perPage=25` | json | 2055 | 7.341 | 15.275 | 575 | 124 | 1.034 / 2.47 | 0.9 / 2.238 |
| TanStack Start | SSR | `/todos?perPage=100` | page | 529 | 29.362 | 55.334 | 2348 | 124 | 3.011 / 4.564 | 2.622 / 7.341 |
| TanStack Start | SSR | `/todos?perPage=100` | json | 1289 | 11.808 | 24.569 | 947 | 126 | 1.663 / 2.622 | 1.476 / 3.26 |
| TanStack Start | SSR | `/dashboard` | page | 3625 | 3.819 | 10.695 | 384 | 128 | 0.974 / 1.598 | 0.815 / 1.598 |
| TanStack Start | SSR | `/dashboard` | json | 10931 | 1.26 | 5.455 | 122 | 127 | 0.71 / 1.567 | 0.548 / 1.235 |
| TanStack Start | SSR | `/todos/new` | page | 2658 | 5.039 | 13.298 | 488 | 124 | 0.655 / 1.141 | 0.477 / 0.831 |
| TanStack Start | SSR | `POST /api/todos` | valid | 3120 | 3.819 | 29.949 | 257 | 103 | 0.848 / 26.594 | 0.655 / 22.253 |
| TanStack Start | SSR | `POST /api/todos` | invalid | 4548 | 3.325 | 6.782 | 230 | 110 | 0.468 / 0.993 | 0.432 / 0.538 |
| TanStack Start | SSR | `/compute?n=20000` | page | 193 | 77.481 | 158.053 | 5486 | 112 | 5.675 / 7.947 | 151.916 / 885.154 |
| TanStack Start | SSR | `/compute?n=20000` | json | 211 | 70.177 | 143.154 | 4860 | 135 | 5.243 / 7.791 | 6.782 / 82.224 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | page | 311 | 50.118 | 73.012 | 6435 | 234 | 3.459 / 4.844 | 3.011 / 6.649 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | json | 355 | 43.631 | 61.094 | 5623 | 237 | 2.952 / 4.564 | 2.894 / 4.656 |
| TanStack Start | SPA | `/` | page | 3109 | 4.387 | 10.909 | 417 | 117 | 0.594 / 0.815 | 0.441 / 0.799 |
| TanStack Start | SPA | `/` | json | 7833 | 1.872 | 6.266 | 151 | 119 | 0.4 / 1.73 | 0.315 / 0.71 |
| TanStack Start | SPA | `/todos?perPage=25` | page | 2102 | 6.391 | 17.897 | 638 | 122 | 0.993 / 1.63 | 0.63 / 1.187 |
| TanStack Start | SPA | `/todos?perPage=25` | json | 2062 | 7.341 | 14.976 | 562 | 120 | 1.187 / 1.696 | 0.815 / 1.235 |
| TanStack Start | SPA | `/todos?perPage=100` | page | 1946 | 6.782 | 20.155 | 688 | 118 | 1.141 / 1.447 | 0.993 / 1.948 |
| TanStack Start | SPA | `/todos?perPage=100` | json | 1343 | 11.35 | 24.087 | 857 | 121 | 1.63 / 2.151 | 1.447 / 1.836 |
| TanStack Start | SPA | `/dashboard` | page | 3016 | 4.475 | 11.577 | 442 | 121 | 0.724 / 1.164 | 0.559 / 1.141 |
| TanStack Start | SPA | `/dashboard` | json | 10920 | 1.26 | 5.455 | 122 | 121 | 0.643 / 1.235 | 0.571 / 1.364 |
| TanStack Start | SPA | `/todos/new` | page | 3060 | 4.387 | 11.35 | 426 | 115 | 0.606 / 1.141 | 0.432 / 0.831 |
| TanStack Start | SPA | `POST /api/todos` | valid | 3224 | 3.744 | 26.594 | 259 | 103 | 0.831 / 7.947 | 0.655 / 90.782 |
| TanStack Start | SPA | `POST /api/todos` | invalid | 4468 | 3.325 | 6.782 | 233 | 108 | 0.497 / 1.119 | 0.497 / 0.9 |
| TanStack Start | SPA | `/compute?n=20000` | page | 2930 | 4.656 | 12.285 | 435 | 122 | 0.882 / 1.337 | 0.582 / 1.663 |
| TanStack Start | SPA | `/compute?n=20000` | json | 206 | 71.581 | 148.937 | 4949 | 127 | 5.039 / 7.488 | 4.749 / 13.298 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | page | 2896 | 4.749 | 11.808 | 436 | 138 | 0.63 / 1.013 | 0.582 / 1.097 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | json | 369 | 41.937 | 57.57 | 5419 | 238 | 3.072 / 4.656 | 2.728 / 4.301 |
| TanStack Start (tuned) | SSR | `/` | page | 6182 | 2.422 | 4.941 | 164 | 94 | 0.416 / 0.477 | 0.291 / 0.348 |
| TanStack Start (tuned) | SSR | `/` | json | 6912 | 2.194 | 4.387 | 145 | 93 | 0.424 / 0.799 | 0.297 / 0.369 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | page | 3825 | 3.896 | 8.105 | 270 | 102 | 0.682 / 1.034 | 0.459 / 0.606 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | json | 4163 | 3.599 | 7.341 | 241 | 99 | 0.655 / 0.865 | 0.424 / 0.571 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | page | 2820 | 5.14 | 11.127 | 388 | 117 | 0.882 / 1.506 | 0.582 / 1.141 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | json | 3495 | 4.217 | 8.774 | 290 | 108 | 0.655 / 1.075 | 0.477 / 0.696 |
| TanStack Start (tuned) | SSR | `/dashboard` | page | 11761 | 1.26 | 2.57 | 87 | 96 | 0.468 / 0.993 | 0.384 / 0.882 |
| TanStack Start (tuned) | SSR | `/dashboard` | json | 14719 | 1.013 | 2.108 | 69 | 94 | 0.487 / 1.034 | 0.392 / 0.936 |
| TanStack Start (tuned) | SSR | `/todos/new` | page | 6187 | 2.47 | 5.039 | 164 | 95 | 0.408 / 0.497 | 0.291 / 0.355 |
| TanStack Start (tuned) | SPA | `/` | page | 6320 | 2.422 | 4.941 | 160 | 93 | 0.416 / 0.497 | 0.297 / 0.348 |
| TanStack Start (tuned) | SPA | `/` | json | 6991 | 2.151 | 4.387 | 144 | 93 | 0.424 / 0.696 | 0.297 / 0.369 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | page | 4170 | 3.599 | 7.488 | 249 | 94 | 0.559 / 1.075 | 0.416 / 0.669 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | json | 4136 | 3.671 | 7.488 | 244 | 96 | 0.582 / 0.882 | 0.416 / 0.548 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | page | 4015 | 3.744 | 7.791 | 260 | 96 | 0.753 / 0.974 | 0.487 / 0.783 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | json | 3529 | 4.217 | 8.774 | 286 | 102 | 0.768 / 0.918 | 0.507 / 0.768 |
| TanStack Start (tuned) | SPA | `/dashboard` | page | 12143 | 1.211 | 2.52 | 84 | 95 | 0.497 / 0.955 | 0.384 / 0.865 |
| TanStack Start (tuned) | SPA | `/dashboard` | json | 14363 | 1.034 | 2.151 | 70 | 94 | 0.497 / 0.974 | 0.384 / 0.848 |
| TanStack Start (tuned) | SPA | `/todos/new` | page | 6125 | 2.47 | 5.039 | 165 | 93 | 0.424 / 0.753 | 0.297 / 0.362 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | page | 342 | 39.518 | 94.449 | 5844 | 263 | 5.789 / 9.687 | 5.904 / 13.037 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | json | 391 | 35.792 | 80.612 | 5117 | 273 | 5.348 / 7.341 | 5.14 / 8.105 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | page | 316 | 50.118 | 70.177 | 6317 | 337 | 5.675 / 7.488 | 5.675 / 9.881 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | json | 356 | 45.393 | 74.473 | 5615 | 335 | 5.348 / 7.341 | 5.14 / 8.268 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | page | 3428 | 3.072 | 29.949 | 583 | 241 | 0.831 / 1.73 | 0.606 / 1.948 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | json | 384 | 38.743 | 85.546 | 5205 | 261 | 5.348 / 6.782 | 5.14 / 8.105 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | page | 3409 | 3.072 | 31.159 | 587 | 245 | 0.799 / 1.447 | 0.753 / 1.63 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | json | 363 | 43.631 | 66.13 | 5507 | 333 | 5.348 / 6.782 | 5.039 / 6.649 |
| Nuxt | SSR | `/` | page | 1274 | 10.485 | 24.087 | 1216 | 162 | 1.141 / 4.656 | 0.882 / 6.143 |
| Nuxt | SSR | `/` | json | 20078 | 0.768 | 3.26 | 54 | 155 | 0.328 / 0.548 | 0.248 / 0.45 |
| Nuxt | SSR | `/todos?perPage=25` | page | 599 | 24.569 | 49.135 | 2380 | 160 | 2.622 / 7.488 | 1.91 / 9.881 |
| Nuxt | SSR | `/todos?perPage=25` | json | 2895 | 5.455 | 9.128 | 369 | 160 | 1.013 / 1.567 | 0.768 / 1.391 |
| Nuxt | SSR | `/todos?perPage=100` | page | 406 | 37.238 | 67.452 | 3363 | 142 | 3.599 / 7.791 | 3.196 / 16.865 |
| Nuxt | SSR | `/todos?perPage=100` | json | 1687 | 8.774 | 16.865 | 632 | 143 | 1.567 / 2.728 | 1.337 / 2.067 |
| Nuxt | SSR | `/dashboard` | page | 1102 | 12.782 | 27.669 | 1328 | 142 | 1.26 / 5.455 | 1.164 / 6.782 |
| Nuxt | SSR | `/dashboard` | json | 17891 | 0.848 | 2.838 | 62 | 138 | 0.571 / 1.211 | 0.441 / 1.164 |
| Nuxt | SSR | `/todos/new` | page | 1683 | 8.949 | 23.615 | 957 | 138 | 0.9 / 1.73 | 0.71 / 3.196 |
| Nuxt | SSR | `POST /api/todos` | valid | 2513 | 4.053 | 58.721 | 319 | 137 | 0.9 / 539.529 | 8.268 / 433.923 |
| Nuxt | SSR | `POST /api/todos` | invalid | 4364 | 3.325 | 8.602 | 257 | 135 | 0.459 / 0.9 | 0.441 / 0.606 |
| Nuxt | SSR | `/compute?n=20000` | page | 173 | 89.002 | 127.117 | 6497 | 157 | 6.266 / 8.105 | 902.857 / 1481.233 |
| Nuxt | SSR | `/compute?n=20000` | json | 221 | 71.581 | 110.663 | 4590 | 157 | 5.039 / 5.789 | 4.749 / 18.993 |
| Nuxt | SSR | `/compute/parallel?n=20000` | page | 288 | 52.143 | 85.546 | 6907 | 257 | 3.896 / 9.497 | 3.528 / 15.892 |
| Nuxt | SSR | `/compute/parallel?n=20000` | json | 372 | 41.937 | 55.334 | 5372 | 258 | 2.952 / 4.387 | 2.674 / 4.053 |
| Nuxt | SPA | `/` | page | 5077 | 3.072 | 7.947 | 252 | 131 | 0.527 / 0.865 | 0.4 / 0.594 |
| Nuxt | SPA | `/` | json | 20175 | 0.768 | 3.072 | 55 | 98 | 0.315 / 0.369 | 0.221 / 0.269 |
| Nuxt | SPA | `/todos?perPage=25` | page | 3443 | 4.301 | 11.127 | 360 | 132 | 0.738 / 1.119 | 0.582 / 0.831 |
| Nuxt | SPA | `/todos?perPage=25` | json | 2875 | 5.564 | 9.128 | 374 | 134 | 1.013 / 1.391 | 0.724 / 0.955 |
| Nuxt | SPA | `/todos?perPage=100` | page | 3226 | 4.564 | 12.531 | 384 | 133 | 0.993 / 2.067 | 0.918 / 1.567 |
| Nuxt | SPA | `/todos?perPage=100` | json | 1673 | 8.774 | 17.202 | 649 | 107 | 1.536 / 1.987 | 1.311 / 2.194 |
| Nuxt | SPA | `/dashboard` | page | 6476 | 2.238 | 7.341 | 208 | 134 | 0.618 / 1.311 | 0.559 / 1.097 |
| Nuxt | SPA | `/dashboard` | json | 17866 | 0.831 | 2.894 | 63 | 99 | 0.477 / 1.097 | 0.424 / 1.187 |
| Nuxt | SPA | `/todos/new` | page | 4947 | 3.133 | 8.774 | 262 | 101 | 0.815 / 1.447 | 0.459 / 0.974 |
| Nuxt | SPA | `POST /api/todos` | valid | 2579 | 3.973 | 35.792 | 316 | 135 | 0.918 / 92.597 | 0.738 / 134.897 |
| Nuxt | SPA | `POST /api/todos` | invalid | 4389 | 3.325 | 8.602 | 260 | 133 | 0.487 / 1.311 | 0.487 / 0.848 |
| Nuxt | SPA | `/compute?n=20000` | page | 4864 | 3.196 | 8.433 | 259 | 133 | 0.582 / 0.882 | 0.4 / 0.831 |
| Nuxt | SPA | `/compute?n=20000` | json | 220 | 71.581 | 104.28 | 4580 | 132 | 4.844 / 5.675 | 4.656 / 31.783 |
| Nuxt | SPA | `/compute/parallel?n=20000` | page | 6348 | 2.374 | 6.918 | 204 | 144 | 0.527 / 0.9 | 0.507 / 1.013 |
| Nuxt | SPA | `/compute/parallel?n=20000` | json | 373 | 41.937 | 53.186 | 5356 | 244 | 2.838 / 4.475 | 2.674 / 4.053 |
| Nuxt (tuned) | SSR | `/` | page | 11651 | 1.187 | 3.819 | 94 | 131 | 0.441 / 0.955 | 0.297 / 0.477 |
| Nuxt (tuned) | SSR | `/` | json | 12049 | 1.364 | 3.528 | 92 | 101 | 0.527 / 0.724 | 0.285 / 0.348 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | page | 5999 | 2.238 | 6.391 | 180 | 135 | 0.571 / 0.936 | 0.416 / 0.548 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | json | 5745 | 2.374 | 6.266 | 182 | 133 | 0.548 / 0.993 | 0.45 / 0.955 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | page | 4119 | 3.391 | 8.602 | 262 | 132 | 0.815 / 2.238 | 0.517 / 1.075 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | json | 3309 | 4.387 | 9.881 | 314 | 109 | 0.783 / 1.054 | 0.538 / 1.211 |
| Nuxt (tuned) | SSR | `/dashboard` | page | 16714 | 0.783 | 3.325 | 70 | 132 | 0.497 / 1.034 | 0.376 / 0.936 |
| Nuxt (tuned) | SSR | `/dashboard` | json | 17952 | 0.848 | 3.196 | 66 | 105 | 0.487 / 0.955 | 0.362 / 0.918 |
| Nuxt (tuned) | SSR | `/todos/new` | page | 11180 | 1.211 | 3.744 | 97 | 132 | 0.416 / 0.71 | 0.303 / 0.538 |
| Nuxt (tuned) | SPA | `/` | page | 12429 | 1.285 | 3.819 | 90 | 130 | 0.424 / 0.669 | 0.321 / 0.538 |
| Nuxt (tuned) | SPA | `/` | json | 11928 | 1.364 | 3.896 | 93 | 100 | 0.548 / 0.696 | 0.297 / 0.376 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | page | 7056 | 1.987 | 5.675 | 153 | 130 | 0.517 / 0.799 | 0.408 / 0.507 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | json | 5796 | 2.328 | 6.266 | 181 | 131 | 0.582 / 0.831 | 0.432 / 0.643 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | page | 6980 | 2.027 | 5.675 | 155 | 131 | 0.582 / 1.013 | 0.432 / 0.783 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | json | 3368 | 4.301 | 9.881 | 308 | 111 | 0.71 / 1.536 | 0.559 / 0.936 |
| Nuxt (tuned) | SPA | `/dashboard` | page | 18884 | 0.799 | 3.072 | 63 | 130 | 0.424 / 0.918 | 0.408 / 0.974 |
| Nuxt (tuned) | SPA | `/dashboard` | json | 18093 | 0.848 | 3.133 | 65 | 103 | 0.45 / 0.848 | 0.369 / 0.955 |
| Nuxt (tuned) | SPA | `/todos/new` | page | 12929 | 1.311 | 2.328 | 76 | 92 | 0.4 / 0.548 | 0.274 / 0.369 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | page | 277 | 55.334 | 100.23 | 7229 | 315 | 6.918 / 9.687 | 12.044 / 46.301 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | json | 402 | 39.518 | 67.452 | 4975 | 315 | 5.243 / 5.675 | 5.039 / 8.433 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | page | 262 | 58.721 | 104.28 | 7622 | 383 | 6.143 / 9.881 | 6.391 / 19.76 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | json | 362 | 49.135 | 75.962 | 5520 | 384 | 5.348 / 6.782 | 5.14 / 7.056 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | page | 5703 | 2.027 | 19.76 | 350 | 242 | 0.71 / 1.63 | 0.527 / 1.097 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | json | 428 | 37.238 | 58.721 | 4668 | 251 | 5.243 / 5.564 | 4.941 / 9.687 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | page | 6363 | 1.73 | 19.76 | 315 | 244 | 0.669 / 1.447 | 0.594 / 1.141 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | json | 377 | 41.114 | 55.334 | 5311 | 317 | 5.14 / 6.391 | 4.941 / 6.918 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | page | 528 | 23.615 | 66.13 | 3778 | 180 | 3.196 / 4.134 | 2.952 / 3.744 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | json | 1041 | 14.682 | 50.118 | 1902 | 163 | 1.836 / 2.374 | 1.63 / 2.027 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | page | 213 | 82.224 | 102.235 | 9390 | 182 | 7.197 / 9.881 | 6.782 / 9.881 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | json | 322 | 41.114 | 79.031 | 6222 | 182 | 5.039 / 6.519 | 4.217 / 6.266 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | page | 111 | 129.659 | 177.994 | 18022 | 194 | 12.285 / 18.62 | 2578.862 / 4579.658 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | json | 157 | 100.23 | 151.916 | 12746 | 184 | 8.949 / 10.695 | 1341.598 / 2335.754 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | page | 538 | 20.155 | 67.452 | 3703 | 184 | 3.133 / 4.301 | 2.894 / 3.528 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | json | 1065 | 15.275 | 26.073 | 1828 | 167 | 1.91 / 2.52 | 1.63 / 2.151 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | page | 491 | 23.615 | 73.012 | 4057 | 211 | 3.744 / 5.14 | 2.952 / 5.348 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | json | 1090 | 14.976 | 26.073 | 1815 | 178 | 1.836 / 2.674 | 1.598 / 2.067 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | valid | 513 | 17.546 | 269.779 | 2913 | 157 | 2.782 / 63.562 | 2.52 / 137.595 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | invalid | 481 | 25.06 | 70.177 | 4138 | 154 | 3.072 / 4.053 | 2.894 / 3.819 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | page | 61 | 269.779 | 309.892 | 33013 | 178 | 20.558 / 24.087 | 4147.937 / 7513.414 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | json | 66 | 221.313 | 280.678 | 30406 | 167 | 18.255 / 20.155 | 4066.605 / 7221.659 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | page | 74 | 208.548 | 264.489 | 27238 | 170 | 17.546 / 18.993 | 3756.915 / 6805.131 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | json | 80 | 196.52 | 249.234 | 24885 | 156 | 16.21 / 17.897 | 3611.029 / 6412.627 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | page | 791 | 14.682 | 59.896 | 2514 | 91 | 2.194 / 2.57 | 1.948 / 2.422 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | json | 1063 | 15.275 | 26.073 | 1861 | 90 | 1.872 / 2.52 | 1.63 / 2.067 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | page | 280 | 70.177 | 90.782 | 7137 | 112 | 5.564 / 7.056 | 4.656 / 7.488 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | json | 319 | 57.57 | 77.481 | 6272 | 93 | 5.243 / 6.519 | 4.301 / 6.918 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | page | 140 | 106.365 | 164.439 | 14287 | 113 | 9.497 / 12.782 | 1635.4 / 2847.272 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | json | 156 | 100.23 | 154.954 | 12853 | 92 | 8.949 / 12.531 | 1289.502 / 2335.754 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | page | 899 | 17.202 | 54.249 | 2176 | 93 | 2.374 / 2.894 | 1.948 / 2.47 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | json | 1081 | 14.976 | 25.562 | 1803 | 92 | 2.151 / 2.674 | 1.663 / 2.194 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | page | 867 | 16.865 | 57.57 | 2292 | 95 | 2.151 / 2.952 | 1.948 / 2.838 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | json | 1082 | 14.976 | 26.073 | 1829 | 91 | 1.8 / 2.57 | 1.598 / 2.238 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | valid | 577 | 16.534 | 158.053 | 2898 | 99 | 3.26 / 127.117 | 2.622 / 177.994 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | invalid | 542 | 24.569 | 67.452 | 3682 | 103 | 3.072 / 4.475 | 2.894 / 3.744 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | page | 65 | 225.739 | 280.678 | 30911 | 106 | 18.993 / 20.558 | 4066.605 / 7221.659 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | json | 67 | 216.973 | 275.175 | 29918 | 90 | 18.255 / 20.558 | 3986.868 / 7221.659 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | page | 78 | 200.45 | 254.219 | 25607 | 104 | 16.865 / 17.546 | 3683.25 / 6540.879 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | json | 80 | 200.45 | 249.234 | 25163 | 94 | 16.534 / 17.546 | 3611.029 / 6540.879 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | page | 1089 | 14.394 | 28.787 | 1823 | 149 | 2.238 / 2.894 | 1.63 / 2.027 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | json | 1081 | 14.976 | 25.562 | 1831 | 144 | 2.328 / 2.838 | 1.73 / 2.108 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | page | 646 | 20.155 | 62.315 | 3088 | 158 | 2.782 / 3.671 | 2.282 / 3.459 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | json | 616 | 18.62 | 63.562 | 3232 | 148 | 2.952 / 3.896 | 2.328 / 3.133 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | page | 589 | 19.372 | 66.13 | 3384 | 162 | 2.674 / 3.671 | 2.328 / 3.072 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | json | 567 | 20.155 | 63.562 | 3525 | 153 | 2.952 / 3.819 | 2.47 / 3.744 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | page | 1215 | 12.285 | 50.118 | 1631 | 154 | 1.663 / 2.374 | 1.447 / 1.91 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | json | 1214 | 13.298 | 24.087 | 1631 | 147 | 1.63 / 2.194 | 1.476 / 1.948 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | page | 1124 | 14.394 | 26.073 | 1762 | 148 | 1.764 / 2.52 | 1.598 / 2.282 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | json | 1082 | 14.394 | 41.937 | 1832 | 145 | 1.91 / 2.674 | 1.598 / 2.151 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | page | 1117 | 14.394 | 25.562 | 1769 | 94 | 2.194 / 2.674 | 1.567 / 2.108 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | json | 1091 | 14.682 | 26.073 | 1815 | 92 | 1.948 / 2.782 | 1.567 / 1.872 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | page | 650 | 19.372 | 61.094 | 3063 | 97 | 2.838 / 3.973 | 2.194 / 3.133 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | json | 626 | 18.993 | 63.562 | 3183 | 92 | 3.011 / 3.896 | 2.374 / 3.599 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | page | 598 | 19.76 | 63.562 | 3333 | 96 | 3.459 / 4.475 | 2.838 / 3.819 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | json | 548 | 20.969 | 64.833 | 3640 | 93 | 3.599 / 4.656 | 3.133 / 5.039 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | page | 1250 | 12.782 | 24.569 | 1584 | 100 | 1.567 / 1.948 | 1.447 / 1.872 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | json | 1204 | 13.564 | 23.615 | 1638 | 93 | 1.663 / 2.108 | 1.506 / 1.91 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | page | 1136 | 14.112 | 26.073 | 1743 | 97 | 1.836 / 2.328 | 1.506 / 1.836 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | json | 1103 | 14.682 | 25.562 | 1794 | 90 | 1.872 / 2.374 | 1.567 / 1.948 |

## Multi-core scaling

| Framework | Route | CPUs | Req/s (16 connections) | p50 ms (1 connection) |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | `/compute?n=20000` | 1 | 611 | 1.598 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 1 | 777 | 0.865 |
| Inertia.Net (JIT) | `/compute?n=20000` | 2 | 1237 | 1.364 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 2 | 1157 | 0.815 |
| Inertia.Net (JIT) | `/compute?n=20000` | 4 | 2055 | 1.337 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 4 | 2023 | 0.655 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 1 | 597 | 1.73 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 1 | 602 | 1.075 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 2 | 944 | 1.73 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 2 | 855 | 0.955 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 4 | 1537 | 1.764 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 4 | 1508 | 0.831 |
| Next.js | `/compute?n=20000` | 1 | 186 | 4.941 |
| Next.js | `/compute/parallel?n=20000` | 1 | 165 | 5.564 |
| Next.js | `/compute?n=20000` | 2 | 193 | 5.039 |
| Next.js | `/compute/parallel?n=20000` | 2 | 295 | 3.072 |
| Next.js | `/compute?n=20000` | 4 | 194 | 5.039 |
| Next.js | `/compute/parallel?n=20000` | 4 | 393 | 2.894 |
| Next.js (cluster) | `/compute?n=20000` | 1 | 178 | 5.243 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 1 | 167 | 5.564 |
| Next.js (cluster) | `/compute?n=20000` | 2 | 339 | 5.039 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 2 | 260 | 5.564 |
| Next.js (cluster) | `/compute?n=20000` | 4 | 440 | 5.039 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 4 | 382 | 5.675 |
| TanStack Start | `/compute?n=20000` | 1 | 205 | 4.656 |
| TanStack Start | `/compute/parallel?n=20000` | 1 | 181 | 5.243 |
| TanStack Start | `/compute?n=20000` | 2 | 213 | 4.564 |
| TanStack Start | `/compute/parallel?n=20000` | 2 | 322 | 2.952 |
| TanStack Start | `/compute?n=20000` | 4 | 210 | 4.656 |
| TanStack Start | `/compute/parallel?n=20000` | 4 | 431 | 2.47 |
| TanStack Start (cluster) | `/compute?n=20000` | 1 | 205 | 4.749 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 1 | 181 | 5.243 |
| TanStack Start (cluster) | `/compute?n=20000` | 2 | 403 | 4.656 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 2 | 294 | 5.243 |
| TanStack Start (cluster) | `/compute?n=20000` | 4 | 522 | 4.749 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 4 | 458 | 5.243 |
| Nuxt | `/compute?n=20000` | 1 | 220 | 4.564 |
| Nuxt | `/compute/parallel?n=20000` | 1 | 188 | 5.14 |
| Nuxt | `/compute?n=20000` | 2 | 222 | 4.475 |
| Nuxt | `/compute/parallel?n=20000` | 2 | 339 | 2.838 |
| Nuxt | `/compute?n=20000` | 4 | 224 | 4.475 |
| Nuxt | `/compute/parallel?n=20000` | 4 | 435 | 2.47 |
| Nuxt (cluster) | `/compute?n=20000` | 1 | 218 | 4.564 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 1 | 187 | 5.14 |
| Nuxt (cluster) | `/compute?n=20000` | 2 | 421 | 4.564 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 2 | 313 | 5.14 |
| Nuxt (cluster) | `/compute?n=20000` | 4 | 535 | 4.475 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 4 | 471 | 5.14 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 1 | 51 | 18.62 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 1 | 51 | 18.62 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 2 | 67 | 18.62 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 2 | 67 | 18.255 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 4 | 129 | 18.62 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 4 | 125 | 18.993 |
