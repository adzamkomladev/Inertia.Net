# SSR throughput and memory by workload

## Home

Inertia.Net cells show **renders/s / peak MiB**. ¹ Laravel Rust shows **HTTP requests/s / peak MB** for its own home page. Its figures are repeated as a reference and use a different workload, machine and concurrency.

### React · Home

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 2,941 / 114.1 | 8,017 / 171.0 | 7,808 / 208.4 |
| QuickJS | Native AOT | 2,982 / 69.1 | 7,970 / 129.4 | 7,889 / 160.6 |
| Direct V8 | JIT | 41,299 / 207.2 | 105,277 / 269.2 | 106,193 / 318.9 |
| Direct V8 | Native AOT | 36,940 / 161.9 | 103,422 / 230.2 | 109,244 / 276.6 |
| ClearScript V8 | JIT | 28,477 / 263.3 | 69,680 / 335.5 | 64,797 / 415.3 |
| ClearScript V8 | Native AOT | 25,656 / 225.6 | 64,741 / 296.7 | 61,026 / 375.8 |
| Node | JIT | 13,209 / 270.0 | 19,952 / 578.7 | 16,894 / 1,193.0 |
| Node | Native AOT | 12,168 / 214.6 | 19,726 / 522.6 | 18,614 / 1,135.5 |
| Bun | JIT | 16,827 / 307.3 | 30,484 / 713.7 | 23,086 / 1,169.2 |
| Bun | Native AOT | 13,605 / 245.8 | 31,187 / 649.5 | 25,694 / 1,153.3 |
| Laravel Rust V8¹ | Rust | 12,069 / 98 MB | Unreported | 12,905 / 221 MB |

### Vue · Home

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 2,238 / 105.7 | 6,674 / 141.9 | 6,430 / 211.8 |
| QuickJS | Native AOT | 2,315 / 58.2 | 6,709 / 94.9 | 6,538 / 163.9 |
| Direct V8 | JIT | 11,926 / 240.0 | 21,096 / 571.2 | 20,484 / 1,053.5 |
| Direct V8 | Native AOT | 8,970 / 187.7 | 21,606 / 535.5 | 21,580 / 1,029.3 |
| ClearScript V8 | JIT | 5,653 / 249.8 | 15,552 / 464.3 | 14,051 / 861.1 |
| ClearScript V8 | Native AOT | 5,695 / 208.4 | 15,397 / 412.8 | 14,713 / 827.8 |
| Node | JIT | 3,709 / 291.9 | 8,044 / 844.2 | 7,807 / 1,737.6 |
| Node | Native AOT | 3,769 / 235.8 | 8,944 / 798.8 | 8,740 / 1,738.0 |
| Bun | JIT | 4,686 / 205.0 | 10,343 / 505.6 | 7,917 / 910.6 |
| Bun | Native AOT | 4,745 / 147.4 | 11,104 / 456.7 | 8,890 / 921.9 |
| Laravel Rust V8¹ | Rust | 4,971 / 124 MB | Unreported | 9,754 / 449 MB |

### Svelte · Home

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 10,644 / 161.8 | 32,214 / 172.0 | 34,850 / 189.5 |
| QuickJS | Native AOT | 11,230 / 113.2 | 33,845 / 123.9 | 34,815 / 139.5 |
| Direct V8 | JIT | 66,795 / 204.0 | 173,620 / 258.1 | 182,977 / 284.6 |
| Direct V8 | Native AOT | 63,926 / 156.3 | 173,173 / 219.6 | 181,825 / 245.2 |
| ClearScript V8 | JIT | 46,350 / 255.1 | 108,827 / 312.6 | 112,454 / 396.2 |
| ClearScript V8 | Native AOT | 38,067 / 216.4 | 97,408 / 280.9 | 103,540 / 359.6 |
| Node | JIT | 19,251 / 267.6 | 27,171 / 573.2 | 21,931 / 1,162.0 |
| Node | Native AOT | 14,161 / 212.9 | 28,099 / 519.8 | 23,389 / 1,107.4 |
| Bun | JIT | 21,150 / 234.5 | 42,688 / 427.3 | 41,602 / 815.4 |
| Bun | Native AOT | 15,562 / 177.9 | 46,070 / 377.1 | 44,948 / 758.1 |
| Laravel Rust V8¹ | Rust | 10,699 / 84 MB | Unreported | 14,355 / 142 MB |

## 25 rows

Inertia.Net cells show **renders/s / peak MiB**. ¹ Laravel Rust shows **HTTP requests/s / peak MB** for its own home page. Its figures are repeated as a reference and use a different workload, machine and concurrency.

### React · 25 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 204 / 84.3 | 505 / 101.6 | 504 / 129.2 |
| QuickJS | Native AOT | 203 / 40.3 | 504 / 57.4 | 505 / 83.9 |
| Direct V8 | JIT | 3,731 / 207.6 | 9,790 / 462.6 | 9,943 / 549.1 |
| Direct V8 | Native AOT | 3,786 / 162.2 | 9,651 / 415.9 | 9,769 / 503.1 |
| ClearScript V8 | JIT | 3,031 / 305.1 | 7,720 / 497.2 | 6,838 / 638.3 |
| ClearScript V8 | Native AOT | 3,070 / 268.5 | 7,495 / 462.5 | 7,190 / 585.2 |
| Node | JIT | 2,678 / 259.9 | 4,956 / 581.7 | 5,102 / 1,200.4 |
| Node | Native AOT | 2,632 / 208.0 | 5,345 / 524.5 | 5,851 / 1,140.6 |
| Bun | JIT | 2,558 / 251.9 | 5,134 / 525.6 | 4,449 / 970.9 |
| Bun | Native AOT | 2,586 / 199.0 | 5,417 / 470.5 | 5,166 / 947.7 |
| Laravel Rust V8¹ | Rust | 12,069 / 98 MB | Unreported | 12,905 / 221 MB |

### Vue · 25 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 518 / 125.1 | 1,399 / 265.3 | 1,294 / 499.5 |
| QuickJS | Native AOT | 518 / 81.3 | 1,386 / 217.8 | 1,312 / 460.2 |
| Direct V8 | JIT | 2,254 / 263.6 | 4,955 / 593.2 | 4,185 / 1,153.2 |
| Direct V8 | Native AOT | 2,265 / 209.4 | 4,830 / 551.7 | 4,674 / 1,098.5 |
| ClearScript V8 | JIT | 1,910 / 258.1 | 4,143 / 495.9 | 3,707 / 913.3 |
| ClearScript V8 | Native AOT | 1,869 / 215.6 | 4,108 / 452.5 | 3,753 / 871.6 |
| Node | JIT | 1,566 / 311.1 | 2,960 / 860.0 | 2,437 / 1,690.2 |
| Node | Native AOT | 1,585 / 256.3 | 3,206 / 858.1 | 3,088 / 1,736.4 |
| Bun | JIT | 1,687 / 222.0 | 2,884 / 495.2 | 1,820 / 1,033.2 |
| Bun | Native AOT | 1,732 / 162.5 | 3,273 / 474.2 | 2,225 / 994.3 |
| Laravel Rust V8¹ | Rust | 4,971 / 124 MB | Unreported | 9,754 / 449 MB |

### Svelte · 25 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 1,055 / 91.6 | 2,792 / 105.8 | 2,697 / 122.2 |
| QuickJS | Native AOT | 1,034 / 48.4 | 2,778 / 59.2 | 2,764 / 76.5 |
| Direct V8 | JIT | 4,557 / 156.8 | 12,237 / 265.8 | 11,904 / 315.5 |
| Direct V8 | Native AOT | 4,595 / 107.9 | 11,547 / 217.1 | 11,942 / 267.5 |
| ClearScript V8 | JIT | 3,591 / 211.1 | 9,159 / 321.1 | 8,516 / 383.7 |
| ClearScript V8 | Native AOT | 3,522 / 170.6 | 8,641 / 272.4 | 8,721 / 335.9 |
| Node | JIT | 2,552 / 207.2 | 5,043 / 525.1 | 4,877 / 1,079.6 |
| Node | Native AOT | 2,564 / 152.6 | 5,551 / 469.5 | 6,033 / 1,023.7 |
| Bun | JIT | 2,585 / 189.2 | 5,013 / 451.9 | 4,766 / 813.4 |
| Bun | Native AOT | 2,578 / 124.8 | 5,387 / 390.0 | 5,372 / 893.8 |
| Laravel Rust V8¹ | Rust | 10,699 / 84 MB | Unreported | 14,355 / 142 MB |

## 100 rows

Inertia.Net cells show **renders/s / peak MiB**. ¹ Laravel Rust shows **HTTP requests/s / peak MB** for its own home page. Its figures are repeated as a reference and use a different workload, machine and concurrency.

### React · 100 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 57 / 83.4 | 136 / 99.5 | 135 / 131.0 |
| QuickJS | Native AOT | 56 / 42.3 | 135 / 58.8 | 137 / 89.5 |
| Direct V8 | JIT | 1,015 / 182.2 | 2,710 / 411.2 | 2,578 / 834.1 |
| Direct V8 | Native AOT | 1,068 / 138.5 | 2,690 / 365.9 | 2,634 / 788.0 |
| ClearScript V8 | JIT | 825 / 248.1 | 2,082 / 501.2 | 1,915 / 974.1 |
| ClearScript V8 | Native AOT | 873 / 196.2 | 1,961 / 432.0 | 1,937 / 903.1 |
| Node | JIT | 894 / 237.8 | 1,939 / 657.9 | 1,742 / 1,411.8 |
| Node | Native AOT | 898 / 185.2 | 2,045 / 605.5 | 2,036 / 1,370.9 |
| Bun | JIT | 819 / 223.9 | 1,799 / 610.8 | 1,403 / 1,222.4 |
| Bun | Native AOT | 848 / 171.6 | 1,926 / 569.4 | 1,691 / 1,188.6 |
| Laravel Rust V8¹ | Rust | 12,069 / 98 MB | Unreported | 12,905 / 221 MB |

### Vue · 100 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 178 / 143.8 | 460 / 339.3 | 445 / 528.6 |
| QuickJS | Native AOT | 174 / 102.2 | 461 / 297.5 | 451 / 500.9 |
| Direct V8 | JIT | 796 / 245.0 | 1,533 / 627.3 | 1,296 / 1,137.8 |
| Direct V8 | Native AOT | 765 / 200.0 | 1,503 / 578.1 | 1,392 / 1,093.2 |
| ClearScript V8 | JIT | 673 / 247.6 | 1,337 / 500.4 | 1,139 / 974.8 |
| ClearScript V8 | Native AOT | 648 / 201.9 | 1,235 / 448.9 | 1,173 / 886.6 |
| Node | JIT | 632 / 342.8 | 1,134 / 903.4 | 839 / 1,741.6 |
| Node | Native AOT | 632 / 288.1 | 1,246 / 890.2 | 1,146 / 1,777.9 |
| Bun | JIT | 584 / 229.2 | 849 / 626.5 | 422 / 1,104.6 |
| Bun | Native AOT | 567 / 172.8 | 954 / 579.8 | 600 / 1,081.8 |
| Laravel Rust V8¹ | Rust | 4,971 / 124 MB | Unreported | 9,754 / 449 MB |

### Svelte · 100 rows

| Renderer | .NET host | 1 worker | 4 workers | 10 workers |
|---|---|---:|---:|---:|
| QuickJS | JIT | 631 / 88.1 | 1,666 / 108.5 | 1,669 / 126.9 |
| QuickJS | Native AOT | 637 / 42.8 | 1,654 / 61.5 | 1,664 / 80.4 |
| Direct V8 | JIT | 3,447 / 190.6 | 8,522 / 399.5 | 8,392 / 793.3 |
| Direct V8 | Native AOT | 3,405 / 142.2 | 7,828 / 350.0 | 7,744 / 739.4 |
| ClearScript V8 | JIT | 2,923 / 222.7 | 5,475 / 440.8 | 5,066 / 800.1 |
| ClearScript V8 | Native AOT | 2,730 / 178.7 | 4,892 / 388.5 | 4,792 / 666.3 |
| Node | JIT | 2,644 / 260.1 | 4,800 / 728.3 | 4,343 / 1,646.0 |
| Node | Native AOT | 2,607 / 205.6 | 4,923 / 675.0 | 4,821 / 1,603.9 |
| Bun | JIT | 2,544 / 235.7 | 4,684 / 572.1 | 4,112 / 1,192.4 |
| Bun | Native AOT | 2,442 / 179.2 | 4,641 / 516.5 | 4,513 / 1,109.2 |
| Laravel Rust V8¹ | Rust | 10,699 / 84 MB | Unreported | 14,355 / 142 MB |

## Earlier JIT checks

The local WSL runs and [initial single-runner test](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48118419373) used the 25-row page with the original three engines. These results are separate from the expanded run. Each cell shows median renders/s and median sampled peak RSS in MiB.

| Framework | Engine | WSL ×1 | WSL ×4 | GitHub ×1 | GitHub ×4 |
|---|---|---:|---:|---:|---:|
| React | QuickJS | 17.2 / 84.3 | 67.3 / 98.9 | 207.4 / 84.4 | 556.4 / 103.6 |
| React | Direct V8 | 235.1 / 127.1 | 562.9 / 159.5 | 3,199.0 / 189.0 | 8,148.6 / 400.1 |
| React | Node | 151.7 / 187.3 | 540.1 / 487.2 | 2,281.2 / 204.8 | 4,337.8 / 522.6 |
| Vue | QuickJS | 99.1 / 115.9 | 300.3 / 181.9 | 719.7 / 127.5 | 1,918.2 / 265.8 |
| Vue | Direct V8 | 599.8 / 219.2 | 1,305.5 / 483.4 | 3,195.4 / 257.4 | 7,014.3 / 608.1 |
| Vue | Node | 269.8 / 253.2 | 505.5 / 612.8 | 2,150.7 / 314.3 | 4,244.9 / 915.5 |
| Svelte | QuickJS | 105.3 / 83.0 | 562.6 / 93.6 | 1,399.4 / 95.3 | 3,770.8 / 107.9 |
| Svelte | Direct V8 | 487.0 / 118.1 | 2,718.2 / 175.7 | 6,695.3 / 156.6 | 17,463.6 / 266.3 |
| Svelte | Node | 168.3 / 182.5 | 684.8 / 462.8 | 3,566.7 / 209.5 | 7,253.4 / 536.6 |
