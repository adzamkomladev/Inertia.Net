# SSR memory at a matched request rate

[Dashboard](../native-v8-results/comparison.html) · [Summary CSV](matched-http-summary.csv) · [Raw rounds](matched-http.csv) · [Runner and commit details](matched-http-runners.csv)

Each framework and page used one GitHub-hosted Ubuntu runner with all three worker counts on that runner. Home used 100 requests/s. The 25- and 100-row pages used 30 requests/s. The tables use the median of three fresh runs. Successful responses passed status and size checks, with exact golden SSR content checked on every render.

The bare host writes the same client shell as the SSR-off control. The precomputed control sends verified HTML through the SSR gateway. This estimates the incremental memory and managed allocations of the path at equal offered load.

The Vue Home table below shows the one-worker results. These V8 rows use the benchmark prototype. The [package comparison](preview.md) measures the normal .NET host separately.

| Host | Renderer | Ready MiB | Typical MiB | Peak MiB | Extra peak MiB | Managed bytes/req |
|---|---|---:|---:|---:|---:|---:|
| Native AOT | Bare Kestrel | 29.1 | 31.8 | 32.2 | -7.1 | 1,495 |
| Native AOT | Inertia SSR off | 36.5 | 38.9 | 39.3 | +0.0 | 1,502 |
| Native AOT | Precomputed SSR via gateway | 36.5 | 39.2 | 39.8 | +0.5 | 1,862 |
| Native AOT | QuickJS | 42.3 | 53.3 | 56.5 | +17.2 | 3,351 |
| Native AOT | ClearScript | 123.5 | 162.0 | 167.0 | +127.7 | 8,778 |
| Native AOT | V8 default | 53.9 | 75.9 | 88.5 | +49.2 | 3,123 |
| Native AOT | V8 128 | 53.9 | 76.1 | 85.2 | +45.9 | 3,123 |
| Native AOT | V8 compact | 53.9 | 72.1 | 81.5 | +42.2 | 3,122 |
| Native AOT | Node | 107.9 | 144.9 | 158.3 | +119.0 | 7,157 |
| Native AOT | Bun | 86.5 | 108.3 | 114.9 | +75.6 | 6,989 |
| JIT | Bare Kestrel | 54.8 | 72.5 | 72.8 | -16.9 | 1,453 |
| JIT | Inertia SSR off | 73.4 | 89.4 | 89.7 | +0.0 | 1,452 |
| JIT | Precomputed SSR via gateway | 73.2 | 90.3 | 90.7 | +1.0 | 1,818 |
| JIT | QuickJS | 80.1 | 104.6 | 107.8 | +18.1 | 3,306 |
| JIT | ClearScript | 151.2 | 206.6 | 212.4 | +122.7 | 8,666 |
| JIT | V8 default | 91.0 | 122.7 | 133.0 | +43.3 | 3,081 |
| JIT | V8 128 | 90.9 | 122.5 | 129.3 | +39.6 | 3,081 |
| JIT | V8 compact | 91.0 | 120.7 | 125.9 | +36.2 | 3,084 |
| JIT | Node | 147.8 | 203.9 | 217.0 | +127.3 | 7,119 |
| JIT | Bun | 129.3 | 167.4 | 173.3 | +83.6 | 6,915 |

Ready memory is sampled before the first request. Extra peak is the difference between the renderer and SSR-off median peaks on that runner. The measurements include child-process RSS for Node and Bun. Managed allocation counts cover the .NET host, while RSS includes native memory, code and the sidecars. These are short runs with fixed fixtures and each engine's default garbage collection behavior.

For one Vue worker, Native AOT reduced the SSR-off peak from 89.7 to 39.3 MiB. Passing precomputed HTML through the gateway added 0.5 MiB of peak RSS and about 360 managed bytes per request in Native AOT. Rendering through V8 128 added 45.9 MiB of peak RSS over SSR off and about 1,621 managed bytes per request. QuickJS added 17.2 MiB and ClearScript added 127.7 MiB. The extra RSS includes runtime startup and native memory as well as the cost of rendering.

Across the 54 framework, page, worker and host combinations, QuickJS had the lowest peak RSS among renderers in 51 cases. Compact V8 led the other three. On Vue with 100 todos at 30 requests/s, one Native AOT worker added 61.0 MiB with QuickJS and 53.0 MiB with V8 128. The precomputed gateway control ranged from 0.7 MiB below to 1.8 MiB above SSR off across all 54 cases. Measure the actual page before choosing an engine.

ClearScript Native AOT shutdown failures only retried after a complete timed run with valid responses. Each retry used a fresh host and is recorded in the later jobs. Production uses of ClearScript Native AOT remain experimental.
