# Bounded endurance probes

Short, single-process checks for the 1.14 endurance workloads.
Use a quiet Linux host with the repository SDK and .NET 10 ASP.NET Core runtime.
Run from the repository root. **Build once outside any measurement window.**
The standalone project uses the existing `Inertia.Net.IntegrationTests` friend
assembly name for access to SSE internals. Keep its output separate from the
test project. It is an executable; it does not run the test suite.

## 17 December 2026 observations

[Raw counters](results-2026-12-17.txt) from `5e87522` with the standalone probe,
Linux x64, .NET 10.0.16, workstation GC, `taskset -c 0-5`, one fresh process per
scenario. All three passed. RSS is sampled after ten seconds idle and before
forced collection. Live managed bytes are measured after that collection.

| Scenario | Verified outcome | Idle RSS (MiB) | Collected managed (MiB) |
|---|---|---:|---:|
| Tagged cache | 100,000 hits before invalidation, zero after | 196.48 | 6.56 |
| Stalled SSE readers | 256 overflowed at 63,366 bytes or less; all 256 replayed 128 events | 48.70 | 0.73 |
| Scheduled paths | 10,000 visits, four concurrent at peak; 10,000 pending after ten clears | 55.46 | 2.08 |

The empty cache still had 138,834,768 managed bytes before forced collection.
The process did not return to its startup RSS within this observation window.

## Reproduce

```bash
dotnet build benchmarks/endurance/Endurance.csproj -c Release -warnaserror
```

Run each probe in its own fresh process, sequentially, with no competing builds
or worker measurements. The shell timeout includes 10 seconds of idle time.
Use a fresh output directory per run. Record any local source changes alongside
the revision, host CPU model and container CPU/memory limits.

```bash
set -e
out=$(mktemp -d)
echo "$out"
git rev-parse HEAD > "$out/revision"
dotnet --info > "$out/dotnet"
dll=benchmarks/endurance/bin/Release/net10.0/Inertia.Net.IntegrationTests.dll
for probe in cache sse paths; do
  timeout -k 5s 90s taskset -c 0-5 dotnet "$dll" "$probe" > "$out/$probe.log" 2>&1
  cat "$out/$probe.log"
done
```

Require exit 0 and `result=pass` for each process. Keep partial logs on error.
For comparisons, repeat on the same host and runtime with identical limits.

| Probe | Fixed workload and checks | Owner retained during idle |
|---|---|---|
| `cache` | Fill a private 256 MiB estimated-cost store capped at 100,000 entries. Each distinct 256-byte value has a group, unique item and props tag. Verify all hits, invalidate 100 groups, then verify zero hits. | Empty store including index capacity and any pending eviction work |
| `sse` | Publish 128 events with 4 KiB of data to 256 stalled readers and one draining reader. Check each stalled queue closes at its 64 KiB byte boundary before the 128-event limit. Reconnect all 256 from the handshake position at parallelism ≤8 and check replay counts. | Transport with default replay history, zero registered streams |
| `paths` | Schedule 10,000 URLs with four visit slots. Synthetic successes yield once and set a one-hour deadline. Verify initial success, issue ten clear notifications without immediate rewarming, and check pending paths and peak simultaneous visits. | Running scheduler with future deadlines |

`rss_bytes` is the current process working set; `peak_rss_bytes` is the process
high-water mark including startup. Compare `idle-start` with `idle-end` before
forcing collection. Compare `managed_bytes` at `baseline`, loaded phases and
`idle-collected` for approximate live heap deltas. Forced collections affect RSS
and elapsed times. Neither retained capacity nor a single delta proves a leak.
SSE queue bytes are per reader; frame storage is shared. These probes exclude
network buffering, abort timers, authorization, real SSR renders and worker
replacement. Pending paths are logical statuses, not internal heap node counts.
The cache probe measures fill and invalidation, not over-capacity churn.

## Separate constrained V8 soak

The [17 December trace](v8-soak-2026-12-17.txt) covers the published
`Inertia.Net.Ssr.V8` and `Inertia.Net` 1.14.0 packages, Linux x64 Native AOT.
The correctness smoke passed before the fresh cgroup run. All 180,000 changing
Vue responses passed validation at 100/s. Sampled process RSS peaked at 124.0
MiB at 30 seconds. The final two five-minute windows each served 30,000 responses:

| Loaded interval | p99 | Median RSS | Sampled RSS range |
|---|---:|---:|---:|
| 20–25 minutes | 8.81 ms | 106.1 MiB | 105.2–106.6 MiB |
| 25–30 minutes | 8.41 ms | 105.9 MiB | 105.4–106.7 MiB |

RSS was 106.8 MiB after five minutes idle. The cgroup reported a 103.3 MiB
peak against its 512 MiB limit. Process RSS and cgroup charges account for
shared pages differently. This is one 30-minute observation.

The run used a transient systemd service with `AllowedCPUs=0,1`,
`CPUQuota=200%`, `MemoryMax=512M` and `MemorySwapMax=0` for the Python driver
and host together. Publish with `-p:V8PreviewPackageVersion=1.14.0`.

Use the existing [V8 smoke host and runner](../../tests/Inertia.Net.V8Smoke/README.md).
Publish the package consumer and pass its correctness smoke first. Run the
soak separately on a quiet systemd Linux host with cgroup v2:

```bash
dotnet publish tests/Inertia.Net.V8Smoke -c Release -r linux-x64 \
  -p:PublishAot=true -p:V8PreviewPackageVersion=1.14.0 -o artifacts/v8-smoke/aot
host="$PWD/artifacts/v8-smoke/aot/Inertia.Net.V8Smoke"
python3 tests/Inertia.Net.V8Smoke/smoke.py aot "$host"
systemd-run --quiet --wait --pipe --collect --working-directory="$PWD" \
  -p MemoryMax=512M -p MemorySwapMax=0 -p AllowedCPUs=0,1 -p CPUQuota=200% \
  /usr/bin/python3 -u tests/Inertia.Net.V8Smoke/smoke.py \
  --soak-only --soak-seconds 1800 --rate 100 --idle-seconds 300 \
  aot "$host" > v8-soak.log 2>&1
```

Keep the candidate version, image and limits, exit status, failures, RSS trace,
loaded-window p99, achieved rate, idle samples and cgroup peak together.
Use `86400` seconds for the separately deferred overnight validation in the
[engine plan](../../docs/plan-ssr-engines-2026-12.md#deferred-24-hour-soak),
with a new log and cgroup. The changing-props Vue soak does not inject worker
churn. Keep its evidence separate from these short probes and from historical
[preview measurements](../ssr-memory-results/soak.md).
