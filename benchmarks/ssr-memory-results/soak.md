# Constrained Native AOT V8 soak

For the published 1.14.0 package, see the [17 December soak and endurance probes](../endurance/README.md#separate-constrained-v8-soak). The results below cover the earlier preview.

**Passed.** The packaged V8 preview rendered 180,000 Vue Home responses in 30 minutes at 100.0 req/s, followed by five minutes idle. Every response was HTTP 200 with server-rendered markup and the expected changing props. The process started once and shut down cleanly.

[GitHub Actions run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48161450258) · [Native AOT soak job](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48161450258/job/147815688260) · [RSS samples](soak-rss.csv)

## Conditions

| Setting | Value |
|---|---|
| Commit | `ac29377ae73e3cef704a9b4d74387d7d286660e6` |
| Deployment | Ordinary .NET 10 Native AOT executable consuming the V8 preview NuGet package |
| Linux environment | Ubuntu 24.04 x64 Docker container on a GitHub-hosted runner |
| Container limits | Two CPUs, 512 MiB memory and no swap allowance |
| Workload | Vue Home with a different `appName` on each request at a target of 100 req/s |
| Isolates | One active Vue worker. React, Svelte and the fault-test mount stayed loaded and idle, for four isolates in total. |
| V8 configuration | 128 MiB heap budget for the framework workers and 32 MiB for the idle fault-test worker |
| Timing | 1,800 seconds loaded, then 300 seconds with no requests |
| RSS sampling | Every 10 seconds, with 180 loaded and 31 idle samples |

The load generator and .NET process shared the container. The packaged application served HTTP over loopback in a container with external networking disabled. The fault suite ran separately. The trace records elapsed time from the start of each phase.

## Observed memory and latency

| Load window | Responses | Req/s | p99 | RSS samples | Minimum RSS | Median RSS | Peak RSS |
|---|---:|---:|---:|---:|---:|---:|---:|
| 20–25 min | 30,000 | 100.0 | 1.54 ms | 30 | 109.1 MiB | 109.6 MiB | 111.2 MiB |
| 25–30 min | 30,000 | 100.0 | 1.46 ms | 30 | 109.2 MiB | 110.1 MiB | 111.3 MiB |

- Ready process RSS was 64.0 MiB before the first HTTP request. The largest sampled process RSS during load was 120.4 MiB at 30.0 seconds.
- The median changed by +0.5 MiB across the final windows. Their sampled ranges overlapped.
- Process RSS was 111.2 MiB at the start of idle and 111.4 MiB after 300.0 seconds. It stayed near the late loaded range without an observed drop during the idle period.
- The kernel reported a peak cgroup memory charge of 95.3 MiB against a 512.0 MiB limit. Cgroup charges and process RSS use different accounting for file-backed and shared mappings.

The preview passed the soak for this Vue workload, worker configuration and container limit. Use repeated longer runs and application-specific traffic to set a production memory budget.
