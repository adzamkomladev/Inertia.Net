Each app in Docker with --cpus 2 --memory 2g; 16 keep-alive connections, 5 s warmup, 10 s measured.

Split run: each part ran on its own GitHub runner, so numbers from different parts come from different machines.
- Part 1 (--routes home): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 2 (--routes todos25): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 3 (--routes todos100): 4 CPUs, INTEL(R) XEON(R) PLATINUM 8573C
- Part 4 (--routes dashboard): 4 CPUs, AMD EPYC 9V45 96-Core Processor
- Part 5 (--routes new): 4 CPUs, Intel(R) Xeon(R) 6975P-C
- Part 6 (--routes create): 4 CPUs, AMD EPYC 9V45 96-Core Processor
- Part 7 (--routes invalid): 4 CPUs, AMD EPYC 9V45 96-Core Processor
- Part 8 (--routes compute): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 9 (--routes parallel): 4 CPUs, AMD EPYC 9V45 96-Core Processor

"overloaded": at least one request failed or (SSR) was not server-rendered.

## Apps

| Framework | Mode | Image MB | Cold start ms | Memory at rest MB |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | SSR | 136 | 871 | 41 |
| Inertia.Net (JIT) | SPA | 111 | 708 | 30 |
| Inertia.Net (JIT, tuned) | SSR | 136 | 695 | 73 |
| Inertia.Net (JIT, tuned) | SPA | 111 | 589 | 25 |
| Inertia.Net (Native AOT) | SSR | 94 | 331 | 28 |
| Inertia.Net (Native AOT) | SPA | 70 | 267 | 18 |
| Inertia.Net (Native AOT, tuned) | SSR | 94 | 336 | 38 |
| Inertia.Net (Native AOT, tuned) | SPA | 70 | 267 | 17 |
| Next.js | SSR | 63 | 1154 | 85 |
| Next.js | SPA (nearest) | 63 | 1039 | 74 |
| Next.js (tuned) | SSR | 63 | 1198 | 85 |
| Next.js (tuned) | SPA (nearest) | 63 | 1029 | 74 |
| Next.js (cluster) | SSR | 63 | 1593 | 166 |
| Next.js (cluster) | SPA (nearest) | 63 | 1452 | 151 |
| TanStack Start | SSR | 60 | 445 | 29 |
| TanStack Start | SPA | 60 | 438 | 28 |
| TanStack Start (tuned) | SSR | 60 | 454 | 29 |
| TanStack Start (tuned) | SPA | 60 | 458 | 28 |
| TanStack Start (cluster) | SSR | 60 | 528 | 78 |
| TanStack Start (cluster) | SPA | 60 | 529 | 72 |
| Nuxt | SSR | 61 | 1055 | 136 |
| Nuxt | SPA | 61 | 497 | 138 |
| Nuxt (tuned) | SSR | 61 | 1071 | 136 |
| Nuxt (tuned) | SPA | 61 | 494 | 134 |
| Nuxt (cluster) | SSR | 61 | 1239 | 284 |
| Nuxt (cluster) | SPA | 61 | 575 | 182 |
| Laravel (Octane, FrankenPHP) | SSR | 103 | 1423 | 155 |
| Laravel (Octane, FrankenPHP) | SPA | 81 | 1283 | 101 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | 103 | 1422 | 154 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | 81 | 1208 | 99 |

## Routes

`page` is a first visit (HTML); `json` is the data a client-side navigation fetches (an Inertia visit, or the app's /api route).
`POST` rows are the new-todo form: `valid` validates and inserts a row, `invalid` fails validation on all four fields.

| Framework | Mode | Route | Response | Req/s | p50 ms | p99 ms | CPU µs per request | Peak memory MB | p50 / p99 ms at 50 req/s | p50 / p99 ms at 200 req/s |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Inertia.Net (JIT) | SSR | `/` | page | 5330 | 2.894 | 5.675 | 263 | 67 | 0.468 / 0.71 | 0.424 / 0.594 |
| Inertia.Net (JIT) | SSR | `/` | json | 14522 | 1.054 | 2.374 | 114 | 77 | 0.392 / 0.594 | 0.369 / 0.487 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | page | 1617 | 9.311 | 21.389 | 1087 | 98 | 0.974 / 1.476 | 0.9 / 1.164 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | json | 4770 | 3.196 | 6.519 | 353 | 106 | 0.848 / 1.26 | 0.753 / 0.955 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | page | 1203 | 11.35 | 36.508 | 1544 | 119 | 1.73 / 2.622 | 1.26 / 1.836 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | json | 5067 | 2.952 | 6.266 | 351 | 123 | 1.364 / 2.238 | 1.034 / 1.764 |
| Inertia.Net (JIT) | SSR | `/dashboard` | page | 10440 | 1.337 | 4.564 | 166 | 103 | 0.341 / 0.527 | 0.309 / 0.487 |
| Inertia.Net (JIT) | SSR | `/dashboard` | json | 20282 | 0.738 | 1.73 | 73 | 119 | 0.269 / 0.571 | 0.244 / 0.341 |
| Inertia.Net (JIT) | SSR | `/todos/new` | page | 13377 | 1.013 | 4.053 | 135 | 68 | 0.468 / 0.974 | 0.392 / 0.993 |
| Inertia.Net (JIT) | SSR | `/todos/new` | json | 37145 | 0.4 | 1.054 | 45 | 81 | 0.369 / 0.9 | 0.321 / 0.831 |
| Inertia.Net (JIT) | SSR | `POST /todos` | valid | 5831 | 2.067 | 11.577 | 301 | 97 | 0.594 / 1.419 | 0.538 / 1.567 |
| Inertia.Net (JIT) | SSR | `POST /todos` | invalid | 13691 | 0.865 | 5.348 | 115 | 71 | 0.63 / 0.936 | 0.334 / 0.594 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | page | 829 | 17.546 | 50.118 | 2396 | 68 | 1.987 / 3.26 | 1.836 / 3.196 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | json | 1008 | 14.976 | 41.937 | 1957 | 75 | 1.872 / 3.011 | 1.764 / 2.782 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | page | 1309 | 8.105 | 49.135 | 1519 | 74 | 0.738 / 1.476 | 0.724 / 1.337 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | json | 1507 | 9.311 | 40.308 | 1318 | 80 | 0.655 / 1.311 | 0.63 / 1.663 |
| Inertia.Net (JIT) | SPA | `/` | page | 22313 | 0.669 | 1.8 | 55 | 44 | 0.334 / 0.45 | 0.297 / 0.497 |
| Inertia.Net (JIT) | SPA | `/` | json | 14427 | 1.054 | 2.47 | 113 | 58 | 0.384 / 0.538 | 0.369 / 0.487 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | page | 3076 | 4.217 | 26.594 | 626 | 76 | 0.783 / 1.054 | 0.696 / 0.918 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | json | 4782 | 3.196 | 6.391 | 352 | 94 | 0.865 / 1.285 | 0.753 / 0.955 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | page | 3260 | 3.744 | 26.073 | 578 | 76 | 1.26 / 2.027 | 0.936 / 1.63 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | json | 5119 | 2.952 | 6.143 | 348 | 97 | 1.337 / 2.374 | 0.955 / 1.187 |
| Inertia.Net (JIT) | SPA | `/dashboard` | page | 24623 | 0.606 | 1.419 | 56 | 80 | 0.239 / 0.63 | 0.216 / 0.309 |
| Inertia.Net (JIT) | SPA | `/dashboard` | json | 21026 | 0.71 | 1.598 | 73 | 82 | 0.274 / 0.384 | 0.244 / 0.9 |
| Inertia.Net (JIT) | SPA | `/todos/new` | page | 57649 | 0.248 | 0.848 | 22 | 45 | 0.285 / 0.955 | 0.253 / 0.783 |
| Inertia.Net (JIT) | SPA | `/todos/new` | json | 35852 | 0.408 | 1.141 | 45 | 59 | 0.369 / 0.848 | 0.321 / 0.918 |
| Inertia.Net (JIT) | SPA | `POST /todos` | valid | 5816 | 2.108 | 13.564 | 304 | 86 | 0.848 / 1.8 | 0.538 / 2.151 |
| Inertia.Net (JIT) | SPA | `POST /todos` | invalid | 16405 | 0.753 | 3.391 | 106 | 61 | 0.618 / 0.799 | 0.328 / 0.696 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | page | 958 | 14.112 | 56.441 | 2057 | 48 | 1.8 / 2.782 | 1.696 / 2.728 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | json | 1010 | 14.976 | 41.937 | 1958 | 57 | 1.836 / 2.952 | 1.764 / 2.894 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | page | 1535 | 7.341 | 48.172 | 1293 | 56 | 0.643 / 1.26 | 0.618 / 1.097 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | json | 1539 | 10.078 | 33.728 | 1289 | 60 | 0.682 / 1.567 | 0.594 / 1.164 |
| Inertia.Net (JIT, tuned) | SSR | `/` | page | 19466 | 0.768 | 2.067 | 68 | 92 | 0.341 / 0.497 | 0.309 / 0.4 |
| Inertia.Net (JIT, tuned) | SSR | `/` | json | 14930 | 1.013 | 2.374 | 114 | 103 | 0.4 / 0.594 | 0.376 / 0.655 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | page | 15885 | 0.918 | 2.52 | 98 | 90 | 0.355 / 0.487 | 0.309 / 0.468 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | json | 12801 | 1.187 | 2.674 | 140 | 97 | 0.4 / 0.559 | 0.355 / 0.468 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | page | 21378 | 0.655 | 2.027 | 76 | 90 | 0.538 / 0.696 | 0.348 / 0.507 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | json | 23276 | 0.63 | 1.73 | 79 | 105 | 0.582 / 0.799 | 0.355 / 0.538 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | page | 37780 | 0.376 | 1.536 | 30 | 84 | 0.161 / 0.225 | 0.146 / 0.212 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | json | 32537 | 0.459 | 1.285 | 45 | 105 | 0.177 / 0.315 | 0.146 / 0.212 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | page | 53121 | 0.269 | 0.882 | 26 | 84 | 0.315 / 0.768 | 0.258 / 0.682 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | json | 37090 | 0.392 | 1.337 | 45 | 108 | 0.362 / 0.799 | 0.315 / 0.815 |
| Inertia.Net (JIT, tuned) | SPA | `/` | page | 21613 | 0.696 | 1.8 | 62 | 40 | 0.321 / 0.477 | 0.303 / 0.369 |
| Inertia.Net (JIT, tuned) | SPA | `/` | json | 13920 | 1.075 | 2.57 | 115 | 55 | 0.4 / 0.768 | 0.376 / 0.459 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | page | 17559 | 0.831 | 2.422 | 83 | 66 | 0.328 / 0.497 | 0.297 / 0.384 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | json | 13112 | 1.164 | 2.728 | 137 | 87 | 0.392 / 0.582 | 0.355 / 0.477 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | page | 31324 | 0.45 | 1.696 | 49 | 67 | 0.487 / 0.724 | 0.315 / 0.45 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | json | 21400 | 0.669 | 1.872 | 80 | 80 | 0.582 / 0.768 | 0.369 / 0.527 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | page | 43684 | 0.334 | 1.075 | 26 | 61 | 0.14 / 0.229 | 0.158 / 0.208 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | json | 33437 | 0.45 | 1.26 | 43 | 84 | 0.177 / 1.26 | 0.146 / 0.212 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | page | 58704 | 0.244 | 0.799 | 22 | 40 | 0.297 / 0.724 | 0.248 / 0.682 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | json | 36904 | 0.4 | 1.075 | 45 | 48 | 0.362 / 0.753 | 0.315 / 0.831 |
| Inertia.Net (Native AOT) | SSR | `/` | page | 6793 | 2.282 | 4.053 | 271 | 48 | 0.507 / 0.815 | 0.459 / 0.63 |
| Inertia.Net (Native AOT) | SSR | `/` | json | 13189 | 1.164 | 2.622 | 134 | 51 | 0.497 / 0.753 | 0.392 / 0.487 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | page | 2910 | 5.348 | 8.433 | 572 | 59 | 0.955 / 1.311 | 0.865 / 1.164 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | json | 5356 | 2.838 | 5.789 | 287 | 49 | 0.783 / 1.075 | 0.696 / 0.831 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | page | 2037 | 7.638 | 10.695 | 940 | 69 | 1.63 / 2.067 | 1.187 / 2.027 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | json | 5840 | 2.57 | 5.455 | 279 | 56 | 1.164 / 1.391 | 0.848 / 1.391 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | page | 11687 | 1.285 | 2.952 | 166 | 67 | 0.369 / 0.724 | 0.328 / 0.848 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | json | 19901 | 0.753 | 1.663 | 81 | 69 | 0.303 / 0.918 | 0.258 / 0.936 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | page | 14070 | 0.993 | 4.564 | 139 | 51 | 0.548 / 0.993 | 0.424 / 1.054 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | json | 35375 | 0.416 | 1.235 | 50 | 55 | 0.376 / 0.799 | 0.334 / 0.865 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | valid | 9371 | 1.598 | 3.391 | 138 | 37 | 0.738 / 2.027 | 0.548 / 7.056 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | invalid | 18249 | 0.768 | 2.52 | 88 | 37 | 0.724 / 0.9 | 0.384 / 0.63 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | page | 662 | 21.817 | 61.094 | 3000 | 52 | 2.57 / 8.433 | 2.328 / 3.599 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | json | 705 | 21.389 | 52.143 | 2794 | 41 | 2.374 / 3.671 | 2.238 / 3.459 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | page | 1069 | 11.127 | 51.12 | 1860 | 53 | 0.918 / 1.91 | 0.865 / 1.476 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | json | 1124 | 13.564 | 43.631 | 1760 | 49 | 0.9 / 1.91 | 0.724 / 1.447 |
| Inertia.Net (Native AOT) | SPA | `/` | page | 19163 | 0.783 | 1.948 | 74 | 21 | 0.341 / 0.45 | 0.341 / 0.9 |
| Inertia.Net (Native AOT) | SPA | `/` | json | 13326 | 1.141 | 2.57 | 133 | 30 | 0.424 / 0.538 | 0.408 / 0.497 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | page | 6160 | 2.52 | 4.941 | 223 | 26 | 0.724 / 0.936 | 0.643 / 0.831 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | json | 5387 | 2.838 | 5.675 | 289 | 26 | 0.783 / 1.013 | 0.696 / 0.848 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | page | 6470 | 2.328 | 5.039 | 234 | 27 | 1.054 / 1.476 | 0.753 / 0.936 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | json | 5890 | 2.57 | 5.243 | 277 | 37 | 1.187 / 1.476 | 0.815 / 1.211 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | page | 23952 | 0.63 | 1.391 | 61 | 48 | 0.264 / 0.459 | 0.234 / 0.369 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | json | 19592 | 0.768 | 1.663 | 83 | 32 | 0.303 / 0.424 | 0.258 / 1.187 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | page | 53422 | 0.274 | 0.831 | 26 | 30 | 0.309 / 0.682 | 0.28 / 0.831 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | json | 34799 | 0.424 | 1.211 | 50 | 29 | 0.384 / 0.865 | 0.341 / 0.882 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | valid | 9295 | 1.63 | 3.391 | 138 | 26 | 0.799 / 2.838 | 0.559 / 13.835 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | invalid | 18760 | 0.768 | 2.238 | 89 | 30 | 0.696 / 0.865 | 0.348 / 0.582 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | page | 723 | 20.558 | 59.896 | 2749 | 25 | 2.328 / 3.896 | 2.194 / 3.459 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | json | 722 | 20.558 | 53.186 | 2755 | 24 | 2.374 / 3.599 | 2.238 / 3.391 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | page | 1114 | 9.128 | 56.441 | 1791 | 35 | 0.71 / 1.506 | 0.783 / 1.364 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | json | 1098 | 9.311 | 55.334 | 1812 | 27 | 0.738 / 1.536 | 0.724 / 1.419 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | page | 16744 | 0.9 | 2.151 | 92 | 39 | 0.376 / 0.559 | 0.334 / 0.682 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | json | 12947 | 1.187 | 2.622 | 138 | 48 | 0.416 / 0.594 | 0.408 / 0.487 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | page | 14346 | 1.054 | 2.422 | 113 | 39 | 0.384 / 0.477 | 0.334 / 0.441 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | json | 11446 | 1.337 | 3.011 | 160 | 48 | 0.424 / 0.538 | 0.376 / 0.497 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | page | 21915 | 0.655 | 1.872 | 75 | 40 | 0.606 / 0.783 | 0.392 / 0.582 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | json | 21978 | 0.669 | 2.151 | 85 | 49 | 0.571 / 0.738 | 0.369 / 0.594 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | page | 36713 | 0.392 | 1.419 | 34 | 38 | 0.164 / 0.269 | 0.137 / 0.204 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | json | 30917 | 0.477 | 1.337 | 49 | 48 | 0.204 / 0.303 | 0.171 / 0.239 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | page | 48057 | 0.309 | 0.9 | 31 | 39 | 0.334 / 0.724 | 0.28 / 0.753 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | json | 35202 | 0.416 | 1.337 | 50 | 48 | 0.384 / 0.831 | 0.334 / 0.848 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | page | 18469 | 0.815 | 2.027 | 75 | 20 | 0.362 / 0.517 | 0.341 / 0.424 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | json | 12987 | 1.187 | 2.57 | 136 | 29 | 0.424 / 0.582 | 0.4 / 0.655 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | page | 16377 | 0.918 | 2.194 | 97 | 21 | 0.362 / 0.497 | 0.315 / 0.696 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | json | 11840 | 1.285 | 2.894 | 159 | 30 | 0.408 / 0.548 | 0.369 / 0.487 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | page | 31402 | 0.459 | 1.391 | 50 | 29 | 0.517 / 0.9 | 0.334 / 0.507 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | json | 22152 | 0.669 | 1.91 | 84 | 30 | 0.594 / 0.9 | 0.384 / 0.559 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | page | 41025 | 0.348 | 1.337 | 29 | 21 | 0.158 / 0.477 | 0.134 / 0.225 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | json | 32073 | 0.459 | 1.285 | 48 | 30 | 0.204 / 0.416 | 0.174 / 0.229 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | page | 54238 | 0.269 | 0.831 | 26 | 19 | 0.328 / 0.783 | 0.285 / 0.799 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | json | 35675 | 0.408 | 1.26 | 49 | 28 | 0.369 / 0.815 | 0.334 / 0.831 |
| Next.js | SSR | `/` | page | 390 | 39.518 | 62.315 | 3520 | 180 | 3.744 / 8.774 | 3.459 / 10.485 |
| Next.js | SSR | `/` | json | 1794 | 7.638 | 19.372 | 697 | 181 | 0.753 / 1.119 | 0.669 / 1.034 |
| Next.js | SSR | `/todos?perPage=25` | page | 266 | 57.57 | 85.546 | 5393 | 185 | 4.749 / 10.485 | 4.475 / 79.031 |
| Next.js | SSR | `/todos?perPage=25` | json | 1048 | 14.394 | 28.222 | 1163 | 190 | 1.235 / 3.528 | 1.119 / 2.57 |
| Next.js | SSR | `/todos?perPage=100` | page | 164 | 92.597 | 146.017 | 8907 | 192 | 7.488 / 16.865 | 1122.589 / 1841.726 |
| Next.js | SSR | `/todos?perPage=100` | json | 750 | 20.155 | 42.775 | 1633 | 194 | 2.282 / 4.475 | 1.63 / 3.528 |
| Next.js | SSR | `/dashboard` | page | 664 | 22.698 | 45.393 | 2320 | 203 | 2.838 / 7.791 | 2.728 / 15.275 |
| Next.js | SSR | `/dashboard` | json | 4280 | 3.133 | 10.909 | 326 | 198 | 0.594 / 4.564 | 0.582 / 2.52 |
| Next.js | SSR | `/todos/new` | page | 497 | 31.159 | 50.118 | 2839 | 180 | 3.459 / 7.947 | 3.196 / 10.078 |
| Next.js | SSR | `POST /api/todos` | valid | 2012 | 6.782 | 18.993 | 639 | 172 | 1.447 / 4.301 | 0.936 / 3.459 |
| Next.js | SSR | `POST /api/todos` | invalid | 1746 | 7.638 | 23.152 | 774 | 175 | 1.567 / 2.374 | 0.682 / 1.506 |
| Next.js | SSR | `/compute?n=20000` | page | 107 | 143.154 | 196.52 | 11323 | 212 | 10.28 / 16.865 | 2736.709 / 4764.676 |
| Next.js | SSR | `/compute?n=20000` | json | 158 | 92.597 | 192.666 | 6700 | 180 | 6.918 / 9.687 | 1100.578 / 5473.115 |
| Next.js | SSR | `/compute/parallel?n=20000` | page | 261 | 58.721 | 102.235 | 7646 | 291 | 4.844 / 11.127 | 4.941 / 18.993 |
| Next.js | SSR | `/compute/parallel?n=20000` | json | 397 | 39.518 | 66.13 | 5025 | 297 | 2.374 / 3.325 | 2.374 / 5.564 |
| Next.js | SPA (nearest) | `/` | page | 2316 | 6.022 | 14.682 | 511 | 160 | 0.669 / 1.311 | 0.594 / 1.034 |
| Next.js | SPA (nearest) | `/` | json | 1854 | 7.341 | 19.372 | 680 | 154 | 0.738 / 1.872 | 0.753 / 1.948 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | page | 2092 | 6.649 | 16.21 | 570 | 163 | 0.71 / 1.097 | 0.606 / 0.936 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | json | 1120 | 13.037 | 28.787 | 1129 | 165 | 1.187 / 2.328 | 1.054 / 2.622 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | page | 2006 | 6.918 | 17.202 | 591 | 162 | 1.141 / 1.8 | 0.783 / 1.364 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | json | 866 | 17.202 | 38.743 | 1428 | 164 | 2.108 / 3.896 | 1.567 / 3.391 |
| Next.js | SPA (nearest) | `/dashboard` | page | 4604 | 3.072 | 7.947 | 248 | 154 | 0.369 / 1.337 | 0.341 / 0.783 |
| Next.js | SPA (nearest) | `/dashboard` | json | 4222 | 3.26 | 10.28 | 324 | 166 | 0.618 / 2.422 | 0.582 / 1.764 |
| Next.js | SPA (nearest) | `/todos/new` | page | 3335 | 4.301 | 10.695 | 341 | 149 | 0.669 / 1.141 | 0.582 / 0.974 |
| Next.js | SPA (nearest) | `POST /api/todos` | valid | 1817 | 7.056 | 28.787 | 688 | 167 | 1.764 / 9.311 | 0.848 / 12.782 |
| Next.js | SPA (nearest) | `POST /api/todos` | invalid | 1890 | 7.056 | 20.969 | 712 | 165 | 1.476 / 1.8 | 0.606 / 1.285 |
| Next.js | SPA (nearest) | `/compute?n=20000` | page | 2038 | 6.782 | 17.546 | 584 | 164 | 1.075 / 1.598 | 0.682 / 1.119 |
| Next.js | SPA (nearest) | `/compute?n=20000` | json | 154 | 96.338 | 196.52 | 6845 | 158 | 7.056 / 10.28 | 1145.041 / 5582.577 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | page | 4469 | 3.196 | 8.105 | 254 | 178 | 0.369 / 0.974 | 0.321 / 0.571 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | json | 406 | 38.743 | 56.441 | 4926 | 269 | 2.328 / 5.039 | 2.282 / 3.973 |
| Next.js (tuned) | SSR | `/` | page | 373 | 41.937 | 64.833 | 3623 | 177 | 4.053 / 9.128 | 3.599 / 13.564 |
| Next.js (tuned) | SSR | `/` | json | 1753 | 7.791 | 20.558 | 716 | 186 | 0.799 / 1.948 | 0.682 / 0.974 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | page | 252 | 59.896 | 94.449 | 5727 | 187 | 4.749 / 11.35 | 4.656 / 62.315 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | json | 1319 | 10.485 | 26.073 | 960 | 190 | 0.918 / 2.838 | 0.831 / 1.536 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | page | 162 | 90.782 | 151.916 | 9163 | 195 | 7.341 / 16.865 | 1057.841 / 1770.21 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | json | 1030 | 14.394 | 31.783 | 1216 | 204 | 1.63 / 3.26 | 1.075 / 2.194 |
| Next.js (tuned) | SSR | `/dashboard` | page | 612 | 24.569 | 53.186 | 2481 | 187 | 2.782 / 7.197 | 2.728 / 8.949 |
| Next.js (tuned) | SSR | `/dashboard` | json | 2486 | 5.675 | 14.112 | 502 | 190 | 0.497 / 1.337 | 0.432 / 0.696 |
| Next.js (tuned) | SSR | `/todos/new` | page | 511 | 30.548 | 49.135 | 2737 | 176 | 3.459 / 7.947 | 3.26 / 10.078 |
| Next.js (tuned) | SPA (nearest) | `/` | page | 2234 | 6.266 | 15.275 | 531 | 159 | 0.71 / 1.235 | 0.682 / 1.696 |
| Next.js (tuned) | SPA (nearest) | `/` | json | 1774 | 7.638 | 19.76 | 719 | 155 | 0.768 / 1.26 | 0.669 / 0.974 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | page | 2095 | 6.649 | 16.534 | 571 | 164 | 0.71 / 0.974 | 0.618 / 0.936 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | json | 1357 | 10.078 | 25.562 | 945 | 169 | 0.9 / 4.217 | 0.9 / 2.282 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | page | 2077 | 6.782 | 16.534 | 571 | 164 | 1.034 / 1.536 | 0.71 / 1.075 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | json | 1026 | 14.394 | 32.418 | 1215 | 171 | 1.598 / 3.819 | 1.054 / 1.91 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | page | 4386 | 3.196 | 8.268 | 259 | 154 | 0.408 / 0.669 | 0.341 / 0.815 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | json | 2364 | 5.904 | 14.976 | 537 | 167 | 0.548 / 1.119 | 0.477 / 1.187 |
| Next.js (tuned) | SPA (nearest) | `/todos/new` | page | 3315 | 4.301 | 10.695 | 341 | 154 | 0.643 / 1.075 | 0.582 / 1.034 |
| Next.js (cluster) | SSR | `/compute?n=20000` | page | 147 | 106.365 | 259.303 | 13627 | 407 | 11.35 / 21.817 | 834.1 / 3206.49 |
| Next.js (cluster) | SSR | `/compute?n=20000` | json | 268 | 56.441 | 137.595 | 7476 | 370 | 7.197 / 10.695 | 9.497 / 66.13 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | page | 228 | 71.581 | 122.18 | 8745 | 444 | 6.649 / 10.909 | 8.105 / 26.594 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | json | 388 | 40.308 | 67.452 | 5148 | 457 | 4.134 / 14.394 | 4.217 / 13.564 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | page | 2634 | 4.301 | 35.792 | 756 | 317 | 1.141 / 2.52 | 0.9 / 2.108 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | json | 271 | 54.249 | 124.624 | 7391 | 313 | 7.197 / 9.128 | 12.285 / 80.612 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | page | 6203 | 1.948 | 13.037 | 322 | 336 | 0.416 / 1.311 | 0.392 / 1.311 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | json | 395 | 44.503 | 70.177 | 5068 | 425 | 4.134 / 7.197 | 4.134 / 9.311 |
| TanStack Start | SSR | `/` | page | 1980 | 6.782 | 18.62 | 653 | 123 | 0.738 / 1.141 | 0.63 / 0.993 |
| TanStack Start | SSR | `/` | json | 5361 | 2.728 | 7.947 | 212 | 121 | 0.459 / 1.235 | 0.45 / 0.9 |
| TanStack Start | SSR | `/todos?perPage=25` | page | 942 | 15.892 | 35.792 | 1404 | 128 | 1.447 / 2.622 | 1.235 / 3.133 |
| TanStack Start | SSR | `/todos?perPage=25` | json | 2061 | 7.341 | 15.275 | 576 | 128 | 0.865 / 1.419 | 0.768 / 1.364 |
| TanStack Start | SSR | `/todos?perPage=100` | page | 569 | 27.126 | 51.12 | 2187 | 130 | 2.782 / 4.217 | 2.238 / 5.455 |
| TanStack Start | SSR | `/todos?perPage=100` | json | 1678 | 8.774 | 20.969 | 751 | 131 | 1.506 / 2.328 | 1.034 / 1.8 |
| TanStack Start | SSR | `/dashboard` | page | 4756 | 2.838 | 8.774 | 290 | 129 | 0.548 / 0.865 | 0.497 / 1.141 |
| TanStack Start | SSR | `/dashboard` | json | 12493 | 1.097 | 4.941 | 104 | 127 | 0.328 / 0.548 | 0.315 / 0.643 |
| TanStack Start | SSR | `/todos/new` | page | 2578 | 5.243 | 13.564 | 513 | 123 | 0.738 / 1.119 | 0.618 / 1.097 |
| TanStack Start | SSR | `POST /api/todos` | valid | 6170 | 2.328 | 4.387 | 166 | 106 | 1.097 / 1.8 | 0.559 / 2.838 |
| TanStack Start | SSR | `POST /api/todos` | invalid | 11336 | 1.285 | 3.391 | 96 | 115 | 0.815 / 1.013 | 0.309 / 0.571 |
| TanStack Start | SSR | `/compute?n=20000` | page | 153 | 96.338 | 196.52 | 6909 | 111 | 7.056 / 8.774 | 1215.127 / 5582.577 |
| TanStack Start | SSR | `/compute?n=20000` | json | 169 | 87.257 | 181.554 | 6083 | 121 | 6.649 / 9.687 | 670.836 / 4957.169 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | page | 403 | 37.983 | 58.721 | 4955 | 232 | 2.374 / 3.671 | 2.374 / 4.387 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | json | 457 | 34.403 | 46.301 | 4377 | 233 | 2.151 / 2.952 | 2.151 / 7.947 |
| TanStack Start | SPA | `/` | page | 2375 | 5.675 | 15.892 | 545 | 121 | 0.669 / 1.034 | 0.559 / 0.882 |
| TanStack Start | SPA | `/` | json | 5459 | 2.674 | 8.268 | 210 | 121 | 0.468 / 0.974 | 0.459 / 1.164 |
| TanStack Start | SPA | `/todos?perPage=25` | page | 2132 | 6.266 | 17.897 | 621 | 121 | 0.696 / 1.141 | 0.594 / 0.918 |
| TanStack Start | SPA | `/todos?perPage=25` | json | 2109 | 7.197 | 14.112 | 548 | 120 | 0.848 / 1.285 | 0.768 / 1.034 |
| TanStack Start | SPA | `/todos?perPage=100` | page | 1911 | 7.056 | 18.993 | 691 | 120 | 1.075 / 1.598 | 0.724 / 1.075 |
| TanStack Start | SPA | `/todos?perPage=100` | json | 1783 | 8.433 | 18.993 | 649 | 118 | 1.364 / 2.57 | 0.918 / 1.337 |
| TanStack Start | SPA | `/dashboard` | page | 4328 | 3.133 | 8.774 | 301 | 124 | 0.369 / 0.918 | 0.315 / 0.9 |
| TanStack Start | SPA | `/dashboard` | json | 14836 | 1.034 | 1.696 | 67 | 123 | 0.309 / 0.848 | 0.297 / 0.643 |
| TanStack Start | SPA | `/todos/new` | page | 3253 | 4.217 | 11.35 | 395 | 117 | 0.882 / 1.364 | 0.559 / 1.054 |
| TanStack Start | SPA | `POST /api/todos` | valid | 5910 | 2.374 | 6.649 | 174 | 109 | 0.768 / 2.108 | 0.548 / 0.955 |
| TanStack Start | SPA | `POST /api/todos` | invalid | 11902 | 1.211 | 3.391 | 92 | 112 | 0.768 / 1.119 | 0.291 / 0.487 |
| TanStack Start | SPA | `/compute?n=20000` | page | 2121 | 6.391 | 16.865 | 611 | 120 | 1.034 / 1.476 | 0.643 / 1.054 |
| TanStack Start | SPA | `/compute?n=20000` | json | 171 | 87.257 | 177.994 | 5986 | 120 | 6.519 / 8.949 | 584.003 / 5056.312 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | page | 4037 | 3.325 | 9.128 | 328 | 141 | 0.392 / 0.571 | 0.334 / 0.507 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | json | 461 | 33.728 | 52.143 | 4332 | 239 | 2.151 / 3.26 | 2.108 / 3.459 |
| TanStack Start (tuned) | SSR | `/` | page | 4382 | 3.459 | 7.056 | 232 | 94 | 0.618 / 0.974 | 0.416 / 0.655 |
| TanStack Start (tuned) | SSR | `/` | json | 4919 | 3.072 | 6.266 | 204 | 93 | 0.559 / 1.034 | 0.432 / 0.63 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | page | 3815 | 3.896 | 8.105 | 270 | 103 | 0.507 / 0.882 | 0.432 / 0.594 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | json | 4134 | 3.671 | 7.488 | 243 | 100 | 0.459 / 0.738 | 0.392 / 0.497 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | page | 3605 | 4.053 | 8.949 | 301 | 113 | 0.783 / 1.364 | 0.527 / 0.783 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | json | 5335 | 2.782 | 6.022 | 190 | 105 | 0.682 / 0.865 | 0.424 / 0.618 |
| TanStack Start (tuned) | SSR | `/dashboard` | page | 12634 | 1.211 | 2.622 | 80 | 95 | 0.239 / 0.315 | 0.188 / 0.468 |
| TanStack Start (tuned) | SSR | `/dashboard` | json | 16133 | 0.918 | 2.027 | 62 | 94 | 0.239 / 0.559 | 0.204 / 0.341 |
| TanStack Start (tuned) | SSR | `/todos/new` | page | 12312 | 1.187 | 2.47 | 83 | 94 | 0.424 / 0.815 | 0.384 / 0.865 |
| TanStack Start (tuned) | SPA | `/` | page | 4286 | 3.528 | 7.197 | 237 | 93 | 0.477 / 0.799 | 0.408 / 0.538 |
| TanStack Start (tuned) | SPA | `/` | json | 4956 | 3.072 | 6.266 | 203 | 92 | 0.618 / 1.311 | 0.441 / 0.594 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | page | 4139 | 3.599 | 7.488 | 251 | 94 | 0.468 / 0.768 | 0.4 / 0.517 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | json | 4072 | 3.671 | 7.488 | 247 | 96 | 0.459 / 0.696 | 0.4 / 0.497 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | page | 7046 | 2.067 | 4.475 | 147 | 95 | 0.655 / 0.918 | 0.392 / 0.594 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | json | 5290 | 2.782 | 6.022 | 192 | 102 | 0.738 / 0.974 | 0.432 / 0.655 |
| TanStack Start (tuned) | SPA | `/dashboard` | page | 13391 | 1.141 | 2.422 | 76 | 95 | 0.234 / 0.477 | 0.188 / 0.244 |
| TanStack Start (tuned) | SPA | `/dashboard` | json | 15823 | 0.955 | 2.027 | 64 | 94 | 0.285 / 0.815 | 0.2 / 0.328 |
| TanStack Start (tuned) | SPA | `/todos/new` | page | 12432 | 1.187 | 2.422 | 81 | 93 | 0.538 / 0.955 | 0.384 / 0.799 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | page | 255 | 57.57 | 143.154 | 7834 | 256 | 7.341 / 11.35 | 9.687 / 27.126 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | json | 301 | 46.301 | 102.235 | 6638 | 245 | 6.782 / 9.311 | 7.791 / 16.21 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | page | 395 | 39.518 | 63.562 | 5057 | 341 | 4.134 / 6.143 | 4.134 / 7.638 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | json | 433 | 37.983 | 57.57 | 4619 | 332 | 3.896 / 4.475 | 3.819 / 4.656 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | page | 2392 | 4.475 | 38.743 | 836 | 235 | 1.164 / 2.194 | 0.865 / 2.622 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | json | 308 | 45.393 | 100.23 | 6500 | 257 | 6.782 / 10.078 | 7.638 / 15.275 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | page | 4853 | 2.238 | 24.087 | 412 | 246 | 0.432 / 1.391 | 0.507 / 2.067 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | json | 447 | 35.091 | 47.227 | 4477 | 332 | 3.819 / 5.039 | 3.819 / 5.14 |
| Nuxt | SSR | `/` | page | 940 | 14.394 | 33.067 | 1605 | 159 | 1.337 / 6.266 | 1.187 / 7.488 |
| Nuxt | SSR | `/` | json | 11681 | 1.285 | 4.053 | 89 | 153 | 0.392 / 0.768 | 0.362 / 0.582 |
| Nuxt | SSR | `/todos?perPage=25` | page | 621 | 24.087 | 43.631 | 2306 | 163 | 1.987 / 6.649 | 1.8 / 8.105 |
| Nuxt | SSR | `/todos?perPage=25` | json | 2885 | 5.455 | 8.949 | 365 | 161 | 0.799 / 1.187 | 0.724 / 1.285 |
| Nuxt | SSR | `/todos?perPage=100` | page | 456 | 33.728 | 56.441 | 3053 | 141 | 3.391 / 7.197 | 2.622 / 13.037 |
| Nuxt | SSR | `/todos?perPage=100` | json | 2273 | 6.391 | 11.808 | 474 | 139 | 1.285 / 1.63 | 0.865 / 1.164 |
| Nuxt | SSR | `/dashboard` | page | 1598 | 8.433 | 22.253 | 934 | 171 | 0.918 / 3.973 | 0.815 / 5.039 |
| Nuxt | SSR | `/dashboard` | json | 19690 | 0.738 | 2.47 | 55 | 169 | 0.274 / 0.768 | 0.225 / 0.696 |
| Nuxt | SSR | `/todos/new` | page | 1497 | 8.949 | 24.569 | 1038 | 138 | 1.097 / 1.696 | 0.882 / 2.374 |
| Nuxt | SSR | `POST /api/todos` | valid | 5924 | 2.374 | 6.519 | 201 | 136 | 0.799 / 2.782 | 0.594 / 6.022 |
| Nuxt | SSR | `POST /api/todos` | invalid | 10140 | 1.285 | 7.197 | 129 | 135 | 0.831 / 1.419 | 0.384 / 0.753 |
| Nuxt | SSR | `/compute?n=20000` | page | 134 | 117.436 | 151.916 | 8440 | 143 | 7.947 / 11.35 | 1916.132 / 3336.033 |
| Nuxt | SSR | `/compute?n=20000` | json | 176 | 90.782 | 143.154 | 5794 | 149 | 6.266 / 7.056 | 644.787 / 1841.726 |
| Nuxt | SSR | `/compute/parallel?n=20000` | page | 362 | 41.937 | 68.801 | 5512 | 255 | 2.894 / 7.791 | 2.674 / 12.531 |
| Nuxt | SSR | `/compute/parallel?n=20000` | json | 473 | 32.418 | 49.135 | 4223 | 257 | 2.067 / 3.26 | 2.027 / 2.952 |
| Nuxt | SPA | `/` | page | 3517 | 4.387 | 11.127 | 351 | 132 | 0.696 / 1.663 | 0.606 / 1.075 |
| Nuxt | SPA | `/` | json | 11964 | 1.285 | 4.053 | 89 | 98 | 0.362 / 0.527 | 0.334 / 0.432 |
| Nuxt | SPA | `/todos?perPage=25` | page | 3402 | 4.387 | 11.577 | 362 | 133 | 0.696 / 1.337 | 0.618 / 1.26 |
| Nuxt | SPA | `/todos?perPage=25` | json | 2888 | 5.564 | 8.949 | 372 | 107 | 0.783 / 1.141 | 0.696 / 0.882 |
| Nuxt | SPA | `/todos?perPage=100` | page | 4393 | 3.391 | 10.078 | 296 | 132 | 0.848 / 1.285 | 0.594 / 0.9 |
| Nuxt | SPA | `/todos?perPage=100` | json | 2255 | 6.391 | 12.531 | 489 | 110 | 1.235 / 1.567 | 0.882 / 1.337 |
| Nuxt | SPA | `/dashboard` | page | 8627 | 1.696 | 6.022 | 161 | 133 | 0.328 / 0.993 | 0.315 / 0.724 |
| Nuxt | SPA | `/dashboard` | json | 19625 | 0.753 | 2.47 | 55 | 101 | 0.258 / 0.341 | 0.204 / 0.28 |
| Nuxt | SPA | `/todos/new` | page | 6430 | 2.194 | 7.488 | 214 | 102 | 0.682 / 1.164 | 0.517 / 1.075 |
| Nuxt | SPA | `POST /api/todos` | valid | 6112 | 2.328 | 6.022 | 197 | 136 | 0.669 / 3.072 | 0.559 / 1.872 |
| Nuxt | SPA | `POST /api/todos` | invalid | 10530 | 1.211 | 7.056 | 124 | 133 | 0.783 / 1.536 | 0.477 / 0.993 |
| Nuxt | SPA | `/compute?n=20000` | page | 3331 | 4.387 | 11.808 | 374 | 133 | 0.9 / 2.027 | 0.643 / 1.235 |
| Nuxt | SPA | `/compute?n=20000` | json | 178 | 92.597 | 137.595 | 5649 | 120 | 6.391 / 6.918 | 595.683 / 1510.857 |
| Nuxt | SPA | `/compute/parallel?n=20000` | page | 8355 | 1.73 | 6.022 | 165 | 149 | 0.328 / 0.955 | 0.321 / 0.71 |
| Nuxt | SPA | `/compute/parallel?n=20000` | json | 489 | 31.783 | 41.937 | 4091 | 226 | 2.027 / 2.952 | 1.987 / 2.952 |
| Nuxt (tuned) | SSR | `/` | page | 6862 | 1.948 | 5.455 | 154 | 132 | 0.477 / 0.955 | 0.408 / 0.738 |
| Nuxt (tuned) | SSR | `/` | json | 7123 | 2.108 | 5.243 | 149 | 102 | 0.45 / 0.696 | 0.408 / 0.527 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | page | 5994 | 2.238 | 6.266 | 180 | 133 | 0.487 / 1.419 | 0.416 / 0.815 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | json | 5687 | 2.374 | 6.266 | 186 | 101 | 0.468 / 0.831 | 0.4 / 0.517 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | page | 6578 | 2.067 | 6.143 | 169 | 133 | 0.799 / 1.663 | 0.497 / 0.974 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | json | 4935 | 2.894 | 7.197 | 213 | 117 | 0.831 / 1.391 | 0.559 / 0.865 |
| Nuxt (tuned) | SSR | `/dashboard` | page | 19210 | 0.753 | 2.622 | 59 | 133 | 0.234 / 0.831 | 0.188 / 0.559 |
| Nuxt (tuned) | SSR | `/dashboard` | json | 20877 | 0.738 | 2.47 | 55 | 103 | 0.221 / 0.45 | 0.177 / 0.285 |
| Nuxt (tuned) | SSR | `/todos/new` | page | 16673 | 0.799 | 3.459 | 70 | 132 | 0.571 / 0.993 | 0.392 / 0.974 |
| Nuxt (tuned) | SPA | `/` | page | 7473 | 1.987 | 5.14 | 143 | 130 | 0.468 / 0.865 | 0.424 / 0.643 |
| Nuxt (tuned) | SPA | `/` | json | 7289 | 2.151 | 5.039 | 145 | 99 | 0.432 / 0.738 | 0.416 / 0.497 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | page | 7053 | 2.067 | 5.348 | 153 | 131 | 0.459 / 1.119 | 0.432 / 0.643 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | json | 5797 | 2.328 | 6.022 | 183 | 99 | 0.468 / 0.696 | 0.4 / 0.497 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | page | 12904 | 1.187 | 4.387 | 91 | 130 | 0.669 / 1.119 | 0.376 / 0.738 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | json | 4844 | 2.894 | 7.197 | 220 | 111 | 0.783 / 1.075 | 0.497 / 0.738 |
| Nuxt (tuned) | SPA | `/dashboard` | page | 21254 | 0.71 | 2.57 | 54 | 130 | 0.216 / 0.441 | 0.196 / 0.974 |
| Nuxt (tuned) | SPA | `/dashboard` | json | 21098 | 0.724 | 2.422 | 54 | 103 | 0.229 / 0.321 | 0.174 / 0.244 |
| Nuxt (tuned) | SPA | `/todos/new` | page | 20636 | 0.783 | 1.696 | 48 | 93 | 0.432 / 0.936 | 0.369 / 0.865 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | page | 209 | 73.012 | 154.954 | 9562 | 288 | 8.268 / 10.909 | 24.087 / 181.554 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | json | 325 | 46.301 | 89.002 | 6153 | 288 | 6.519 / 9.687 | 8.105 / 17.897 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | page | 320 | 52.143 | 94.449 | 6247 | 381 | 4.656 / 7.791 | 4.656 / 13.564 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | json | 433 | 35.792 | 63.562 | 4622 | 382 | 3.819 / 4.301 | 3.819 / 4.564 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | page | 3931 | 2.952 | 26.594 | 509 | 241 | 0.936 / 1.91 | 0.799 / 1.506 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | json | 260 | 58.721 | 119.785 | 7709 | 272 | 6.266 / 7.638 | 9.311 / 35.091 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | page | 8554 | 1.285 | 14.682 | 234 | 243 | 0.355 / 1.054 | 0.384 / 0.799 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | json | 464 | 34.403 | 48.172 | 4306 | 320 | 3.744 / 5.348 | 3.744 / 4.564 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | page | 323 | 44.503 | 83.868 | 6178 | 178 | 5.348 / 6.782 | 3.896 / 5.564 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | json | 722 | 20.969 | 57.57 | 2741 | 181 | 2.47 / 3.459 | 2.282 / 3.011 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | page | 217 | 80.612 | 100.23 | 9189 | 184 | 6.266 / 8.268 | 6.391 / 9.687 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | json | 323 | 37.983 | 79.031 | 6188 | 181 | 4.217 / 6.022 | 3.896 / 6.649 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | page | 148 | 104.28 | 154.954 | 13489 | 187 | 9.687 / 13.037 | 1289.502 / 2382.47 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | json | 218 | 82.224 | 100.23 | 9178 | 187 | 6.918 / 8.433 | 6.649 / 9.687 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | page | 642 | 19.372 | 61.094 | 3103 | 210 | 2.422 / 3.896 | 2.374 / 3.26 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | json | 1353 | 11.808 | 21.817 | 1433 | 167 | 1.311 / 3.599 | 1.26 / 1.567 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | page | 512 | 18.62 | 68.801 | 3885 | 216 | 3.133 / 3.819 | 2.728 / 3.671 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | json | 1178 | 13.564 | 26.073 | 1680 | 211 | 1.8 / 2.238 | 1.536 / 1.987 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | valid | 908 | 15.892 | 46.301 | 1927 | 152 | 2.027 / 4.475 | 1.91 / 2.622 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | invalid | 793 | 17.202 | 58.721 | 2480 | 154 | 3.325 / 4.387 | 2.151 / 2.782 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | page | 45 | 322.411 | 400.878 | 44172 | 179 | 31.783 / 50.118 | 4764.676 / 8295.416 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | json | 50 | 303.815 | 370.349 | 40320 | 168 | 27.669 / 36.508 | 4579.658 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | page | 89 | 185.185 | 208.548 | 22597 | 184 | 13.564 / 17.897 | 3336.033 / 5924.276 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | json | 97 | 177.994 | 192.666 | 20661 | 155 | 12.285 / 13.564 | 3081.978 / 5582.577 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | page | 559 | 23.152 | 67.452 | 3567 | 93 | 3.133 / 4.217 | 2.728 / 3.744 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | json | 742 | 21.389 | 37.983 | 2671 | 89 | 2.422 / 3.325 | 2.282 / 2.894 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | page | 286 | 68.801 | 85.546 | 6997 | 111 | 4.749 / 6.022 | 4.387 / 6.143 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | json | 324 | 41.937 | 80.612 | 6162 | 92 | 4.301 / 5.904 | 3.896 / 5.789 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | page | 201 | 87.257 | 102.235 | 9970 | 111 | 7.341 / 9.687 | 7.341 / 11.127 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | json | 221 | 82.224 | 96.338 | 9044 | 92 | 6.782 / 9.128 | 6.649 / 9.128 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | page | 1150 | 14.112 | 25.06 | 1697 | 97 | 1.536 / 1.91 | 1.506 / 1.948 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | json | 1370 | 11.808 | 21.389 | 1412 | 92 | 1.311 / 1.63 | 1.26 / 1.663 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | page | 981 | 16.21 | 31.783 | 2022 | 95 | 2.422 / 2.952 | 1.836 / 2.238 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | json | 1167 | 13.037 | 51.12 | 1699 | 91 | 1.73 / 2.328 | 1.536 / 1.948 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | valid | 858 | 13.298 | 59.896 | 2034 | 98 | 2.108 / 33.067 | 1.872 / 5.455 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | invalid | 887 | 17.202 | 35.792 | 2239 | 92 | 3.391 / 4.301 | 2.57 / 3.459 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | page | 49 | 309.892 | 377.756 | 41077 | 106 | 28.222 / 38.743 | 4671.251 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | json | 50 | 303.815 | 363.087 | 40003 | 100 | 27.669 / 37.983 | 4579.658 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | page | 95 | 181.554 | 188.888 | 21061 | 106 | 12.531 / 16.21 | 3143.618 / 5582.577 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | json | 98 | 177.994 | 188.888 | 20512 | 93 | 12.285 / 13.564 | 3081.978 / 5473.115 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | page | 759 | 18.993 | 59.896 | 2623 | 155 | 2.282 / 3.133 | 2.151 / 2.728 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | json | 770 | 20.155 | 56.441 | 2578 | 144 | 2.422 / 3.599 | 2.194 / 2.894 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | page | 630 | 19.372 | 62.315 | 3158 | 157 | 2.328 / 3.599 | 2.194 / 3.011 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | json | 614 | 18.255 | 62.315 | 3247 | 147 | 2.328 / 3.072 | 2.238 / 2.952 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | page | 699 | 15.892 | 62.315 | 2857 | 158 | 2.674 / 3.528 | 2.108 / 3.196 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | json | 708 | 15.892 | 59.896 | 2820 | 152 | 2.728 / 4.134 | 2.067 / 2.952 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | page | 1574 | 10.28 | 19.76 | 1251 | 154 | 1.164 / 1.364 | 1.075 / 2.57 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | json | 1502 | 10.28 | 24.087 | 1312 | 149 | 1.187 / 1.476 | 1.119 / 1.836 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | page | 1185 | 12.285 | 52.143 | 1674 | 150 | 1.663 / 2.282 | 1.476 / 1.91 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | json | 1196 | 13.564 | 24.087 | 1653 | 145 | 1.663 / 2.282 | 1.506 / 1.948 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | page | 752 | 18.255 | 59.896 | 2640 | 94 | 2.422 / 3.26 | 2.108 / 2.782 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | json | 750 | 19.76 | 58.721 | 2648 | 89 | 2.374 / 3.459 | 2.238 / 3.133 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | page | 650 | 18.993 | 62.315 | 3057 | 102 | 2.282 / 3.196 | 2.151 / 2.838 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | json | 618 | 18.255 | 63.562 | 3229 | 93 | 2.328 / 3.26 | 2.194 / 3.011 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | page | 738 | 15.892 | 61.094 | 2704 | 94 | 2.622 / 3.599 | 2.108 / 2.894 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | json | 685 | 14.976 | 62.315 | 2917 | 93 | 2.728 / 3.528 | 2.108 / 3.072 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | page | 1600 | 9.687 | 21.389 | 1232 | 96 | 1.119 / 1.337 | 1.054 / 2.328 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | json | 1537 | 10.485 | 19.76 | 1281 | 92 | 1.211 / 1.73 | 1.164 / 1.419 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | page | 1224 | 12.782 | 27.126 | 1612 | 98 | 1.63 / 2.108 | 1.476 / 1.836 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | json | 1196 | 13.564 | 24.087 | 1655 | 91 | 1.73 / 2.194 | 1.506 / 1.91 |

## Multi-core scaling

| Framework | Route | CPUs | Req/s (16 connections) | p50 ms (1 connection) |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | `/compute?n=20000` | 1 | 539 | 1.948 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 1 | 667 | 1.119 |
| Inertia.Net (JIT) | `/compute?n=20000` | 2 | 1026 | 1.63 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 2 | 956 | 1.013 |
| Inertia.Net (JIT) | `/compute?n=20000` | 4 | 1633 | 1.63 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 4 | 1621 | 0.831 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 1 | 485 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 1 | 487 | 1.476 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 2 | 759 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 2 | 690 | 1.235 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 4 | 1197 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 4 | 1195 | 1.097 |
| Next.js | `/compute?n=20000` | 1 | 144 | 6.519 |
| Next.js | `/compute/parallel?n=20000` | 1 | 118 | 7.488 |
| Next.js | `/compute?n=20000` | 2 | 151 | 6.649 |
| Next.js | `/compute/parallel?n=20000` | 2 | 215 | 4.301 |
| Next.js | `/compute?n=20000` | 4 | 152 | 6.519 |
| Next.js | `/compute/parallel?n=20000` | 4 | 287 | 3.819 |
| Next.js (cluster) | `/compute?n=20000` | 1 | 143 | 6.519 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 1 | 123 | 7.488 |
| Next.js (cluster) | `/compute?n=20000` | 2 | 249 | 6.519 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 2 | 195 | 7.488 |
| Next.js (cluster) | `/compute?n=20000` | 4 | 318 | 6.519 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 4 | 297 | 7.488 |
| TanStack Start | `/compute?n=20000` | 1 | 161 | 6.022 |
| TanStack Start | `/compute/parallel?n=20000` | 1 | 133 | 7.197 |
| TanStack Start | `/compute?n=20000` | 2 | 161 | 6.022 |
| TanStack Start | `/compute/parallel?n=20000` | 2 | 240 | 3.896 |
| TanStack Start | `/compute?n=20000` | 4 | 161 | 6.022 |
| TanStack Start | `/compute/parallel?n=20000` | 4 | 324 | 3.391 |
| TanStack Start (cluster) | `/compute?n=20000` | 1 | 166 | 5.789 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 1 | 140 | 6.782 |
| TanStack Start (cluster) | `/compute?n=20000` | 2 | 318 | 5.789 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 2 | 223 | 6.918 |
| TanStack Start (cluster) | `/compute?n=20000` | 4 | 384 | 6.022 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 4 | 345 | 7.056 |
| Nuxt | `/compute?n=20000` | 1 | 176 | 5.675 |
| Nuxt | `/compute/parallel?n=20000` | 1 | 140 | 6.649 |
| Nuxt | `/compute?n=20000` | 2 | 181 | 5.564 |
| Nuxt | `/compute/parallel?n=20000` | 2 | 261 | 3.671 |
| Nuxt | `/compute?n=20000` | 4 | 181 | 5.564 |
| Nuxt | `/compute/parallel?n=20000` | 4 | 328 | 3.196 |
| Nuxt (cluster) | `/compute?n=20000` | 1 | 179 | 5.564 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 1 | 143 | 6.519 |
| Nuxt (cluster) | `/compute?n=20000` | 2 | 348 | 5.564 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 2 | 233 | 6.519 |
| Nuxt (cluster) | `/compute?n=20000` | 4 | 421 | 5.564 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 4 | 356 | 6.519 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 1 | 37 | 24.087 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 1 | 37 | 24.087 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 2 | 50 | 24.569 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 2 | 50 | 24.569 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 4 | 99 | 25.562 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 4 | 95 | 25.06 |
