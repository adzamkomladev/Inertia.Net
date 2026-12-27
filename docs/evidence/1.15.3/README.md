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

## HTTP latency

A loopback `HttpClient` exercised Kestrel with the same 2 ms delay per store response chunk. The public endpoint used four initialized output dependencies and a warm Inertia JSON response. The HTML endpoint used Required SSR and a fixed in-process renderer response. Each miss used a unique URL. After 40 warmups per case, five alternating blocks of 100 requests per variant ran at 25 requests/s. The fixture checked HTTP success, handler calls and renderer calls.

| HTTP request | 1.15.2 p50 / p95 / p99 (ms) | 1.15.3 p50 / p95 / p99 (ms) |
|---|---:|---:|
| Redis public output hit | 14.81 / 21.67 / 29.40 | 4.30 / 8.44 / 15.18 |
| PostgreSQL public output hit | 21.91 / 58.51 / 82.99 | 5.52 / 15.63 / 26.07 |
| Redis SSR miss, combined reads enabled on 1.15.3 | 7.84 / 11.11 / 14.64 | 4.52 / 9.52 / 13.91 |
| PostgreSQL SSR miss, combined reads enabled on 1.15.3 | 17.14 / 39.67 / 54.80 | 8.93 / 22.50 / 38.63 |

Hit timings varied between blocks on this shared host. To compare 100% SSR hits under similar load, three processes took turns starting requests 20 ms apart (50 requests/s total). The order rotated over 15 blocks of 100 visits per process after 200 warmups each. Each page was already rendered; no measured hit invoked the renderer.

| SSR hit | 1.15.2 p50 / p95 / p99 (ms) | 1.15.3 default | 1.15.3 combined |
|---|---:|---:|---:|
| Redis | 6.19 / 20.57 / 32.24 | 6.22 / 20.01 / 31.90 | 6.52 / 20.23 / 32.62 |
| PostgreSQL | 4.72 / 13.29 / 18.94 | 4.74 / 13.16 / 19.40 | 4.76 / 14.59 / 23.07 |

The PostgreSQL combined query missed the target of unchanged hit latency: its p95 exceeded the baseline in 11 of 15 blocks. The default stayed close to baseline. Driver start lag at p95 ranged from 4.10 to 7.13 ms in this check. Times start at actual dispatch and include the HTTP client. Use these results to choose what to measure on your own deployment.

## PostgreSQL Live with a local cache

Each instance had a local transport and `AddInertiaLocalCache()` on the same PostgreSQL 18 backplane. A publisher sent 40 numbered events, alternating 64 KiB values with small inline updates. PostgreSQL statement logs counted `SELECT body` queries for the 20 stored events.

| Instances | 1.15.2 queries | 1.15.3 queries |
|---:|---:|---:|
| 1 | 40 | 20 |
| 2 | 80 | 40 |
| 8 | 320 | 160 |

Each instance received the 40 events in order, including their values. A separate rolled-back publish produced no delivery. The instances were independent service providers in one process. This measures database work; browser fan-out and network throughput were outside the test.

## Feed recovery

The React sample in Chromium joined three channels. After stopping the connection, the test held the reconnect request for 1, 5 or 30 seconds and published one post and one counter change. On both SignalR and SSE, each trial rejoined all three channels and made two partial visits: one for `inbox,counter` and one resetting `posts`. Both updates appeared 273–388 ms after releasing the request. This measured one tab with a delayed reconnect, excluding transport backoff during a real outage.

## Offline writes

Chromium, Firefox and WebKit ran the built workspace module against a loopback HTTP fixture with 100 queued edits and 20 remaining permits. Counts exclude the initial snapshot downloads. Each accepted write made three requests (session, write, refresh). A refused write made two.

| `respectPartitionRetryAfter` | First pass requests | Successful writes | Refusals | Untouched edits |
|---|---:|---:|---:|---:|
| Off | 220 | 20 | 80 | 0 |
| On | 62 | 20 | 1 | 79 |

All three browsers produced the same counts. With sharing enabled, a second view, another tab and a dedicated worker made no additional sync requests during the pause. After advancing the client clock past the 60-second deadline, the original workspace retried all 80 pending edits with their original operation IDs and preconditions. Production results depend on the remaining allowance and the number of already in-flight requests.
