Each app in Docker with --cpus 2 --memory 2g; 16 keep-alive connections, 5 s warmup, 10 s measured.

Split run: each part ran on its own GitHub runner, so numbers from different parts come from different machines.
- Part 1 (--routes home): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 2 (--routes todos25): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 3 (--routes todos100): 4 CPUs, AMD EPYC 9V74 80-Core Processor
- Part 4 (--routes dashboard): 4 CPUs, Intel(R) Xeon(R) 6975P-C
- Part 5 (--routes new): 4 CPUs, Intel(R) Xeon(R) 6975P-C
- Part 6 (--routes create): 4 CPUs, AMD EPYC 9V45 96-Core Processor
- Part 7 (--routes invalid): 4 CPUs, AMD EPYC 9V45 96-Core Processor
- Part 8 (--routes compute): 4 CPUs, AMD EPYC 7763 64-Core Processor
- Part 9 (--routes parallel): 4 CPUs, AMD EPYC 7763 64-Core Processor

"overloaded": at least one request failed or (SSR) was not server-rendered.

## Apps

| Framework | Mode | Image MB | Cold start ms | Memory at rest MB |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | SSR | 136 | 871 | 41 |
| Inertia.Net (JIT) | SPA | 111 | 712 | 30 |
| Inertia.Net (JIT, tuned) | SSR | 136 | 682 | 73 |
| Inertia.Net (JIT, tuned) | SPA | 111 | 591 | 26 |
| Inertia.Net (Native AOT) | SSR | 94 | 336 | 28 |
| Inertia.Net (Native AOT) | SPA | 70 | 273 | 17 |
| Inertia.Net (Native AOT, tuned) | SSR | 94 | 332 | 38 |
| Inertia.Net (Native AOT, tuned) | SPA | 70 | 265 | 16 |
| Next.js | SSR | 63 | 1223 | 85 |
| Next.js | SPA (nearest) | 63 | 1062 | 74 |
| Next.js (tuned) | SSR | 63 | 1188 | 84 |
| Next.js (tuned) | SPA (nearest) | 63 | 1033 | 74 |
| Next.js (cluster) | SSR | 63 | 1580 | 166 |
| Next.js (cluster) | SPA (nearest) | 63 | 1409 | 151 |
| TanStack Start | SSR | 60 | 460 | 30 |
| TanStack Start | SPA | 60 | 453 | 28 |
| TanStack Start (tuned) | SSR | 60 | 455 | 30 |
| TanStack Start (tuned) | SPA | 60 | 452 | 29 |
| TanStack Start (cluster) | SSR | 60 | 530 | 78 |
| TanStack Start (cluster) | SPA | 60 | 517 | 72 |
| Nuxt | SSR | 61 | 1125 | 136 |
| Nuxt | SPA | 61 | 490 | 137 |
| Nuxt (tuned) | SSR | 61 | 1132 | 136 |
| Nuxt (tuned) | SPA | 61 | 439 | 134 |
| Nuxt (cluster) | SSR | 61 | 1228 | 284 |
| Nuxt (cluster) | SPA | 61 | 576 | 182 |
| Laravel (Octane, FrankenPHP) | SSR | 103 | 1425 | 154 |
| Laravel (Octane, FrankenPHP) | SPA | 81 | 1226 | 100 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | 103 | 1372 | 154 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | 81 | 1213 | 100 |

## Routes

`page` is a first visit (HTML); `json` is the data a client-side navigation fetches (an Inertia visit, or the app's /api route).
`POST` rows are the new-todo form: `valid` validates and inserts a row, `invalid` fails validation on all four fields.

| Framework | Mode | Route | Response | Req/s | p50 ms | p99 ms | CPU µs per request | Peak memory MB | p50 / p99 ms at 50 req/s | p50 / p99 ms at 200 req/s |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Inertia.Net (JIT) | SSR | `/` | page | 5318 | 2.838 | 6.649 | 273 | 67 | 0.507 / 0.993 | 0.432 / 0.643 |
| Inertia.Net (JIT) | SSR | `/` | json | 14287 | 1.054 | 2.52 | 115 | 78 | 0.416 / 0.594 | 0.376 / 0.815 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | page | 2238 | 5.675 | 17.897 | 796 | 102 | 1.187 / 2.328 | 0.768 / 0.974 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=25` | json | 6121 | 2.47 | 5.14 | 278 | 107 | 1.075 / 1.391 | 0.655 / 1.119 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | page | 1758 | 7.197 | 28.787 | 1080 | 115 | 1.075 / 1.948 | 0.918 / 1.764 |
| Inertia.Net (JIT) | SSR | `/todos?perPage=100` | json | 5536 | 2.782 | 5.455 | 313 | 121 | 0.831 / 1.187 | 0.643 / 0.799 |
| Inertia.Net (JIT) | SSR | `/dashboard` | page | 10032 | 1.235 | 8.268 | 192 | 101 | 0.696 / 1.63 | 0.497 / 1.364 |
| Inertia.Net (JIT) | SSR | `/dashboard` | json | 22413 | 0.669 | 1.567 | 81 | 118 | 0.538 / 1.311 | 0.432 / 1.26 |
| Inertia.Net (JIT) | SSR | `/todos/new` | page | 12639 | 1.013 | 4.301 | 140 | 69 | 0.424 / 1.013 | 0.384 / 1.119 |
| Inertia.Net (JIT) | SSR | `/todos/new` | json | 37275 | 0.392 | 1.054 | 45 | 81 | 0.334 / 0.753 | 0.303 / 0.815 |
| Inertia.Net (JIT) | SSR | `POST /todos` | valid | 4193 | 2.422 | 19.372 | 384 | 97 | 0.974 / 13.564 | 0.655 / 12.285 |
| Inertia.Net (JIT) | SSR | `POST /todos` | invalid | 15354 | 0.783 | 4.749 | 102 | 70 | 0.309 / 0.738 | 0.225 / 0.341 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | page | 797 | 17.897 | 50.118 | 2481 | 69 | 2.194 / 3.896 | 1.987 / 3.325 |
| Inertia.Net (JIT) | SSR | `/compute?n=20000` | json | 984 | 14.976 | 41.937 | 2009 | 74 | 2.027 / 3.196 | 1.836 / 2.782 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | page | 705 | 17.897 | 59.896 | 2824 | 76 | 1.285 / 2.782 | 1.164 / 2.52 |
| Inertia.Net (JIT) | SSR | `/compute/parallel?n=20000` | json | 1005 | 14.976 | 41.114 | 1970 | 75 | 1.364 / 3.896 | 1.141 / 2.328 |
| Inertia.Net (JIT) | SPA | `/` | page | 21868 | 0.682 | 1.872 | 56 | 44 | 0.348 / 0.459 | 0.303 / 0.384 |
| Inertia.Net (JIT) | SPA | `/` | json | 14292 | 1.054 | 2.52 | 114 | 58 | 0.416 / 0.682 | 0.369 / 0.45 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | page | 4480 | 2.838 | 17.897 | 410 | 77 | 0.738 / 0.974 | 0.582 / 0.768 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=25` | json | 5934 | 2.57 | 5.243 | 285 | 83 | 0.783 / 0.955 | 0.643 / 0.753 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | page | 4175 | 3.072 | 15.581 | 439 | 79 | 0.918 / 1.164 | 0.643 / 0.815 |
| Inertia.Net (JIT) | SPA | `/todos?perPage=100` | json | 5513 | 2.782 | 5.675 | 312 | 104 | 1.013 / 1.311 | 0.682 / 0.9 |
| Inertia.Net (JIT) | SPA | `/dashboard` | page | 28171 | 0.517 | 1.419 | 59 | 81 | 0.477 / 1.364 | 0.355 / 1.075 |
| Inertia.Net (JIT) | SPA | `/dashboard` | json | 22471 | 0.669 | 1.476 | 81 | 88 | 0.548 / 1.391 | 0.441 / 1.235 |
| Inertia.Net (JIT) | SPA | `/todos/new` | page | 60026 | 0.234 | 0.831 | 22 | 45 | 0.264 / 0.815 | 0.239 / 0.783 |
| Inertia.Net (JIT) | SPA | `/todos/new` | json | 38386 | 0.384 | 0.993 | 44 | 55 | 0.309 / 0.753 | 0.297 / 0.831 |
| Inertia.Net (JIT) | SPA | `POST /todos` | valid | 5801 | 2.108 | 10.695 | 308 | 91 | 0.918 / 3.072 | 0.594 / 137.595 |
| Inertia.Net (JIT) | SPA | `POST /todos` | invalid | 16967 | 0.71 | 3.459 | 102 | 61 | 0.362 / 0.643 | 0.234 / 0.45 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | page | 932 | 14.394 | 57.57 | 2113 | 48 | 1.987 / 3.072 | 1.764 / 2.894 |
| Inertia.Net (JIT) | SPA | `/compute?n=20000` | json | 1051 | 13.564 | 44.503 | 1901 | 67 | 1.987 / 3.133 | 1.836 / 2.952 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | page | 922 | 15.275 | 56.441 | 2155 | 52 | 1.235 / 2.57 | 1.054 / 2.108 |
| Inertia.Net (JIT) | SPA | `/compute/parallel?n=20000` | json | 970 | 11.808 | 53.186 | 2054 | 57 | 1.285 / 2.622 | 1.097 / 2.328 |
| Inertia.Net (JIT, tuned) | SSR | `/` | page | 20193 | 0.738 | 1.987 | 69 | 92 | 0.341 / 0.459 | 0.297 / 0.643 |
| Inertia.Net (JIT, tuned) | SSR | `/` | json | 14815 | 1.034 | 2.374 | 113 | 107 | 0.392 / 0.538 | 0.362 / 0.45 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | page | 22805 | 0.643 | 1.8 | 62 | 86 | 0.328 / 0.441 | 0.258 / 0.321 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=25` | json | 17842 | 0.831 | 2.238 | 97 | 106 | 0.369 / 0.477 | 0.28 / 0.341 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | page | 21096 | 0.682 | 1.948 | 74 | 88 | 0.355 / 0.538 | 0.253 / 0.459 |
| Inertia.Net (JIT, tuned) | SSR | `/todos?perPage=100` | json | 18330 | 0.815 | 1.987 | 94 | 103 | 0.362 / 0.538 | 0.274 / 0.334 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | page | 51655 | 0.28 | 0.9 | 27 | 84 | 0.303 / 0.936 | 0.258 / 0.783 |
| Inertia.Net (JIT, tuned) | SSR | `/dashboard` | json | 38267 | 0.376 | 1.235 | 45 | 104 | 0.341 / 0.815 | 0.315 / 0.865 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | page | 53125 | 0.269 | 0.9 | 26 | 85 | 0.309 / 0.815 | 0.248 / 0.783 |
| Inertia.Net (JIT, tuned) | SSR | `/todos/new` | json | 38464 | 0.376 | 1.311 | 44 | 104 | 0.4 / 0.848 | 0.315 / 0.831 |
| Inertia.Net (JIT, tuned) | SPA | `/` | page | 21621 | 0.696 | 1.73 | 56 | 40 | 0.328 / 0.441 | 0.303 / 0.4 |
| Inertia.Net (JIT, tuned) | SPA | `/` | json | 14488 | 1.054 | 2.374 | 115 | 49 | 0.392 / 0.582 | 0.376 / 0.517 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | page | 24710 | 0.594 | 1.836 | 57 | 65 | 0.303 / 0.416 | 0.239 / 0.321 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=25` | json | 17793 | 0.848 | 2.282 | 98 | 87 | 0.392 / 0.594 | 0.291 / 0.392 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | page | 26892 | 0.548 | 1.567 | 53 | 66 | 0.303 / 0.527 | 0.229 / 0.45 |
| Inertia.Net (JIT, tuned) | SPA | `/todos?perPage=100` | json | 18582 | 0.815 | 1.836 | 93 | 85 | 0.362 / 0.45 | 0.274 / 0.517 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | page | 57000 | 0.248 | 0.815 | 23 | 61 | 0.28 / 0.738 | 0.253 / 0.882 |
| Inertia.Net (JIT, tuned) | SPA | `/dashboard` | json | 36998 | 0.4 | 1.26 | 46 | 85 | 0.334 / 0.753 | 0.315 / 0.831 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | page | 58839 | 0.244 | 0.768 | 23 | 40 | 0.285 / 0.936 | 0.239 / 0.724 |
| Inertia.Net (JIT, tuned) | SPA | `/todos/new` | json | 37265 | 0.4 | 1.013 | 45 | 51 | 0.416 / 0.955 | 0.315 / 0.936 |
| Inertia.Net (Native AOT) | SSR | `/` | page | 6531 | 2.422 | 4.301 | 275 | 48 | 0.655 / 0.936 | 0.477 / 1.013 |
| Inertia.Net (Native AOT) | SSR | `/` | json | 13020 | 1.164 | 2.728 | 137 | 53 | 0.477 / 0.643 | 0.416 / 0.527 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | page | 3558 | 4.387 | 6.782 | 474 | 61 | 0.865 / 1.119 | 0.738 / 1.013 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=25` | json | 7030 | 2.151 | 4.475 | 218 | 51 | 0.724 / 1.075 | 0.618 / 0.753 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | page | 2301 | 6.782 | 9.687 | 786 | 65 | 1.235 / 1.63 | 0.918 / 1.26 |
| Inertia.Net (Native AOT) | SSR | `/todos?perPage=100` | json | 6080 | 2.52 | 5.14 | 266 | 50 | 0.882 / 1.235 | 0.655 / 0.831 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | page | 10526 | 1.311 | 8.949 | 185 | 65 | 0.655 / 1.364 | 0.527 / 1.285 |
| Inertia.Net (Native AOT) | SSR | `/dashboard` | json | 20695 | 0.724 | 1.663 | 90 | 69 | 0.643 / 1.447 | 0.459 / 1.285 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | page | 14682 | 0.955 | 4.053 | 135 | 51 | 0.45 / 1.054 | 0.4 / 1.013 |
| Inertia.Net (Native AOT) | SSR | `/todos/new` | json | 35922 | 0.408 | 1.187 | 49 | 55 | 0.348 / 0.848 | 0.315 / 0.9 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | valid | 8579 | 1.663 | 4.387 | 142 | 37 | 0.724 / 1.476 | 0.618 / 10.28 |
| Inertia.Net (Native AOT) | SSR | `POST /todos` | invalid | 19917 | 0.71 | 2.194 | 82 | 38 | 0.334 / 0.783 | 0.285 / 0.432 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | page | 666 | 22.253 | 62.315 | 2995 | 53 | 2.622 / 4.134 | 2.328 / 3.744 |
| Inertia.Net (Native AOT) | SSR | `/compute?n=20000` | json | 713 | 21.389 | 52.143 | 2787 | 42 | 2.52 / 3.896 | 2.282 / 3.528 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | page | 653 | 17.897 | 59.896 | 3060 | 50 | 1.63 / 7.341 | 1.391 / 2.674 |
| Inertia.Net (Native AOT) | SSR | `/compute/parallel?n=20000` | json | 709 | 21.389 | 52.143 | 2786 | 45 | 1.598 / 6.918 | 1.337 / 2.57 |
| Inertia.Net (Native AOT) | SPA | `/` | page | 18586 | 0.815 | 2.027 | 75 | 21 | 0.416 / 0.594 | 0.348 / 0.441 |
| Inertia.Net (Native AOT) | SPA | `/` | json | 12814 | 1.187 | 2.782 | 138 | 30 | 0.517 / 0.696 | 0.408 / 0.487 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | page | 7770 | 1.948 | 4.134 | 170 | 27 | 0.753 / 1.141 | 0.582 / 0.815 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=25` | json | 6788 | 2.238 | 4.656 | 227 | 27 | 0.918 / 1.187 | 0.669 / 0.9 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | page | 6831 | 2.238 | 4.656 | 218 | 28 | 0.815 / 1.097 | 0.618 / 0.831 |
| Inertia.Net (Native AOT) | SPA | `/todos?perPage=100` | json | 6131 | 2.52 | 5.039 | 269 | 40 | 1.054 / 1.211 | 0.643 / 0.768 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | page | 27383 | 0.559 | 1.311 | 61 | 48 | 0.559 / 1.235 | 0.392 / 1.164 |
| Inertia.Net (Native AOT) | SPA | `/dashboard` | json | 20707 | 0.724 | 1.663 | 90 | 47 | 0.582 / 1.187 | 0.45 / 1.26 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | page | 54894 | 0.264 | 0.799 | 26 | 29 | 0.291 / 0.815 | 0.269 / 0.783 |
| Inertia.Net (Native AOT) | SPA | `/todos/new` | json | 34417 | 0.432 | 1.211 | 51 | 28 | 0.355 / 0.815 | 0.321 / 0.918 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | valid | 6125 | 1.696 | 15.581 | 141 | 27 | 0.783 / 12.285 | 0.571 / 55.334 |
| Inertia.Net (Native AOT) | SPA | `POST /todos` | invalid | 19292 | 0.753 | 2.108 | 86 | 26 | 0.321 / 0.724 | 0.269 / 0.384 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | page | 706 | 20.558 | 62.315 | 2801 | 26 | 2.422 / 4.844 | 2.238 / 3.528 |
| Inertia.Net (Native AOT) | SPA | `/compute?n=20000` | json | 716 | 21.389 | 51.12 | 2770 | 24 | 2.47 / 3.671 | 2.282 / 3.459 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | page | 692 | 20.155 | 67.452 | 2869 | 32 | 1.63 / 3.391 | 1.311 / 2.422 |
| Inertia.Net (Native AOT) | SPA | `/compute/parallel?n=20000` | json | 697 | 19.372 | 62.315 | 2856 | 24 | 1.567 / 2.838 | 1.364 / 2.782 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | page | 17226 | 0.882 | 2.067 | 91 | 39 | 0.369 / 0.477 | 0.321 / 0.441 |
| Inertia.Net (Native AOT, tuned) | SSR | `/` | json | 12630 | 1.211 | 2.782 | 136 | 48 | 0.408 / 0.582 | 0.4 / 0.507 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | page | 19417 | 0.768 | 1.948 | 79 | 39 | 0.369 / 0.571 | 0.269 / 0.355 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=25` | json | 15668 | 0.974 | 2.422 | 117 | 48 | 0.432 / 0.643 | 0.315 / 0.459 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | page | 19007 | 0.783 | 1.91 | 87 | 39 | 0.376 / 0.45 | 0.274 / 0.341 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos?perPage=100` | json | 16425 | 0.918 | 2.108 | 113 | 40 | 0.392 / 0.831 | 0.291 / 0.63 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | page | 47401 | 0.303 | 0.974 | 33 | 39 | 0.348 / 0.753 | 0.285 / 0.815 |
| Inertia.Net (Native AOT, tuned) | SSR | `/dashboard` | json | 33303 | 0.441 | 1.391 | 53 | 48 | 0.408 / 0.848 | 0.341 / 0.865 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | page | 47601 | 0.303 | 0.974 | 31 | 39 | 0.408 / 0.955 | 0.274 / 0.783 |
| Inertia.Net (Native AOT, tuned) | SSR | `/todos/new` | json | 34944 | 0.416 | 1.447 | 51 | 49 | 0.408 / 0.753 | 0.334 / 0.848 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | page | 19148 | 0.799 | 1.91 | 74 | 20 | 0.348 / 0.468 | 0.334 / 0.571 |
| Inertia.Net (Native AOT, tuned) | SPA | `/` | json | 13206 | 1.164 | 2.57 | 136 | 29 | 0.424 / 0.517 | 0.4 / 0.497 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | page | 23806 | 0.618 | 1.663 | 64 | 28 | 0.369 / 0.538 | 0.264 / 0.362 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=25` | json | 15950 | 0.955 | 2.328 | 113 | 27 | 0.416 / 0.63 | 0.303 / 0.424 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | page | 23879 | 0.63 | 1.567 | 65 | 29 | 0.341 / 0.538 | 0.248 / 0.309 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos?perPage=100` | json | 16879 | 0.9 | 2.108 | 110 | 29 | 0.384 / 0.63 | 0.303 / 0.416 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | page | 51454 | 0.291 | 0.799 | 28 | 30 | 0.334 / 0.865 | 0.285 / 0.831 |
| Inertia.Net (Native AOT, tuned) | SPA | `/dashboard` | json | 33881 | 0.432 | 1.364 | 52 | 26 | 0.384 / 0.848 | 0.341 / 0.865 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | page | 53852 | 0.269 | 0.815 | 26 | 29 | 0.392 / 0.848 | 0.274 / 0.865 |
| Inertia.Net (Native AOT, tuned) | SPA | `/todos/new` | json | 34866 | 0.424 | 1.235 | 51 | 28 | 0.416 / 0.865 | 0.328 / 0.783 |
| Next.js | SSR | `/` | page | 370 | 41.937 | 64.833 | 3651 | 178 | 4.475 / 9.311 | 3.599 / 15.275 |
| Next.js | SSR | `/` | json | 1747 | 7.791 | 20.558 | 716 | 181 | 1.013 / 1.663 | 0.682 / 1.097 |
| Next.js | SSR | `/todos?perPage=25` | page | 305 | 50.118 | 82.224 | 4785 | 184 | 4.387 / 10.078 | 4.053 / 34.403 |
| Next.js | SSR | `/todos?perPage=25` | json | 1292 | 11.577 | 26.073 | 957 | 191 | 1.164 / 1.63 | 0.974 / 3.391 |
| Next.js | SSR | `/todos?perPage=100` | page | 195 | 77.481 | 117.436 | 7681 | 196 | 6.649 / 13.835 | 328.859 / 518.578 |
| Next.js | SSR | `/todos?perPage=100` | json | 1009 | 14.976 | 33.067 | 1242 | 205 | 1.419 / 2.894 | 1.097 / 2.622 |
| Next.js | SSR | `/dashboard` | page | 481 | 31.159 | 67.452 | 3063 | 199 | 3.671 / 9.128 | 3.459 / 21.817 |
| Next.js | SSR | `/dashboard` | json | 2861 | 4.844 | 15.892 | 469 | 200 | 1.034 / 1.598 | 0.848 / 1.598 |
| Next.js | SSR | `/todos/new` | page | 510 | 29.949 | 55.334 | 2746 | 179 | 3.459 / 7.947 | 3.196 / 10.909 |
| Next.js | SSR | `POST /api/todos` | valid | 2017 | 6.918 | 18.62 | 651 | 171 | 0.936 / 5.789 | 0.882 / 6.918 |
| Next.js | SSR | `POST /api/todos` | invalid | 1935 | 6.782 | 19.76 | 687 | 174 | 0.955 / 1.567 | 0.559 / 1.013 |
| Next.js | SSR | `/compute?n=20000` | page | 107 | 143.154 | 208.548 | 11446 | 194 | 10.695 / 22.698 | 2847.272 / 5056.312 |
| Next.js | SSR | `/compute?n=20000` | json | 153 | 96.338 | 200.45 | 6886 | 183 | 7.197 / 9.128 | 1122.589 / 5473.115 |
| Next.js | SSR | `/compute/parallel?n=20000` | page | 145 | 104.28 | 167.728 | 13747 | 287 | 8.433 / 15.581 | 1635.4 / 2736.709 |
| Next.js | SSR | `/compute/parallel?n=20000` | json | 225 | 68.801 | 98.265 | 8828 | 295 | 4.941 / 8.949 | 4.475 / 47.227 |
| Next.js | SPA (nearest) | `/` | page | 2300 | 6.022 | 14.976 | 518 | 161 | 0.848 / 1.419 | 0.606 / 1.034 |
| Next.js | SPA (nearest) | `/` | json | 1805 | 7.488 | 20.155 | 700 | 158 | 0.882 / 1.311 | 0.682 / 0.918 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | page | 2660 | 5.348 | 12.782 | 438 | 167 | 0.936 / 1.836 | 0.548 / 0.993 |
| Next.js | SPA (nearest) | `/todos?perPage=25` | json | 1416 | 10.28 | 23.615 | 897 | 168 | 1.141 / 1.987 | 0.9 / 2.674 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | page | 2954 | 4.844 | 11.35 | 384 | 159 | 0.643 / 1.598 | 0.517 / 1.391 |
| Next.js | SPA (nearest) | `/todos?perPage=100` | json | 1211 | 12.285 | 28.222 | 1035 | 167 | 1.187 / 2.328 | 0.955 / 2.52 |
| Next.js | SPA (nearest) | `/dashboard` | page | 3260 | 4.387 | 10.909 | 350 | 157 | 0.815 / 1.235 | 0.571 / 1.054 |
| Next.js | SPA (nearest) | `/dashboard` | json | 2908 | 4.844 | 13.564 | 469 | 168 | 1.337 / 3.744 | 0.848 / 1.567 |
| Next.js | SPA (nearest) | `/todos/new` | page | 3416 | 4.134 | 10.28 | 332 | 149 | 0.669 / 1.034 | 0.548 / 1.013 |
| Next.js | SPA (nearest) | `POST /api/todos` | valid | 2176 | 6.391 | 16.534 | 601 | 167 | 0.9 / 3.459 | 0.799 / 3.072 |
| Next.js | SPA (nearest) | `POST /api/todos` | invalid | 2152 | 6.143 | 17.897 | 618 | 168 | 0.9 / 1.663 | 0.594 / 1.419 |
| Next.js | SPA (nearest) | `/compute?n=20000` | page | 2062 | 6.782 | 16.865 | 578 | 165 | 0.882 / 1.447 | 0.643 / 1.034 |
| Next.js | SPA (nearest) | `/compute?n=20000` | json | 155 | 94.449 | 200.45 | 6783 | 156 | 6.918 / 11.127 | 1078.998 / 5473.115 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | page | 2023 | 6.918 | 17.202 | 587 | 184 | 0.9 / 1.337 | 0.643 / 1.013 |
| Next.js | SPA (nearest) | `/compute/parallel?n=20000` | json | 233 | 66.13 | 98.265 | 8563 | 279 | 4.564 / 6.918 | 4.134 / 22.253 |
| Next.js (tuned) | SSR | `/` | page | 386 | 39.518 | 63.562 | 3553 | 178 | 3.744 / 8.774 | 3.459 / 11.808 |
| Next.js (tuned) | SSR | `/` | json | 1810 | 7.638 | 19.76 | 690 | 183 | 0.768 / 1.764 | 0.696 / 1.311 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | page | 304 | 50.118 | 79.031 | 4844 | 192 | 4.941 / 12.044 | 4.053 / 44.503 |
| Next.js (tuned) | SSR | `/todos?perPage=25` | json | 1695 | 8.105 | 20.558 | 776 | 191 | 0.993 / 3.459 | 0.696 / 1.63 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | page | 203 | 74.473 | 108.493 | 7377 | 200 | 6.143 / 13.298 | 30.548 / 124.624 |
| Next.js (tuned) | SSR | `/todos?perPage=100` | json | 1545 | 9.128 | 22.698 | 825 | 212 | 1.364 / 2.067 | 0.882 / 1.419 |
| Next.js (tuned) | SSR | `/dashboard` | page | 442 | 35.091 | 58.721 | 3315 | 185 | 3.671 / 8.774 | 3.391 / 11.127 |
| Next.js (tuned) | SSR | `/dashboard` | json | 1747 | 8.433 | 17.546 | 710 | 184 | 0.882 / 1.836 | 0.783 / 1.536 |
| Next.js (tuned) | SSR | `/todos/new` | page | 500 | 31.159 | 50.118 | 2841 | 177 | 3.819 / 8.433 | 3.26 / 11.35 |
| Next.js (tuned) | SPA (nearest) | `/` | page | 2302 | 6.143 | 14.976 | 515 | 158 | 0.682 / 1.034 | 0.643 / 1.63 |
| Next.js (tuned) | SPA (nearest) | `/` | json | 1795 | 7.638 | 19.76 | 712 | 155 | 0.918 / 1.447 | 0.669 / 0.993 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | page | 2811 | 5.039 | 12.531 | 413 | 162 | 0.724 / 1.164 | 0.517 / 0.799 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=25` | json | 1712 | 8.105 | 21.389 | 755 | 169 | 0.815 / 1.476 | 0.63 / 1.419 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | page | 2830 | 4.941 | 12.531 | 407 | 161 | 1.097 / 1.836 | 0.538 / 1.164 |
| Next.js (tuned) | SPA (nearest) | `/todos?perPage=100` | json | 1512 | 9.128 | 22.698 | 840 | 171 | 1.567 / 2.782 | 1.075 / 2.027 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | page | 3411 | 4.134 | 10.485 | 336 | 159 | 0.71 / 1.337 | 0.643 / 1.337 |
| Next.js (tuned) | SPA (nearest) | `/dashboard` | json | 1752 | 8.268 | 17.546 | 716 | 162 | 0.882 / 1.476 | 0.753 / 1.26 |
| Next.js (tuned) | SPA (nearest) | `/todos/new` | page | 3349 | 4.217 | 10.695 | 340 | 149 | 0.753 / 1.211 | 0.571 / 1.097 |
| Next.js (cluster) | SSR | `/compute?n=20000` | page | 149 | 108.493 | 216.973 | 13401 | 393 | 11.127 / 17.897 | 1122.589 / 1916.132 |
| Next.js (cluster) | SSR | `/compute?n=20000` | json | 272 | 59.896 | 134.897 | 7363 | 364 | 7.056 / 9.497 | 12.044 / 104.28 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | page | 118 | 127.117 | 239.556 | 16959 | 429 | 11.808 / 20.155 | 2033.415 / 4401.824 |
| Next.js (cluster) | SSR | `/compute/parallel?n=20000` | json | 201 | 77.481 | 129.659 | 9974 | 448 | 8.268 / 18.993 | 221.313 / 303.815 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | page | 2647 | 4.564 | 35.792 | 755 | 310 | 1.097 / 2.067 | 0.831 / 1.836 |
| Next.js (cluster) | SPA (nearest) | `/compute?n=20000` | json | 276 | 59.896 | 137.595 | 7242 | 312 | 7.056 / 9.497 | 9.497 / 64.833 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | page | 2593 | 4.564 | 35.792 | 770 | 328 | 1.075 / 2.57 | 0.815 / 1.836 |
| Next.js (cluster) | SPA (nearest) | `/compute/parallel?n=20000` | json | 205 | 75.962 | 117.436 | 9779 | 405 | 7.947 / 19.76 | 303.815 / 550.319 |
| TanStack Start | SSR | `/` | page | 1918 | 7.056 | 19.76 | 685 | 125 | 0.955 / 2.728 | 0.815 / 2.422 |
| TanStack Start | SSR | `/` | json | 5086 | 2.838 | 9.128 | 232 | 114 | 0.655 / 1.836 | 0.468 / 0.918 |
| TanStack Start | SSR | `/todos?perPage=25` | page | 1152 | 13.037 | 31.783 | 1165 | 127 | 1.285 / 2.52 | 1.164 / 2.782 |
| TanStack Start | SSR | `/todos?perPage=25` | json | 2548 | 5.789 | 13.037 | 471 | 123 | 0.955 / 1.8 | 0.71 / 2.422 |
| TanStack Start | SSR | `/todos?perPage=100` | page | 786 | 19.372 | 40.308 | 1655 | 132 | 1.63 / 2.47 | 1.364 / 3.973 |
| TanStack Start | SSR | `/todos?perPage=100` | json | 1983 | 7.638 | 16.21 | 624 | 131 | 0.9 / 1.948 | 0.71 / 1.567 |
| TanStack Start | SSR | `/dashboard` | page | 3788 | 3.671 | 10.078 | 353 | 129 | 0.865 / 1.567 | 0.815 / 1.476 |
| TanStack Start | SSR | `/dashboard` | json | 10833 | 1.285 | 5.243 | 120 | 126 | 0.682 / 1.476 | 0.582 / 1.364 |
| TanStack Start | SSR | `/todos/new` | page | 2626 | 5.14 | 13.298 | 498 | 123 | 0.696 / 1.141 | 0.606 / 1.075 |
| TanStack Start | SSR | `POST /api/todos` | valid | 5521 | 2.52 | 6.391 | 185 | 104 | 0.643 / 1.447 | 0.548 / 1.447 |
| TanStack Start | SSR | `POST /api/todos` | invalid | 12009 | 1.211 | 3.196 | 90 | 112 | 0.517 / 1.506 | 0.328 / 0.753 |
| TanStack Start | SSR | `/compute?n=20000` | page | 155 | 96.338 | 200.45 | 6832 | 110 | 6.918 / 8.105 | 1167.942 / 4764.676 |
| TanStack Start | SSR | `/compute?n=20000` | json | 171 | 87.257 | 177.994 | 6014 | 121 | 6.649 / 9.497 | 539.529 / 5056.312 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | page | 217 | 73.012 | 96.338 | 9198 | 229 | 4.749 / 7.197 | 4.749 / 52.143 |
| TanStack Start | SSR | `/compute/parallel?n=20000` | json | 256 | 61.094 | 79.031 | 7810 | 230 | 4.387 / 6.519 | 3.819 / 50.118 |
| TanStack Start | SPA | `/` | page | 2278 | 5.904 | 16.21 | 574 | 121 | 0.815 / 1.285 | 0.594 / 0.936 |
| TanStack Start | SPA | `/` | json | 5325 | 2.728 | 8.602 | 217 | 119 | 0.548 / 1.311 | 0.459 / 0.9 |
| TanStack Start | SPA | `/todos?perPage=25` | page | 2479 | 5.348 | 14.976 | 550 | 118 | 0.724 / 1.034 | 0.507 / 1.075 |
| TanStack Start | SPA | `/todos?perPage=25` | json | 2612 | 5.789 | 12.285 | 441 | 117 | 0.865 / 2.151 | 0.738 / 1.696 |
| TanStack Start | SPA | `/todos?perPage=100` | page | 2902 | 4.656 | 11.808 | 448 | 121 | 0.63 / 1.075 | 0.45 / 0.71 |
| TanStack Start | SPA | `/todos?perPage=100` | json | 2129 | 7.197 | 14.682 | 534 | 123 | 0.918 / 1.476 | 0.71 / 1.447 |
| TanStack Start | SPA | `/dashboard` | page | 3022 | 4.475 | 11.127 | 427 | 120 | 0.594 / 1.075 | 0.559 / 1.013 |
| TanStack Start | SPA | `/dashboard` | json | 11168 | 1.26 | 4.749 | 114 | 119 | 0.594 / 1.337 | 0.538 / 1.285 |
| TanStack Start | SPA | `/todos/new` | page | 3233 | 4.217 | 10.909 | 409 | 117 | 0.643 / 1.119 | 0.548 / 1.119 |
| TanStack Start | SPA | `POST /api/todos` | valid | 5787 | 2.47 | 4.941 | 181 | 107 | 0.993 / 2.328 | 0.738 / 12.044 |
| TanStack Start | SPA | `POST /api/todos` | invalid | 12011 | 1.211 | 3.133 | 90 | 112 | 0.606 / 1.211 | 0.362 / 0.974 |
| TanStack Start | SPA | `/compute?n=20000` | page | 2138 | 6.266 | 17.546 | 609 | 121 | 0.848 / 1.285 | 0.63 / 0.974 |
| TanStack Start | SPA | `/compute?n=20000` | json | 173 | 85.546 | 177.994 | 5909 | 120 | 6.519 / 7.341 | 561.326 / 5056.312 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | page | 2076 | 6.391 | 18.255 | 636 | 140 | 0.831 / 1.447 | 0.63 / 1.034 |
| TanStack Start | SPA | `/compute/parallel?n=20000` | json | 256 | 59.896 | 82.224 | 7798 | 237 | 4.301 / 6.918 | 3.896 / 13.835 |
| TanStack Start (tuned) | SSR | `/` | page | 4440 | 3.391 | 6.918 | 229 | 94 | 0.459 / 0.865 | 0.392 / 0.507 |
| TanStack Start (tuned) | SSR | `/` | json | 4995 | 3.011 | 6.143 | 201 | 93 | 0.477 / 0.669 | 0.424 / 0.527 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | page | 4715 | 3.196 | 6.782 | 218 | 102 | 0.487 / 0.882 | 0.362 / 0.538 |
| TanStack Start (tuned) | SSR | `/todos?perPage=25` | json | 5375 | 2.782 | 5.789 | 187 | 100 | 0.4 / 0.768 | 0.309 / 0.369 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | page | 3832 | 3.819 | 8.268 | 282 | 118 | 0.865 / 1.075 | 0.527 / 0.799 |
| TanStack Start (tuned) | SSR | `/todos?perPage=100` | json | 4830 | 3.072 | 6.391 | 209 | 110 | 0.753 / 0.918 | 0.45 / 0.618 |
| TanStack Start (tuned) | SSR | `/dashboard` | page | 11251 | 1.311 | 2.728 | 90 | 95 | 0.441 / 0.9 | 0.384 / 0.882 |
| TanStack Start (tuned) | SSR | `/dashboard` | json | 13990 | 1.054 | 2.194 | 72 | 94 | 0.408 / 0.848 | 0.384 / 0.865 |
| TanStack Start (tuned) | SSR | `/todos/new` | page | 12313 | 1.187 | 2.47 | 83 | 94 | 0.432 / 0.918 | 0.369 / 0.831 |
| TanStack Start (tuned) | SPA | `/` | page | 4409 | 3.459 | 7.056 | 230 | 93 | 0.459 / 0.768 | 0.4 / 0.517 |
| TanStack Start (tuned) | SPA | `/` | json | 4935 | 3.072 | 6.266 | 203 | 92 | 0.468 / 0.768 | 0.424 / 0.527 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | page | 5587 | 2.674 | 5.564 | 184 | 94 | 0.424 / 0.618 | 0.315 / 0.384 |
| TanStack Start (tuned) | SPA | `/todos?perPage=25` | json | 5499 | 2.728 | 5.675 | 183 | 95 | 0.582 / 0.753 | 0.362 / 0.548 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | page | 5704 | 2.57 | 5.564 | 181 | 95 | 0.738 / 1.075 | 0.432 / 0.606 |
| TanStack Start (tuned) | SPA | `/todos?perPage=100` | json | 4824 | 3.072 | 6.391 | 210 | 102 | 0.768 / 0.831 | 0.45 / 0.594 |
| TanStack Start (tuned) | SPA | `/dashboard` | page | 12115 | 1.211 | 2.52 | 84 | 95 | 0.408 / 0.9 | 0.376 / 0.9 |
| TanStack Start (tuned) | SPA | `/dashboard` | json | 14581 | 1.034 | 2.151 | 69 | 95 | 0.416 / 0.831 | 0.408 / 0.9 |
| TanStack Start (tuned) | SPA | `/todos/new` | page | 12352 | 1.187 | 2.47 | 82 | 93 | 0.441 / 0.955 | 0.362 / 0.815 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | page | 264 | 59.896 | 140.347 | 7542 | 249 | 7.488 / 10.695 | 9.311 / 23.152 |
| TanStack Start (cluster) | SSR | `/compute?n=20000` | json | 311 | 44.503 | 98.265 | 6426 | 253 | 6.782 / 8.433 | 9.128 / 20.155 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | page | 201 | 77.481 | 146.017 | 9944 | 337 | 7.947 / 10.695 | 17.897 / 158.053 |
| TanStack Start (cluster) | SSR | `/compute/parallel?n=20000` | json | 238 | 67.452 | 94.449 | 8423 | 346 | 7.341 / 9.881 | 8.774 / 18.62 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | page | 2404 | 4.387 | 35.091 | 831 | 239 | 0.993 / 1.285 | 0.738 / 1.419 |
| TanStack Start (cluster) | SPA | `/compute?n=20000` | json | 321 | 43.631 | 98.265 | 6223 | 246 | 6.782 / 7.197 | 8.949 / 30.548 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | page | 2480 | 4.301 | 37.238 | 806 | 244 | 0.955 / 2.194 | 0.918 / 2.782 |
| TanStack Start (cluster) | SPA | `/compute/parallel?n=20000` | json | 242 | 64.833 | 83.868 | 8249 | 326 | 7.197 / 10.078 | 9.497 / 19.76 |
| Nuxt | SSR | `/` | page | 923 | 14.682 | 33.067 | 1655 | 159 | 1.598 / 6.143 | 1.211 / 7.791 |
| Nuxt | SSR | `/` | json | 11398 | 1.337 | 4.475 | 92 | 154 | 0.408 / 0.815 | 0.369 / 0.548 |
| Nuxt | SSR | `/todos?perPage=25` | page | 707 | 20.969 | 39.518 | 2074 | 159 | 2.57 / 7.947 | 1.73 / 7.791 |
| Nuxt | SSR | `/todos?perPage=25` | json | 3572 | 4.564 | 7.197 | 300 | 160 | 1.075 / 1.567 | 0.643 / 1.211 |
| Nuxt | SSR | `/todos?perPage=100` | page | 615 | 24.569 | 43.631 | 2323 | 164 | 2.108 / 5.348 | 1.764 / 8.949 |
| Nuxt | SSR | `/todos?perPage=100` | json | 2607 | 5.675 | 11.35 | 407 | 163 | 0.865 / 1.663 | 0.682 / 0.955 |
| Nuxt | SSR | `/dashboard` | page | 1103 | 12.782 | 26.073 | 1315 | 143 | 1.285 / 5.039 | 1.211 / 6.782 |
| Nuxt | SSR | `/dashboard` | json | 17830 | 0.848 | 2.782 | 62 | 138 | 0.507 / 1.26 | 0.468 / 1.141 |
| Nuxt | SSR | `/todos/new` | page | 1548 | 8.602 | 23.615 | 1001 | 143 | 1.075 / 1.567 | 0.865 / 2.47 |
| Nuxt | SSR | `POST /api/todos` | valid | 4330 | 2.838 | 18.255 | 230 | 137 | 1.311 / 3.011 | 0.738 / 1.764 |
| Nuxt | SSR | `POST /api/todos` | invalid | 10537 | 1.235 | 6.782 | 122 | 135 | 0.753 / 0.955 | 0.355 / 0.724 |
| Nuxt | SSR | `/compute?n=20000` | page | 136 | 112.876 | 151.916 | 8374 | 148 | 7.638 / 10.28 | 1805.614 / 3081.978 |
| Nuxt | SSR | `/compute?n=20000` | json | 179 | 90.782 | 143.154 | 5680 | 146 | 6.143 / 7.341 | 528.95 / 1452.189 |
| Nuxt | SSR | `/compute/parallel?n=20000` | page | 193 | 79.031 | 124.624 | 10331 | 257 | 6.022 / 12.531 | 112.876 / 177.994 |
| Nuxt | SSR | `/compute/parallel?n=20000` | json | 271 | 57.57 | 74.473 | 7365 | 257 | 4.301 / 6.143 | 3.744 / 10.078 |
| Nuxt | SPA | `/` | page | 3473 | 4.301 | 11.35 | 359 | 132 | 0.696 / 1.536 | 0.606 / 1.164 |
| Nuxt | SPA | `/` | json | 11851 | 1.311 | 4.217 | 90 | 98 | 0.376 / 0.538 | 0.341 / 0.408 |
| Nuxt | SPA | `/todos?perPage=25` | page | 4502 | 3.459 | 9.128 | 283 | 133 | 0.538 / 0.738 | 0.408 / 0.606 |
| Nuxt | SPA | `/todos?perPage=25` | json | 3754 | 4.301 | 6.918 | 286 | 135 | 0.738 / 0.955 | 0.594 / 0.783 |
| Nuxt | SPA | `/todos?perPage=100` | page | 4650 | 3.325 | 9.128 | 276 | 133 | 0.571 / 0.974 | 0.392 / 0.768 |
| Nuxt | SPA | `/todos?perPage=100` | json | 2599 | 5.675 | 10.909 | 412 | 135 | 0.9 / 1.764 | 0.682 / 1.364 |
| Nuxt | SPA | `/dashboard` | page | 6532 | 2.282 | 7.197 | 204 | 133 | 0.594 / 1.075 | 0.548 / 1.034 |
| Nuxt | SPA | `/dashboard` | json | 18327 | 0.815 | 2.622 | 61 | 100 | 0.487 / 1.164 | 0.424 / 1.164 |
| Nuxt | SPA | `/todos/new` | page | 6849 | 2.108 | 7.056 | 200 | 101 | 0.669 / 1.211 | 0.538 / 1.097 |
| Nuxt | SPA | `POST /api/todos` | valid | 5027 | 2.728 | 8.774 | 230 | 134 | 1.337 / 117.436 | 0.669 / 1.211 |
| Nuxt | SPA | `POST /api/todos` | invalid | 10243 | 1.285 | 7.197 | 126 | 134 | 0.71 / 1.311 | 0.341 / 0.696 |
| Nuxt | SPA | `/compute?n=20000` | page | 3363 | 4.387 | 11.577 | 365 | 133 | 0.783 / 1.119 | 0.582 / 0.993 |
| Nuxt | SPA | `/compute?n=20000` | json | 182 | 90.782 | 137.595 | 5545 | 131 | 6.143 / 6.782 | 518.578 / 1481.233 |
| Nuxt | SPA | `/compute/parallel?n=20000` | page | 3326 | 4.564 | 11.35 | 367 | 143 | 0.799 / 2.027 | 0.643 / 1.119 |
| Nuxt | SPA | `/compute/parallel?n=20000` | json | 271 | 57.57 | 73.012 | 7378 | 226 | 4.053 / 6.143 | 3.671 / 6.782 |
| Nuxt (tuned) | SSR | `/` | page | 6917 | 1.948 | 5.455 | 152 | 131 | 0.468 / 0.918 | 0.4 / 0.606 |
| Nuxt (tuned) | SSR | `/` | json | 7236 | 2.108 | 5.243 | 147 | 101 | 0.432 / 0.724 | 0.408 / 0.497 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | page | 9334 | 1.391 | 4.656 | 119 | 135 | 0.459 / 0.955 | 0.321 / 0.655 |
| Nuxt (tuned) | SSR | `/todos?perPage=25` | json | 9102 | 1.447 | 4.475 | 121 | 101 | 0.582 / 0.783 | 0.328 / 0.468 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | page | 6518 | 2.151 | 5.904 | 168 | 134 | 0.815 / 1.285 | 0.527 / 1.164 |
| Nuxt (tuned) | SSR | `/todos?perPage=100` | json | 5014 | 2.838 | 7.197 | 209 | 115 | 0.865 / 2.782 | 0.594 / 1.187 |
| Nuxt (tuned) | SSR | `/dashboard` | page | 17436 | 0.815 | 3.011 | 66 | 132 | 0.441 / 1.119 | 0.376 / 0.9 |
| Nuxt (tuned) | SSR | `/dashboard` | json | 18307 | 0.831 | 2.894 | 64 | 105 | 0.441 / 1.013 | 0.369 / 0.865 |
| Nuxt (tuned) | SSR | `/todos/new` | page | 17383 | 0.783 | 3.072 | 67 | 131 | 0.441 / 0.974 | 0.369 / 0.865 |
| Nuxt (tuned) | SPA | `/` | page | 7506 | 1.987 | 5.14 | 143 | 130 | 0.432 / 0.606 | 0.408 / 0.497 |
| Nuxt (tuned) | SPA | `/` | json | 7270 | 2.151 | 5.039 | 146 | 99 | 0.459 / 0.618 | 0.416 / 0.507 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | page | 11746 | 1.364 | 4.053 | 96 | 131 | 0.4 / 0.548 | 0.334 / 0.517 |
| Nuxt (tuned) | SPA | `/todos?perPage=25` | json | 9392 | 1.391 | 4.475 | 117 | 100 | 0.4 / 0.487 | 0.348 / 0.548 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | page | 11633 | 1.364 | 4.217 | 98 | 130 | 0.669 / 0.882 | 0.309 / 0.606 |
| Nuxt (tuned) | SPA | `/todos?perPage=100` | json | 5213 | 2.782 | 6.782 | 201 | 114 | 0.696 / 1.419 | 0.416 / 0.918 |
| Nuxt (tuned) | SPA | `/dashboard` | page | 19104 | 0.799 | 2.952 | 62 | 130 | 0.416 / 1.013 | 0.376 / 0.955 |
| Nuxt (tuned) | SPA | `/dashboard` | json | 18270 | 0.831 | 2.894 | 64 | 100 | 0.408 / 0.848 | 0.376 / 0.918 |
| Nuxt (tuned) | SPA | `/todos/new` | page | 21340 | 0.768 | 1.598 | 46 | 93 | 0.441 / 0.955 | 0.355 / 0.9 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | page | 210 | 70.177 | 148.937 | 9508 | 305 | 7.947 / 11.35 | 16.534 / 127.117 |
| Nuxt (cluster) | SSR | `/compute?n=20000` | json | 337 | 47.227 | 75.962 | 5933 | 303 | 6.519 / 8.105 | 8.602 / 57.57 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | page | 171 | 96.338 | 185.185 | 11696 | 379 | 8.949 / 14.112 | 1215.127 / 1954.455 |
| Nuxt (cluster) | SSR | `/compute/parallel?n=20000` | json | 242 | 64.833 | 96.338 | 8267 | 367 | 7.341 / 8.774 | 8.268 / 16.865 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | page | 3973 | 2.894 | 26.594 | 504 | 245 | 0.882 / 1.91 | 0.753 / 1.506 |
| Nuxt (cluster) | SPA | `/compute?n=20000` | json | 332 | 38.743 | 98.265 | 6021 | 247 | 6.266 / 8.268 | 7.638 / 13.298 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | page | 4002 | 3.011 | 25.562 | 501 | 245 | 0.865 / 1.872 | 0.753 / 1.447 |
| Nuxt (cluster) | SPA | `/compute/parallel?n=20000` | json | 241 | 64.833 | 85.546 | 8306 | 319 | 7.197 / 8.602 | 7.488 / 12.782 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | page | 334 | 35.792 | 79.031 | 5971 | 178 | 4.749 / 6.782 | 3.819 / 5.675 |
| Laravel (Octane, FrankenPHP) | SSR | `/` | json | 716 | 20.155 | 59.896 | 2779 | 163 | 2.622 / 3.599 | 2.282 / 3.011 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | page | 286 | 67.452 | 85.546 | 6987 | 186 | 5.348 / 6.918 | 5.14 / 7.791 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=25` | json | 450 | 24.087 | 70.177 | 4407 | 185 | 3.528 / 4.749 | 3.26 / 4.564 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | page | 188 | 90.782 | 102.235 | 10638 | 188 | 7.488 / 10.28 | 7.947 / 11.577 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos?perPage=100` | json | 262 | 75.962 | 85.546 | 7627 | 189 | 5.455 / 6.649 | 4.941 / 6.782 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | page | 528 | 22.253 | 66.13 | 3782 | 184 | 3.011 / 3.459 | 2.838 / 3.325 |
| Laravel (Octane, FrankenPHP) | SSR | `/dashboard` | json | 1070 | 14.976 | 27.126 | 1830 | 211 | 1.73 / 2.194 | 1.63 / 2.108 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | page | 523 | 19.372 | 68.801 | 3815 | 214 | 3.26 / 4.387 | 2.728 / 3.391 |
| Laravel (Octane, FrankenPHP) | SSR | `/todos/new` | json | 1173 | 13.298 | 47.227 | 1690 | 211 | 2.151 / 2.728 | 1.506 / 2.027 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | valid | 796 | 15.892 | 54.249 | 2342 | 154 | 3.744 / 4.217 | 2.622 / 3.896 |
| Laravel (Octane, FrankenPHP) | SSR | `POST /todos` | invalid | 887 | 17.202 | 36.508 | 2221 | 150 | 3.26 / 4.134 | 2.282 / 3.196 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | page | 45 | 322.411 | 393.017 | 44057 | 178 | 30.548 / 41.114 | 4764.676 / 8295.416 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute?n=20000` | json | 50 | 303.815 | 370.349 | 40318 | 168 | 28.222 / 35.792 | 4579.658 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | page | 46 | 322.411 | 393.017 | 43691 | 180 | 29.949 / 40.308 | 4764.676 / 8295.416 |
| Laravel (Octane, FrankenPHP) | SSR | `/compute/parallel?n=20000` | json | 50 | 303.815 | 363.087 | 39844 | 159 | 27.126 / 38.743 | 4579.658 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | page | 593 | 23.152 | 66.13 | 3359 | 92 | 3.011 / 3.896 | 2.674 / 3.459 |
| Laravel (Octane, FrankenPHP) | SPA | `/` | json | 725 | 20.558 | 59.896 | 2718 | 89 | 2.52 / 3.391 | 2.238 / 2.952 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | page | 410 | 25.06 | 71.581 | 4875 | 105 | 4.475 / 5.348 | 3.599 / 5.039 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=25` | json | 449 | 23.152 | 68.801 | 4453 | 92 | 3.671 / 4.564 | 3.325 / 4.564 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | page | 242 | 77.481 | 90.782 | 8260 | 113 | 6.918 / 13.298 | 6.022 / 8.433 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos?perPage=100` | json | 260 | 74.473 | 87.257 | 7681 | 92 | 6.143 / 8.774 | 5.243 / 8.268 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | page | 859 | 16.534 | 57.57 | 2293 | 100 | 2.067 / 2.52 | 1.948 / 2.422 |
| Laravel (Octane, FrankenPHP) | SPA | `/dashboard` | json | 1075 | 14.976 | 26.073 | 1819 | 93 | 1.73 / 2.238 | 1.63 / 2.108 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | page | 983 | 15.892 | 54.249 | 2019 | 95 | 2.194 / 2.894 | 1.8 / 2.238 |
| Laravel (Octane, FrankenPHP) | SPA | `/todos/new` | json | 1191 | 13.298 | 26.594 | 1662 | 92 | 1.696 / 2.238 | 1.506 / 1.91 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | valid | 817 | 17.202 | 49.135 | 2233 | 99 | 3.896 / 4.941 | 2.57 / 3.528 |
| Laravel (Octane, FrankenPHP) | SPA | `POST /todos` | invalid | 842 | 17.546 | 54.249 | 2358 | 95 | 3.459 / 4.475 | 2.47 / 3.133 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | page | 48 | 309.892 | 393.017 | 41686 | 107 | 29.362 / 37.983 | 4671.251 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute?n=20000` | json | 50 | 309.892 | 363.087 | 40327 | 100 | 27.669 / 36.508 | 4579.658 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | page | 49 | 309.892 | 363.087 | 40753 | 107 | 26.594 / 35.091 | 4671.251 / 8132.761 |
| Laravel (Octane, FrankenPHP) | SPA | `/compute/parallel?n=20000` | json | 51 | 303.815 | 363.087 | 39545 | 101 | 26.594 / 34.403 | 4489.861 / 7973.295 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | page | 774 | 18.993 | 57.57 | 2571 | 153 | 2.238 / 3.072 | 2.108 / 2.838 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/` | json | 762 | 19.76 | 58.721 | 2609 | 143 | 2.282 / 3.196 | 2.194 / 2.838 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | page | 835 | 14.112 | 54.249 | 2379 | 149 | 1.987 / 2.374 | 1.73 / 2.282 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=25` | json | 854 | 14.112 | 54.249 | 2342 | 148 | 2.151 / 2.782 | 1.764 / 2.282 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | page | 863 | 13.298 | 55.334 | 2317 | 154 | 2.194 / 3.671 | 1.764 / 2.57 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos?perPage=100` | json | 868 | 13.835 | 54.249 | 2295 | 148 | 2.328 / 3.072 | 1.764 / 2.328 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | page | 1240 | 13.037 | 23.615 | 1594 | 153 | 1.536 / 1.948 | 1.447 / 1.91 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/dashboard` | json | 1202 | 13.564 | 24.569 | 1643 | 148 | 1.598 / 2.194 | 1.506 / 1.948 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | page | 1256 | 13.037 | 23.152 | 1576 | 151 | 1.598 / 2.067 | 1.447 / 1.872 |
| Laravel (Octane, FrankenPHP, tuned) | SSR | `/todos/new` | json | 1218 | 13.298 | 24.087 | 1623 | 147 | 1.948 / 2.47 | 1.506 / 1.948 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | page | 805 | 19.76 | 34.403 | 2457 | 92 | 2.194 / 2.894 | 2.108 / 2.728 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/` | json | 788 | 20.155 | 35.792 | 2513 | 89 | 2.328 / 3.391 | 2.194 / 2.894 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | page | 906 | 13.037 | 53.186 | 2200 | 96 | 1.948 / 2.52 | 1.663 / 2.194 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=25` | json | 910 | 13.564 | 54.249 | 2183 | 93 | 2.108 / 3.196 | 1.764 / 2.282 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | page | 907 | 13.037 | 53.186 | 2199 | 96 | 2.067 / 3.133 | 1.696 / 2.328 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos?perPage=100` | json | 882 | 13.835 | 54.249 | 2264 | 93 | 2.328 / 3.196 | 1.764 / 2.47 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | page | 1234 | 13.037 | 23.615 | 1599 | 96 | 1.567 / 2.027 | 1.476 / 1.836 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/dashboard` | json | 1198 | 13.564 | 24.087 | 1650 | 92 | 1.63 / 2.067 | 1.506 / 1.91 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | page | 1248 | 13.037 | 23.615 | 1581 | 90 | 1.598 / 2.238 | 1.447 / 1.872 |
| Laravel (Octane, FrankenPHP, tuned) | SPA | `/todos/new` | json | 1215 | 13.298 | 24.569 | 1628 | 90 | 1.764 / 2.422 | 1.506 / 1.91 |

## Multi-core scaling

| Framework | Route | CPUs | Req/s (16 connections) | p50 ms (1 connection) |
|---|---|---:|---:|---:|
| Inertia.Net (JIT) | `/compute?n=20000` | 1 | 498 | 1.948 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 1 | 665 | 1.013 |
| Inertia.Net (JIT) | `/compute?n=20000` | 2 | 1011 | 1.63 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 2 | 951 | 0.918 |
| Inertia.Net (JIT) | `/compute?n=20000` | 4 | 1654 | 1.63 |
| Inertia.Net (JIT) | `/compute/parallel?n=20000` | 4 | 1652 | 0.815 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 1 | 486 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 1 | 465 | 1.364 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 2 | 768 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 2 | 709 | 1.235 |
| Inertia.Net (Native AOT) | `/compute?n=20000` | 4 | 1216 | 2.151 |
| Inertia.Net (Native AOT) | `/compute/parallel?n=20000` | 4 | 1200 | 1.075 |
| Next.js | `/compute?n=20000` | 1 | 145 | 6.519 |
| Next.js | `/compute/parallel?n=20000` | 1 | 123 | 7.791 |
| Next.js | `/compute?n=20000` | 2 | 152 | 6.519 |
| Next.js | `/compute/parallel?n=20000` | 2 | 212 | 4.217 |
| Next.js | `/compute?n=20000` | 4 | 155 | 6.266 |
| Next.js | `/compute/parallel?n=20000` | 4 | 290 | 3.819 |
| Next.js (cluster) | `/compute?n=20000` | 1 | 145 | 6.519 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 1 | 131 | 7.197 |
| Next.js (cluster) | `/compute?n=20000` | 2 | 269 | 6.391 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 2 | 196 | 7.056 |
| Next.js (cluster) | `/compute?n=20000` | 4 | 335 | 6.391 |
| Next.js (cluster) | `/compute/parallel?n=20000` | 4 | 300 | 7.197 |
| TanStack Start | `/compute?n=20000` | 1 | 167 | 5.789 |
| TanStack Start | `/compute/parallel?n=20000` | 1 | 143 | 6.649 |
| TanStack Start | `/compute?n=20000` | 2 | 169 | 5.675 |
| TanStack Start | `/compute/parallel?n=20000` | 2 | 251 | 3.744 |
| TanStack Start | `/compute?n=20000` | 4 | 169 | 5.789 |
| TanStack Start | `/compute/parallel?n=20000` | 4 | 335 | 3.196 |
| TanStack Start (cluster) | `/compute?n=20000` | 1 | 168 | 5.789 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 1 | 145 | 6.649 |
| TanStack Start (cluster) | `/compute?n=20000` | 2 | 306 | 5.904 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 2 | 223 | 6.782 |
| TanStack Start (cluster) | `/compute?n=20000` | 4 | 381 | 5.904 |
| TanStack Start (cluster) | `/compute/parallel?n=20000` | 4 | 337 | 6.782 |
| Nuxt | `/compute?n=20000` | 1 | 170 | 5.789 |
| Nuxt | `/compute/parallel?n=20000` | 1 | 139 | 6.918 |
| Nuxt | `/compute?n=20000` | 2 | 179 | 5.789 |
| Nuxt | `/compute/parallel?n=20000` | 2 | 262 | 3.671 |
| Nuxt | `/compute?n=20000` | 4 | 179 | 5.675 |
| Nuxt | `/compute/parallel?n=20000` | 4 | 336 | 3.133 |
| Nuxt (cluster) | `/compute?n=20000` | 1 | 173 | 5.789 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 1 | 145 | 6.649 |
| Nuxt (cluster) | `/compute?n=20000` | 2 | 329 | 5.675 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 2 | 233 | 6.782 |
| Nuxt (cluster) | `/compute?n=20000` | 4 | 410 | 5.904 |
| Nuxt (cluster) | `/compute/parallel?n=20000` | 4 | 354 | 6.782 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 1 | 37 | 25.06 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 1 | 37 | 25.06 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 2 | 50 | 25.06 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 2 | 49 | 25.06 |
| Laravel (Octane, FrankenPHP) | `/compute?n=20000` | 4 | 98 | 25.06 |
| Laravel (Octane, FrankenPHP) | `/compute/parallel?n=20000` (sequential in PHP) | 4 | 95 | 25.06 |
