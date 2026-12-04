8 keep-alive connections, 3 s warmup, 8 s measured, 3 rounds; each round starts a fresh server process for every row, in table order. Server on CPUs 0-3. Medians across rounds.

| Build | Scenario | Response | Req/s | p50 ms | p95 ms | p99 ms | p99.9 ms | Server + SSR CPU per request | .NET RSS rest / peak | SSR RSS rest / peak | Allocated per request |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| JIT, server GC | Inertia visit (JSON), SSR on, 25 rows | 5,679 B | 5,519 | 0.85 | 4.39 | 9.88 | 23.15 | 226 µs | 83 / 98 MB | 79 / 79 MB | 9,186 B |
| JIT, server GC | SPA first load (HTML, SSR off), 25 rows | 5,962 B | 7,345 | 0.72 | 2.89 | 6.27 | 21.39 | 247 µs | 77 / 93 MB | 0 / 0 MB | 9,072 B |
| JIT, server GC | SSR first load, Node, 10 rows | 10,075 B | 1,109 | 4.47 | 18.99 | 56.44 | 171.08 | 2138 µs | 84 / 102 MB | 79 / 117 MB | 9,634 B |
| JIT, server GC | SSR first load, Node, 25 rows | 22,864 B | 783 | 6.78 | 24.09 | 70.18 | 154.95 | 2763 µs | 84 / 105 MB | 79 / 134 MB | 14,288 B |
| JIT, server GC | SSR first load, Node, 100 rows | 86,875 B | 490 | 14.11 | 29.36 | 62.32 | 132.25 | 5146 µs | 85 / 120 MB | 81 / 175 MB | 38,802 B |
| JIT, server GC | SSR first load, Bun, 25 rows | 22,864 B | 790 | 8.95 | 20.97 | 59.90 | 167.73 | 2855 µs | 84 / 107 MB | 53 / 113 MB | 14,370 B |
| JIT, server GC | Anonymous home, Node SSR + render cache | 1,542 B | 4,237 | 0.97 | 5.90 | 13.56 | 37.98 | 214 µs | 83 / 98 MB | 79 / 79 MB | 1,561 B |
| JIT, server GC | Node /render direct, 25 rows | 24,281 B | 1,274 | 4.56 | 15.89 | 31.16 | 57.57 | 668 µs | 83 / 85 MB | 79 / 169 MB | 4 B |
| JIT, server GC | Inertia visit (JSON), SSR on, 25 rows (A/A repeat) | 5,679 B | 3,305 | 1.21 | 7.06 | 16.21 | 66.13 | 223 µs | 84 / 98 MB | 78 / 78 MB | 9,192 B |

Server-rendered elements in <body>: `/` 36, `/todos?perPage=10` 314, `/todos?perPage=25` 719, `/todos?perPage=100` 2,744. SSR rows run SsrMode.Required with one managed SSR process on the server's CPUs; CPU and RSS columns add up the .NET server and its SSR child process. Allocated per request is the .NET server's allocations over the measured window.
