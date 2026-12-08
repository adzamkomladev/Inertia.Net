# HTTP measurements

[Method](README.md) · [All 324 rounds](rounds.csv) · [Summary CSV](summary.csv)

Three rounds per cell. All .NET memory columns are MiB. Extra peak compares each median peak with SSR off for the same runner and .NET mode. The [Laravel Rust author](https://github.com/laravel/rust-framework/pull/838) reported MB on a different machine. Dashes mark unavailable values.

## Vue · 1 worker

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.5 | 115.5 | 115.5 | — | 127,449 | 1.0 |
| Native AOT | QuickJS | 42.5 | 103.1 | 128.0 | +12.5 | 1,968 | 40.79 |
| Native AOT | ClearScript | 123.6 | 281.5 | 281.5 | +166.0 | 7,334 | 19.16 |
| Native AOT | V8 default | 53.9 | 257.2 | 262.1 | +146.6 | 13,290 | 16.03 |
| Native AOT | V8 128 | 53.9 | 185.9 | 187.7 | +72.2 | 13,343 | 16.5 |
| Native AOT | V8 compact | 53.8 | 181.5 | 184.0 | +68.5 | 12,881 | 14.96 |
| JIT | SSR off | 70.9 | 165.9 | 166.2 | — | 126,827 | 1.09 |
| JIT | QuickJS | 77.9 | 151.3 | 182.8 | +16.6 | 1,961 | 41.28 |
| JIT | ClearScript | 148.9 | 328.7 | 329.2 | +163.0 | 9,753 | 17.65 |
| JIT | V8 default | 88.8 | 305.7 | 315.6 | +149.4 | 14,099 | 16.82 |
| JIT | V8 128 | 89.0 | 234.6 | 240.4 | +74.2 | 14,158 | 16.14 |
| JIT | V8 compact | 88.9 | 230.7 | 236.5 | +70.3 | 13,447 | 14.8 |
| Laravel Rust | V8 | — | — | 124 MB | — | 4,971 | 78 |

## Vue · 4 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.7 | 59.6 | 59.6 | — | 104,096 | 1.3 |
| Native AOT | QuickJS | 49.9 | 109.3 | 109.3 | +49.7 | 5,105 | 19.66 |
| Native AOT | ClearScript | 131.0 | 418.9 | 420.2 | +360.6 | 12,552 | 12.55 |
| Native AOT | V8 default | 61.5 | 541.0 | 548.1 | +488.5 | 18,016 | 11.14 |
| Native AOT | V8 128 | 61.6 | 259.4 | 262.0 | +202.4 | 17,682 | 7.68 |
| Native AOT | V8 compact | 61.5 | 242.0 | 244.4 | +184.8 | 17,475 | 7.11 |
| JIT | SSR off | 70.9 | 110.0 | 110.4 | — | 105,706 | 1.39 |
| JIT | QuickJS | 85.3 | 162.4 | 162.5 | +52.1 | 4,919 | 20.66 |
| JIT | ClearScript | 165.2 | 485.8 | 486.8 | +376.4 | 12,511 | 12.79 |
| JIT | V8 default | 96.4 | 570.8 | 587.6 | +477.2 | 17,605 | 11.51 |
| JIT | V8 128 | 96.6 | 308.3 | 313.6 | +203.2 | 17,673 | 8.28 |
| JIT | V8 compact | 96.4 | 296.1 | 298.6 | +188.2 | 17,197 | 8.14 |
| Laravel Rust | Unpublished | — | — | — | — | — | — |

## Vue · 10 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.7 | 115.5 | 115.5 | — | 171,786 | 0.85 |
| Native AOT | QuickJS | 64.5 | 234.2 | 234.4 | +118.9 | 7,413 | 15.0 |
| Native AOT | ClearScript | 168.8 | 896.4 | 911.9 | +796.4 | 21,545 | 8.97 |
| Native AOT | V8 default | 76.7 | 1225.1 | 1231.3 | +1115.8 | 32,181 | 6.62 |
| Native AOT | V8 128 | 76.8 | 568.1 | 570.7 | +455.2 | 32,152 | 5.49 |
| Native AOT | V8 compact | 76.7 | 525.9 | 535.4 | +419.9 | 31,563 | 5.19 |
| JIT | SSR off | 70.8 | 165.9 | 166.2 | — | 172,309 | 0.78 |
| JIT | QuickJS | 100.1 | 287.4 | 288.3 | +122.1 | 6,865 | 16.99 |
| JIT | ClearScript | 195.1 | 957.2 | 970.1 | +803.9 | 22,357 | 9.56 |
| JIT | V8 default | 111.8 | 1237.2 | 1274.3 | +1108.1 | 30,653 | 6.91 |
| JIT | V8 128 | 111.6 | 609.8 | 615.4 | +449.2 | 31,615 | 6.01 |
| JIT | V8 compact | 111.7 | 577.2 | 581.3 | +415.1 | 30,649 | 5.92 |
| Laravel Rust | V8 | — | — | 449 MB | — | 9,754 | 36 |

## React · 1 worker

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.5 | 51.4 | 51.4 | — | 136,913 | 0.87 |
| Native AOT | QuickJS | 44.8 | 60.4 | 60.4 | +9.0 | 3,278 | 25.08 |
| Native AOT | ClearScript | 124.4 | 172.6 | 185.4 | +134.0 | 23,128 | 4.7 |
| Native AOT | V8 default | 54.0 | 99.0 | 99.1 | +47.7 | 35,316 | 3.26 |
| Native AOT | V8 128 | 54.1 | 90.9 | 91.0 | +39.6 | 37,102 | 3.18 |
| Native AOT | V8 compact | 54.1 | 87.0 | 87.1 | +35.7 | 36,588 | 3.13 |
| JIT | SSR off | 70.9 | 101.8 | 102.0 | — | 136,047 | 1.13 |
| JIT | QuickJS | 79.6 | 113.6 | 113.6 | +11.6 | 3,228 | 28.59 |
| JIT | ClearScript | 149.6 | 214.9 | 227.7 | +125.7 | 24,896 | 4.37 |
| JIT | V8 default | 89.0 | 146.2 | 153.4 | +51.4 | 37,113 | 3.19 |
| JIT | V8 128 | 89.1 | 138.2 | 145.1 | +43.1 | 36,455 | 3.18 |
| JIT | V8 compact | 89.0 | 134.1 | 140.8 | +38.8 | 38,753 | 3.05 |
| Laravel Rust | V8 | — | — | 98 MB | — | 12,069 | 20 |

## React · 4 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.7 | 59.6 | 59.6 | — | 113,462 | 1.24 |
| Native AOT | QuickJS | 54.6 | 83.0 | 83.1 | +23.5 | 4,874 | 16.03 |
| Native AOT | ClearScript | 143.3 | 222.1 | 228.0 | +168.4 | 20,700 | 5.77 |
| Native AOT | V8 default | 61.3 | 132.9 | 133.0 | +73.4 | 32,579 | 3.17 |
| Native AOT | V8 128 | 61.3 | 132.9 | 133.0 | +73.4 | 32,636 | 3.2 |
| Native AOT | V8 compact | 61.3 | 116.6 | 116.8 | +57.2 | 32,428 | 3.26 |
| JIT | SSR off | 70.9 | 109.9 | 110.1 | — | 114,166 | 1.17 |
| JIT | QuickJS | 89.2 | 136.1 | 136.1 | +26.0 | 4,712 | 17.93 |
| JIT | ClearScript | 168.3 | 270.2 | 284.4 | +174.3 | 21,540 | 5.47 |
| JIT | V8 default | 96.3 | 181.1 | 187.1 | +77.0 | 33,387 | 4.25 |
| JIT | V8 128 | 96.4 | 183.3 | 187.2 | +77.1 | 32,973 | 4.32 |
| JIT | V8 compact | 96.3 | 166.1 | 171.8 | +61.7 | 32,883 | 4.15 |
| Laravel Rust | Unpublished | — | — | — | — | — | — |

## React · 10 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.6 | 115.4 | 115.5 | — | 178,479 | 0.86 |
| Native AOT | QuickJS | 73.9 | 168.5 | 168.7 | +53.2 | 7,212 | 13.86 |
| Native AOT | ClearScript | 184.8 | 375.8 | 393.2 | +277.7 | 39,738 | 3.57 |
| Native AOT | V8 default | 75.5 | 257.8 | 258.0 | +142.5 | 60,223 | 2.32 |
| Native AOT | V8 128 | 75.5 | 258.0 | 258.4 | +142.9 | 59,833 | 2.42 |
| Native AOT | V8 compact | 75.5 | 217.0 | 218.5 | +103.0 | 60,000 | 2.3 |
| JIT | SSR off | 70.9 | 165.8 | 166.2 | — | 178,188 | 0.68 |
| JIT | QuickJS | 108.6 | 221.8 | 222.2 | +56.0 | 7,104 | 14.15 |
| JIT | ClearScript | 205.4 | 426.1 | 441.5 | +275.3 | 41,336 | 3.54 |
| JIT | V8 default | 110.6 | 305.8 | 312.2 | +146.0 | 60,757 | 2.47 |
| JIT | V8 128 | 110.7 | 306.0 | 311.8 | +145.6 | 60,896 | 2.48 |
| JIT | V8 compact | 110.5 | 265.6 | 272.3 | +106.1 | 60,037 | 2.39 |
| Laravel Rust | V8 | — | — | 221 MB | — | 12,905 | 26 |

## Svelte · 1 worker

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.7 | 115.6 | 115.6 | — | 172,146 | 0.97 |
| Native AOT | QuickJS | 41.1 | 119.5 | 119.5 | +3.9 | 9,687 | 8.45 |
| Native AOT | ClearScript | 121.6 | 221.4 | 232.4 | +116.8 | 32,280 | 2.73 |
| Native AOT | V8 default | 53.4 | 152.8 | 153.8 | +38.2 | 52,842 | 1.71 |
| Native AOT | V8 128 | 53.3 | 152.8 | 153.8 | +38.2 | 52,392 | 1.85 |
| Native AOT | V8 compact | 53.4 | 148.8 | 149.7 | +34.1 | 52,166 | 1.78 |
| JIT | SSR off | 71.1 | 166.0 | 166.4 | — | 177,130 | 0.71 |
| JIT | QuickJS | 75.8 | 174.3 | 174.4 | +8.0 | 9,751 | 8.43 |
| JIT | ClearScript | 147.2 | 270.1 | 283.6 | +117.2 | 34,208 | 2.93 |
| JIT | V8 default | 88.3 | 202.2 | 208.8 | +42.4 | 52,147 | 2.04 |
| JIT | V8 128 | 88.1 | 208.2 | 209.7 | +43.3 | 52,386 | 2.06 |
| JIT | V8 compact | 88.3 | 204.4 | 205.9 | +39.5 | 52,269 | 1.99 |
| Laravel Rust | V8 | — | — | 84 MB | — | 10,699 | 25 |

## Svelte · 4 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.7 | 115.6 | 115.6 | — | 144,670 | 0.97 |
| Native AOT | QuickJS | 45.9 | 126.7 | 126.7 | +11.1 | 21,648 | 4.07 |
| Native AOT | ClearScript | 133.3 | 271.4 | 275.4 | +159.8 | 48,572 | 2.72 |
| Native AOT | V8 default | 59.4 | 169.0 | 186.1 | +70.5 | 66,910 | 1.58 |
| Native AOT | V8 128 | 59.5 | 169.0 | 185.9 | +70.3 | 66,914 | 1.59 |
| Native AOT | V8 compact | 59.4 | 169.1 | 170.0 | +54.4 | 67,576 | 1.57 |
| JIT | SSR off | 71.1 | 165.9 | 166.1 | — | 144,698 | 0.94 |
| JIT | QuickJS | 80.7 | 181.3 | 181.8 | +15.7 | 21,961 | 4.54 |
| JIT | ClearScript | 158.7 | 314.0 | 319.0 | +152.9 | 54,355 | 2.68 |
| JIT | V8 default | 94.4 | 224.4 | 235.5 | +69.4 | 70,402 | 1.82 |
| JIT | V8 128 | 94.4 | 224.3 | 235.4 | +69.3 | 70,843 | 1.76 |
| JIT | V8 compact | 94.4 | 217.9 | 224.8 | +58.7 | 70,066 | 1.73 |
| Laravel Rust | Unpublished | — | — | — | — | — | — |

## Svelte · 10 workers

| Host | Engine | Ready | Typical | Peak | Extra peak | Req/s | p99 ms |
|---|---|---:|---:|---:|---:|---:|---:|
| Native AOT | SSR off | 36.5 | 51.2 | 51.2 | — | 75,686 | 1.46 |
| Native AOT | QuickJS | 55.3 | 75.8 | 76.2 | +25.0 | 16,958 | 7.04 |
| Native AOT | ClearScript | 155.1 | 284.6 | 298.2 | +247.0 | 23,094 | 5.9 |
| Native AOT | V8 default | 71.6 | 144.8 | 146.2 | +95.0 | 35,265 | 4.19 |
| Native AOT | V8 128 | 71.5 | 144.8 | 146.0 | +94.8 | 34,900 | 4.23 |
| Native AOT | V8 compact | 71.6 | 144.7 | 146.2 | +95.0 | 34,960 | 4.19 |
| JIT | SSR off | 70.8 | 101.6 | 101.7 | — | 77,474 | 1.82 |
| JIT | QuickJS | 90.0 | 129.9 | 130.0 | +28.3 | 16,519 | 7.84 |
| JIT | ClearScript | 181.5 | 329.3 | 343.0 | +241.3 | 23,901 | 6.23 |
| JIT | V8 default | 106.4 | 194.4 | 200.9 | +99.2 | 35,253 | 4.82 |
| JIT | V8 128 | 106.7 | 196.2 | 200.5 | +98.8 | 35,966 | 4.57 |
| JIT | V8 compact | 106.4 | 193.9 | 201.0 | +99.3 | 35,570 | 4.74 |
| Laravel Rust | V8 | — | — | 142 MB | — | 14,355 | 27 |
