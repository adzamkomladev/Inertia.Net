# HTTP retention and compressed output

These controls supplement [SPA allocation](../spa-matched/README.md) and
[cache behavior](../cache-matched/README.md). Each compares the published
1.13.8 default, 1.14.0 default and the corresponding 1.14.0 opt-in. Compare
the latter two to isolate the setting. The fixture uses anonymous Inertia
JSON requests to Kestrel over loopback HTTP/1.1.

## Results · 18 December 2026

[Raw trials including rejected schedules](trials.jsonl) · [Ranges and medians](summary.csv)

The 27 accepted windows completed 21,060 verified responses with no drain.
The first nine text trials at five bursts/s missed two burst deadlines;
the entire group repeated at two bursts/s. The other cases matched at five.
Six accepted windows had maximum start lag above 10 ms. Other development
and test activity shared the VM during parts of the campaign. Do not rank
latency from these small samples.

Three-process medians. CPU is app CPU **milliseconds per 30-second window**;
RSS is sampled after idle, heap after collection. The final column is the
live size in bytes of all `System.Byte[]` objects, not total live heap.

| Case | Release | Opt-in | B/request | CPU ms | p95 ms | p99 ms | RSS MiB | Heap MiB | Live array B |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|
| Text | 1.13.8 | Off | 1,881,419 | 2,281 | 10.20 | 20.73 | 112.3 | 14.48 | 2,415,820 |
| Text | 1.14.0 | Off | 1,856,227 | 2,320 | 8.19 | 16.60 | 115.2 | 14.49 | 2,415,820 |
| Text | 1.14.0 | On | 1,049,462 | 2,145 | 10.26 | 18.39 | 128.0 | 14.55 | 2,415,820 |
| Integers | 1.13.8 | Off | 2,312 | 2,281 | 4.54 | 10.00 | 95.9 | 1.60 | 311,526 |
| Integers | 1.14.0 | Off | 2,280 | 2,350 | 6.11 | 12.46 | 96.6 | 1.57 | 311,654 |
| Integers | 1.14.0 | On | 2,309 | 2,179 | 5.33 | 11.39 | 96.9 | 1.59 | 319,870 |
| Output | 1.13.8 | Off | 7,759 | 2,904 | 6.57 | 9.77 | 107.9 | 2.63 | 739,355 |
| Output | 1.14.0 | Off | 7,622 | 3,300 | 10.75 | 46.79 | 107.2 | 2.56 | 739,355 |
| Output | 1.14.0 | On | 7,093 | 2,501 | 7.77 | 12.27 | 101.2 | 2.07 | 790,578 |

- **Text:** segmentation reduced median allocation by 43% in this mixed burst.
  Live array medians were identical, but the opt-in range extended to 5,561,620 B
  versus 3,464,420 B by default. Lower allocation did not establish lower retention.
- **Integers:** CPU and allocation ranges overlapped. Reusing the decision did
  not demonstrate an HTTP win at this rate. No trial reloaded any primed key.
- **Output:** storing negotiated variants used about 24% less median app CPU
  on 1.14.0 and retained 51,223 additional live array bytes. Decoded bodies
  matched. Gzip and Brotli bodies were 39,573 and 10,892 bytes with the opt-in
  versus 39,549 and 10,776 with ordinary caching. One hot catalog does not
  predict capacity with many distinct URLs.

To reproduce the published CSV offline, run `python3 verify.py trials.jsonl`.

## Workloads

| Case | One scheduled burst | What changes in the opt-in |
|---|---|---|
| P6 text | Four concurrent responses, one each at 256, 350, 512 and 1,024 KiB | `SegmentLargeStrings` writes the prebuilt ASCII text in segments. |
| K5 integers | Eight concurrent reads rotating through 32 cached arrays of 1,000 small IDs | `ReuseCachedIntegerJson` reuses the decision on privately owned bytes. All three profiles enable `PreserveBigIntegers`. |
| O1 output | Six concurrent reads of a 10,000-item catalog, two each for identity, gzip and Brotli | `CacheCompressedInertiaOutput` stores three representations instead of running compression around an ordinary identity output cache on each visit. |

The integer case requires exactly 32 producers through the entire process.
The output case requires exactly one handler invocation for ordinary caching
and three for negotiated caching, with no additional calls after priming.
Every response must have the requested encoding. The driver validates the
first payload of every slot and compares every decoded SHA-256 digest.
Compressed lengths can differ across middleware orders; each must remain
stable within a trial. Body bytes exclude HTTP headers and framing.

## Reproduce

The original run used Linux x64, .NET 10.0.16 workstation GC, Node 26.15.0,
`dotnet-dump` 10.0.750501 and Python 3. Use Node 26.15.1 for new runs.
Run from this directory using the repository SDK
and the NuGet.org packages. The published `Inertia.Net` package SHA-256s:

```
cc369d76262a78005334bef27e63072ee2bcc2a11464cf07999aa2d74cdef0bf  1.13.8
48c73214986cac702b2e8fd7e8f7b13965ea905cc27103fb785d6028a1555279  1.14.0
```

```bash
bash build.sh
taskset -c 6-7 node run.mjs --smoke
python3 verify.py --smoke out/smoke.jsonl > out/smoke.csv
taskset -c 6-7 node run.mjs
python3 verify.py out/trials.jsonl > out/summary.csv
```

The driver starts each app on CPUs 0–5, fetches every slot, warms 12 bursts,
then collects the baseline. Each 30-second window runs in a fresh process.
Round two reverses profile order. Each burst waits for its predecessor;
the deadline is the next scheduled start, including driver verification.
If any burst misses or any body finishes during drain, retain the nine rows
and retry the entire group at two then one burst/s instead of five. The
driver resumes from a completed JSONL prefix. Use a fresh `out` directory
for an independent run. The one-second smoke is diagnostic only.

`latency` contains p50/p95/p99 in milliseconds from request initiation to
last byte; `maxLag` and `p99Lag` are burst start delays. The app counters
span the window through drain and include the stats endpoint overhead.
Peak RSS includes startup. `resting` samples after ten seconds idle before
forced collection. `collected` follows `GC.GetTotalMemory(true)`. Only
then does `dotnet-dump` collect a temporary heap dump and count live
`System.Byte[]` objects with `dumpheap -live -stat`. The driver deletes the
dump after analysis. Live bytes include array headers and **all** reachable
byte arrays in the process, including networking and pool storage. They
are neither a count of adapter-owned buffers nor evidence of a leak.
The input strings remain live. Compare ranges as well as medians; this
fixed-rate experiment does not measure saturation.
