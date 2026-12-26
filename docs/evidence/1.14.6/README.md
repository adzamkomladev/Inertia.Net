# Inertia.Net 1.14.6 verification

The control was [v1.14.5](https://github.com/adzamkomladev/Inertia.Net/commit/2d41efee4b3a57adea85e34b813ec98c88a3e350). Both builds used Release on a shared Linux x64 host with SDK 11.0.101 and runtimes 10.0.16 and 11.0.1. The main measurable benefit was less allocation on common reloads. Individual timings varied with CPU load.

## Changed rows

Run the [comparison probe](../../../tests/Inertia.Net.Benchmarks/ChangedRowsProbe.cs) from the repository root.

```sh
dotnet run -c Release --project tests/Inertia.Net.Benchmarks -- --changed-rows-probe
```

[Comparison trials](changed-rows.csv) use the same probe compiled against each version's Release assembly for each runtime. The benchmark project itself targets .NET 10. For the two-runtime comparison, a temporary executable named `Inertia.Net.Benchmarks` called `ChangedRowsProbe.Run()` against the matching framework assembly. Each process used logical CPU 4. The order was A B B A B A A B, with A as the control. Each shape warmed up for 350 ms before 301 calls. The probe checks the expected full or delta decision, reuses the output buffer and compresses the result outside the timed interval. A small fixed iteration warmup initially produced erratic timings. Preliminary runs also showed extra scanning for two late edits and wholesale replacements. The final implementation handles up to four contiguous edits or appends together and checks both ends before attempting that path. The general index still handles moves and prepends.

[Writer measurements](writer.csv) include prop evaluation, serialization and negotiation in a reused `DefaultHttpContext`. They exclude transport, response headers, network latency and JavaScript. The test requested just `rows` for `Users` with the same base tag each time. Rows used sequential integer IDs, a display name, an email and an alternating boolean. Each run warmed up for 375 ms and used seven batches of `max(35, 110000 / rows)` writes. Times are the median, minimum and maximum of batch means. The private cache cases set `Props.CacheMaxBytes` to 16,000,000. Only the private and owned local paths can reuse fingerprints. A mutable external buffer must still be hashed on each write.

| Case | 1.14.5 allocation | 1.14.6 allocation | Response size on both |
|---|---:|---:|---:|
| Writer, 1,000 rows, one edit | 57,160 B | 1,600 B | 214 B |
| Writer, 5,000 rows, one edit | 381,456–381,513 B | 1,600 B | 219 B |
| Writer, 5,000 rows, append | 381,513–381,518 B | 1,600 B | 201 B |
| Comparison alone, 5,000 rows, one edit | about 380 KB | 136 B | 114 B |
| Comparison alone, 5,000 rows, append | about 380 KB | 136 B | 104 B |
| Comparison alone, 5,000 rows, last two edited | about 380 KB | 136 B | 180 B |

The writer allocation reduction was 97.2% at 1,000 rows and 99.6% at 5,000 rows for one edit. The compressed and uncompressed sizes matched the control for all measured shapes. Prepending still needs the general index. A list with every row changed still travels in full.

**Latency needs a separate release check.** Median isolated comparison times for a single edit at 5,000 rows fell from 1.52 to 1.00 ms on .NET 10 and 1.13 to 1.07 ms on .NET 11. The shared machine was running other builds and tests. Some controls ran slower. In [three additional all-changed comparisons](all-changed.csv) we loaded the two assemblies in separate load contexts and alternated which ran first for 1,200 pairs after 1.2 seconds of warmup. We reversed assembly load order in trial 3.

**The .NET 10 all-changed control exceeded the proposed 5% p95 tolerance.** At 20 rows p95 rose in all three trials, including 7.5 to 8.4 µs in trial 3. At 1,000 rows it rose from 316.4 to 338.4 µs in that trial. At 5,000 rows the results varied. On .NET 11 the 20-row difference narrowed to 6.0 versus 5.9 µs in trial 3. An isolated alternative that split the indexed comparison into its own method and skipped primitive tokens did not consistently improve the control. It was left out. Repeat on a quiet release runner, including unchanged HTTP reloads, before accepting the latency target. Prefer ordinary delivery for small lists that usually change in full.

## Other checks

- The tiny-list check submitted 50,000 distinct one-element arrays under a 16 MiB budget. The baseline retained about 14–15 MB after forced collection. These entries are now too small to keep. Forced collection deltas are noisy and cannot establish a process memory limit. Tests also cover expiration, independent caches and concurrent pressure.
- Reading unchanged local presence 5,000 members at a time allocated about 280 KB per read on 1.14.5 and zero bytes per warm read in this probe. The snapshot takes memory while the channel is active and must be rebuilt after membership changes. This test excludes notification delivery and distributed churn.
- The one-worker QuickJS CPU check used the 25-row fixture and the default Bellard engine. React, Vue and Svelte used 7.565, 1.897 and 0.873 ms of CPU per render respectively. React and Svelte passed their configured ceilings. Vue has no threshold. Optional QuickJS-NG 0.19.0 was built separately and passed the bridge tests. The default engine is unchanged.
- The full documentation crawl covered 57 server-rendered pages, 505 headings and 1,086 internal references in Chromium. All 55 prior page URLs and 482 original heading IDs remain available. Checked regenerated navigation, search and both text exports, desktop and mobile navigation, keyboard controls and search. Compiled the Security examples in test hosts for both runtimes. The tutorial's assembled .NET 10 server passed its three integration tests.
- Browser checks covered React, Vue and Svelte, the generated auth starters, React managed SSR and embedded QuickJS, and selected two-host SignalR and SSE runs against Redis and PostgreSQL. The React example exercises QUERY filter replay and tag invalidation. A separate mixed-version check passed all four pairings of 1.14.5 and 1.14.6 helpers and servers for initial, unchanged, edited and appended lists. Generated scalar, named and tuple URLs with the signed 64-bit limits bound correctly through Kestrel on both runtimes.
- Local release checks include a warnings-as-errors build, the solution tests with the native bridges and backing stores, a Linux x64 Native AOT smoke test, package checksums and clean package consumers. Dependency checks covered the engine pins, .NET servicing, NuGet transitive packages and the docs and sample JavaScript lockfiles.

## Decisions and release limits

**Initial HTML negotiation stays off.** A trial with 20 copies of each value compared web-default and relaxed JSON encodings. `AB&C`, `Café` and `Example <tag>` produced different tags for the same parsed data. Reusing the HTML bytes would miss those hits. Independently preparing a second representation adds initial work even for pages that never reload. The helper starts learning values on Inertia visits. The existing Redis buffer ownership and cache defaults also stay unchanged.

**Before publishing**, run the release workflow on the merged commit. The local packages contain Linux x64 native assets only. CI must assemble and check the other QuickJS and V8 targets and perform the release digest and provenance checks. The integration test logs included SignalR disconnect errors during host disposal even though the assertions passed. Check shutdown logs during staging. Repository environment approvals, permitted tags and the NuGet trusted-publisher binding require an administrative review. The local probes do not cover every proxy, mixed-version deployment, sustained distributed load, production p99 or every tutorial UI combination.

Upgrade packages and the copied client helper together. See the [upgrade guide](../../Inertia.Net.Docs/content/docs/installation.mdx) and [changelog](../../../CHANGELOG.md). During rollout, watch deferred request counts, list fallback metrics, memory, authorization failures and reconnects. Disable early requests if they differ from ordinary visits. Remove the affected held-prop options to restore full delivery before downgrading clients.
