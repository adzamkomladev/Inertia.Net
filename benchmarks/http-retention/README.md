# HTTP retention and compressed output

These controls supplement [SPA allocation](../spa-matched/README.md) and
[cache behavior](../cache-matched/README.md). Each compares the published
1.13.8 default, 1.14.0 default and the corresponding 1.14.0 opt-in. Compare
the latter two to isolate the setting. The fixture uses anonymous Inertia
JSON requests to Kestrel over loopback HTTP/1.1.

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

Linux x64, .NET 10.0.16 workstation GC, Node 26.15.0, `dotnet-dump`
10.0.750501 and Python 3. Run from this directory using the repository SDK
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
