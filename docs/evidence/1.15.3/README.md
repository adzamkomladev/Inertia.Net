# Inertia.Net 1.15.3 measurements

The comparison point is [1.15.2](https://github.com/adzamkomladev/Inertia.Net/commit/68077d28fae4d86b8e94091de0cd47cf54d49624). Measurements used a shared Linux x64 host, .NET SDK 11.0.101 and the net10.0 Release binaries on 10.0.16.

## Allocation per call

| Fixture | 1.15.2 bytes | 1.15.3 bytes |
|---|---:|---:|
| Ordinary middleware above endpoint | 24 | 0 |
| Inertia middleware above endpoint | 80 | 56 |
| 32 dotted fields | 5,656 | 4,480 |
| Same fields, already nested | 184 | 184 |
| One invalid field, filtered | 2,192 | 784 |
| 20 invalid fields, filtered | 18,032 | 6,184 |
| 100 invalid fields, filtered | 85,024 | 29,224 |

These are warmed current-thread allocation counts on synchronous completions with prebuilt inputs. The candidate results were identical across seven blocks in each of three processes. The middleware fixture reused a context with an empty endpoint. Both forms of the 32-field page emitted 611 bytes. The validation fixture constructs a Precognition result from `Items[i].Email` errors with a generated Web schema and selects `items.0.email`. It excludes binding, running the validator and writing the response.

To check the response controls and measure validation on the current checkout:

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror
b=tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll
dotnet "$b" --hot-check
dotnet "$b" --props-probe check
dotnet "$b" --perf-review pagebytes
dotnet "$b" --perf-review validation 5
dotnet "$b" --perf-review page dotted 12
```

The first three outputs were identical between versions. The in-tree timing probes count process-wide allocation and can include unrelated work.

## Remote reads

Use disposable stores. The `reads` probe writes test entries. It alternates the original and combined operations, warms 20 pairs and measures 200 pairs per row. The dependency case uses four initialized groups. The SSR cases use a missing key or a 16 KiB value. A local TCP proxy delayed each server-to-client chunk by 2 ms. Real elapsed times include scheduling, store overhead and any extra chunks.

```sh
dotnet "$b" --perf-store redis "$REDIS_URL" reads
dotnet "$b" --perf-store pg "$POSTGRES_URL" reads
```

| Store and operation | Original p50 / p95 (ms) | Combined p50 / p95 (ms) |
|---|---:|---:|
| Redis dependencies | 25.92 / 56.29 | 5.95 / 15.66 |
| PostgreSQL dependencies | 13.43 / 16.99 | 3.38 / 4.28 |
| Redis SSR miss | 8.29 / 21.90 | 4.14 / 11.03 |
| PostgreSQL SSR miss | 6.61 / 8.22 | 3.35 / 4.40 |
| Redis SSR hit | 3.62 / 5.60 | 3.56 / 5.44 |
| PostgreSQL SSR hit | 3.36 / 5.64 | 3.36 / 5.60 |
| Redis SSR refresh | 6.91 / 8.89 | 3.53 / 4.92 |
| PostgreSQL SSR refresh | 6.71 / 8.60 | 3.46 / 5.72 |

These are store calls. The initial lookup on a hit already takes one trip. Combined reads can do extra work on every hit. Compare hit-heavy and miss-heavy pages separately before enabling `Ssr.Cache.CombineReads`. It remains off by default.

## PostgreSQL Live with a local cache

Each instance had a local transport and `AddInertiaLocalCache()` on the same PostgreSQL 18 backplane. A publisher sent 40 numbered events, alternating 64 KiB values with small inline updates. PostgreSQL statement logs counted `SELECT body` queries for the 20 stored events.

| Instances | 1.15.2 queries | 1.15.3 queries |
|---:|---:|---:|
| 1 | 40 | 20 |
| 2 | 80 | 40 |
| 8 | 320 | 160 |

Each instance received the 40 events in order, including their values. A separate rolled-back publish produced no delivery. The instances were independent service providers in one process. This measures database work; browser fan-out and network throughput were outside the test.

## Offline writes

Chromium, Firefox and WebKit ran the built workspace module against a loopback HTTP fixture with 100 queued edits and 20 remaining permits. Counts exclude the initial snapshot downloads. Each accepted write made three requests (session, write, refresh). A refused write made two.

| `respectPartitionRetryAfter` | First pass requests | Successful writes | Refusals | Untouched edits |
|---|---:|---:|---:|---:|
| Off | 220 | 20 | 80 | 0 |
| On | 62 | 20 | 1 | 79 |

All three browsers produced the same counts. With sharing enabled, a second view, another tab and a dedicated worker made no additional sync requests during the pause. After advancing the client clock past the 60-second deadline, the original workspace retried all 80 pending edits with their original operation IDs and preconditions. Production results depend on the remaining allowance and the number of already in-flight requests.
