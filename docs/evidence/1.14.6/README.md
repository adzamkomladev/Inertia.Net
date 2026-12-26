# Inertia.Net 1.14.6 verification

The control was [v1.14.5](https://github.com/adzamkomladev/Inertia.Net/commit/2d41efee4b3a57adea85e34b813ec98c88a3e350). Both builds used Release on a shared Linux x64 host with SDK 11.0.101 and runtimes 10.0.16 and 11.0.1. The main measurable benefit was less allocation on common reloads. Individual timings varied with CPU load.

## Changed rows

Run the [comparison probe](../../../tests/Inertia.Net.Benchmarks/ChangedRowsProbe.cs) from the repository root.

```sh
dotnet run -c Release --project tests/Inertia.Net.Benchmarks -- --changed-rows-probe
```

[Comparison trials](changed-rows.csv) use the same probe compiled against each version's Release assembly for each runtime. The benchmark project itself targets .NET 10. For the two-runtime comparison, a temporary executable named `Inertia.Net.Benchmarks` called `ChangedRowsProbe.Run()` against the matching framework assembly. Each process used logical CPU 4. The order was A B B A B A A B, with A as the control. Each shape warmed up for 350 ms before 301 calls. The probe checks the expected full or delta decision, reuses the output buffer and compresses the result outside the timed interval. A small fixed iteration warmup initially produced erratic timings. Preliminary runs also showed extra scanning for two late edits and wholesale replacements. The final implementation handles up to four contiguous edits or appends together and checks both ends before attempting that path. For moves and prepends the comparison indexes the previous list and reads incoming rows in order. The unpaired timings include contention from other builds and tests. Use the paired measurements below to judge the all-changed case.

[Writer measurements](writer.csv) include prop evaluation, serialization and negotiation in a reused `DefaultHttpContext`. They exclude transport, response headers, network latency and JavaScript. The test requested just `rows` for `Users` with the same base tag each time. Rows used sequential integer IDs, a display name, an email and an alternating boolean. Each run warmed up for 375 ms and used seven batches of `max(35, 110000 / rows)` writes. Times are the median, minimum and maximum of batch means. The private cache cases are retained from the earlier candidate because they skip comparison and exercise the separate fingerprint cache. They set `Props.CacheMaxBytes` to 16,000,000. Only the private and owned local paths can reuse fingerprints. A mutable external buffer must still be hashed on each write.

| Case | 1.14.5 allocation | 1.14.6 allocation | Response size on both |
|---|---:|---:|---:|
| Writer, 1,000 rows, one edit | 57,160 B | 1,600 B | 214 B |
| Writer, 5,000 rows, one edit | 381,518 B | 1,600 B | 219 B |
| Writer, 5,000 rows, append | 381,513–381,528 B | 1,600 B | 201 B |
| Writer, 1,000 rows, all changed | 65,144 B | 48,552 B | 73,386 B |
| Writer, 5,000 rows, all changed | 446,929–446,938 B | 315,591 B | 375,386 B |
| Comparison alone, 5,000 rows, one edit | about 380 KB | 136 B | 114 B |
| Comparison alone, 5,000 rows, append | about 380 KB | 136 B | 104 B |
| Comparison alone, 5,000 rows, last two edited | about 380 KB | 136 B | 180 B |

The writer allocation reduction was 97.2% at 1,000 rows and 99.6% at 5,000 rows for one edit. The compressed and uncompressed sizes matched the control for all measured shapes. Prepending still needs the general index. A list with every row changed still travels in full.

## All rows changed

The initial 1.14.6 candidate allocated ranges for every incoming row before deciding whether the delta fit. In paired .NET 10 runs, 20 rows took 31.1 µs at p95 versus 29.0 µs for 1.14.5, exceeding the 5% tolerance. The revised comparison only needs random access to the previous list. It keeps ranges for new values that must be sent, and stops parsing when their byte count passes half the payload. This leaves the output untouched for full delivery.

[AllChanged.cs](AllChanged.cs) checks this fallback against a separate Release build of v1.14.5. Run from the repository root with the baseline checkout in `BASELINE`. Use trusted assemblies for the same target framework. On Linux, pin the command to an available CPU with `taskset` if desired.

```sh
dotnet build "$BASELINE/src/Inertia.Net" -c Release
dotnet build src/Inertia.Net -c Release
for tf in net10.0 net11.0; do
  dotnet run --file docs/evidence/1.14.6/AllChanged.cs -c Release -p:TargetFramework="$tf" -- \
    "$BASELINE/src/Inertia.Net/bin/Release/$tf/Inertia.Net.dll" \
    "src/Inertia.Net/bin/Release/$tf/Inertia.Net.dll" || exit 1
done
```

The [paired trials](all-changed.csv) use two load contexts in one process. Each size warms up for 1.2 seconds. Each of three trials alternates the order of the two builds over 1,200 pairs. The command checks that no delta bytes were written and fails if the median of the three p95 values for any size exceeds the control by more than 5%. Times below are microseconds per comparison.

| Runtime | Rows | 1.14.5 p95 | 1.14.6 p95 | Change | Allocation before → after |
|---|---:|---:|---:|---:|---:|
| 10.0.16 | 20 | 8.5 | 7.2 | -15.3% | 2,224 → 1,616 B |
| 10.0.16 | 1,000 | 316.6 | 262.1 | -17.2% | 63,864 → 47,264 B |
| 10.0.16 | 5,000 | 1,837.2 | 1,473.9 | -19.8% | 445,520 → 314,160 B |
| 11.0.1 | 20 | 4.8 | 4.3 | -10.4% | 2,224 → 1,616 B |
| 11.0.1 | 1,000 | 286.3 | 225.7 | -21.2% | 63,864 → 47,264 B |
| 11.0.1 | 5,000 | 1,492.0 | 1,293.5 | -13.3% | 445,520 → 314,160 B |

Both runtimes passed at every size. The paired checks ran after the builds, solution tests and native smoke test finished. The earlier unpaired probe had some slower p95 values, particularly for 20 rows, while other jobs were running. These numbers characterize this fixture on a shared machine. They do not predict production request latency.

The allocation test in `PropDeliveryTests` covers 20 and 1,000 wholesale replacements on both runtimes. A differential run against the previous 1.14.6 candidate matched 5,004 decisions and byte sequences, including nested values, duplicate rows, escaped strings, moves and both sides of the 65,536-row limit. There were 2,076 deltas and 2,928 full responses.

## Full writer checks

A separate paired writer run measured the same `Users` partial reload from [the writer fixture](writer.csv), including serialization. For each size and delivery mode, each assembly's writer first served the original list to obtain a base tag. The measurement then reused the original request tag with either the unchanged rows or replacements for every name. Each trial alternated call order across 1,200 pairs after 1.2 seconds of warmup, and checked that both versions returned the same byte count. These [writer timings](writer-paired.csv) exclude HTTP and browser work.

The median p95 across three trials stayed within 5% of the control for all 12 combinations. Each cell below shows the change relative to v1.14.5. Negative values mean less time.

| Runtime | Case | 20 rows | 1,000 rows | 5,000 rows |
|---|---|---:|---:|---:|
| .NET 10 | All changed | −2.1% | −31.2% | −13.6% |
| .NET 10 | Unchanged | −5.1% | −0.6% | −3.3% |
| .NET 11 | All changed | −4.5% | −15.8% | −15.0% |
| .NET 11 | Unchanged | +3.5% | +0.3% | +0.2% |

The unchanged path skips row comparison entirely. Small differences there help quantify timing variability. The first paired writer run overlapped other checks. The remaining two ran after the test suite and build completed.

## Other checks

- The tiny-list check submitted 50,000 distinct one-element arrays under a 16 MiB budget. The baseline retained about 14–15 MB after forced collection. These entries are now too small to keep. Forced collection deltas are noisy and cannot establish a process memory limit. Tests also cover expiration, independent caches and concurrent pressure.
- Reading unchanged local presence 5,000 members at a time allocated about 280 KB per read on 1.14.5 and zero bytes per warm read in this probe. The snapshot takes memory while the channel is active and must be rebuilt after membership changes. This test excludes notification delivery and distributed churn.
- The one-worker QuickJS CPU check used the 25-row fixture and the default Bellard engine. React, Vue and Svelte used 6.608, 1.883 and 0.910 ms of CPU per render respectively. React and Svelte passed their configured ceilings. Vue has no threshold. Optional QuickJS-NG 0.19.0 was built separately and passed the bridge tests. The default engine is unchanged.
- The full documentation crawl covered 57 server-rendered pages, 505 headings and 1,086 internal references in Chromium. All 55 prior page URLs and 482 original heading IDs remain available. Checked regenerated navigation, search and both text exports, desktop and mobile navigation, keyboard controls and search. Compiled the Security examples in test hosts for both runtimes. The tutorial's assembled .NET 10 server passed its three integration tests.
- Browser checks covered React, Vue and Svelte, the generated auth starters, React managed SSR and embedded QuickJS, and selected two-host SignalR and SSE runs against Redis and PostgreSQL. The React example exercises QUERY filter replay and tag invalidation. A separate mixed-version check passed all four pairings of 1.14.5 and 1.14.6 helpers and servers for initial, unchanged, edited and appended lists. Generated scalar, named and tuple URLs with the signed 64-bit limits bound correctly through Kestrel on both runtimes.
- Local release checks include a warnings-as-errors build, 5,900 passing solution tests (zero skipped) with the native bridges and backing stores, a Linux x64 Native AOT smoke test, package checksums and clean package consumers. Dependency checks covered the engine pins, .NET servicing, NuGet transitive packages and the docs and sample JavaScript lockfiles.

## Decisions and release limits

**Initial HTML negotiation stays off.** A trial with 20 copies of each value compared web-default and relaxed JSON encodings. `AB&C`, `Café` and `Example <tag>` produced different tags for the same parsed data. Reusing the HTML bytes would miss those hits. Independently preparing a second representation adds initial work even for pages that never reload. The helper starts learning values on Inertia visits. The existing Redis buffer ownership and cache defaults also stay unchanged.

**Before publishing**, run the release workflow on the merged commit. The local packages contain Linux x64 native assets only. CI must assemble and check the other QuickJS and V8 targets and perform the release digest and provenance checks. The integration test logs included SignalR disconnect errors during host disposal even though the assertions passed. Check shutdown logs during staging. Repository environment approvals, permitted tags and the NuGet trusted-publisher binding require an administrative review. The local probes do not cover every proxy, mixed-version deployment, sustained distributed load, production p99 or every tutorial UI combination.

Upgrade packages and the copied client helper together. See the [upgrade guide](../../Inertia.Net.Docs/content/docs/installation.mdx) and [changelog](../../../CHANGELOG.md). During rollout, watch deferred request counts, list fallback metrics, memory, authorization failures and reconnects. Disable early requests if they differ from ordinary visits. Remove the affected held-prop options to restore full delivery before downgrading clients.
