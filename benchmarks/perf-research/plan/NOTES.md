# Performance review follow-through (main 3bbe479, 4 Dec 2026)

Source review: `docs/performance-review-main-2026-12-04.md`. Research trials only; nothing committed.
Checkout: detached `main` 3bbe479. Machine: 8 logical CPUs, shared, load average 8–38 during runs. .NET SDK 11.0.100,
probes on net10.0 Release JIT. Kestrel replays used Server GC (`DOTNET_gcServer=1`); in-process probes use workstation GC.

## Layout

- `reproducer/PerfReviewProbe.cs` + `Program.cs.patch` — one probe in `tests/Inertia.Net.Benchmarks`, run on every variant:
  `--perf-review vite|page|pagebytes|kestrel|vary|vary-shapes|broadcast|devtools ...`. `blocks = 0` runs setup/warm-up only.
- `reproducer/instr.sh` — `perf stat -e instructions:u` delta between `blocks=0` and `blocks=N` runs, divided by measured calls.
  Note: user-space instructions include GC work, so large-allocation workloads are noisy even in instructions.
- `reproducer/mkbin.sh` — builds a variant (main + given src patches) into its own bin dir; every variant shares the probe source.
- `patches/` — one `git diff` per item (src + tests), rejected/closed variants kept for reference, `combined-trial-all-kept.patch`.
- `raw/` — every run's output, in base/trial/trial/base order unless noted.

## Item 1 — Vite tags with a fixed CDN: KEEP

Patch `item1-vite-cdn-tag-key.patch` (1 src line + 4 tests). Same as the earlier trial line, which was correct.

| /t300 after warming /t0../t319 | main | trial |
|---|---:|---:|
| CDN B/call | 4,072 | **0** |
| CDN instructions:u/call | 24,717–32,908 | **1,930** (both runs) |
| CDN cpu µs/call (3 blocks × 2 runs) | 3.6–5.9 | 0.17–0.22 |
| No CDN B/call | 3,728 | 3,728 |
| No CDN instructions/call | 32,421–46,816 | 32,962–33,347 |
| Single path, warm hit, instructions/call | 2,150 (both) | 2,165–2,298 |
| Single path B/call | 0 | 0 |

SHA of tag output identical main vs trial in each mode; no-CDN /t0 and /t300 differ (correct). The single-path
difference (≤ +7% on one of two runs) is inside the trial's own run-to-run spread (2,165 vs 2,298); no regression claimed.
Tests (ViteAssetsTests, net10+net11): 62/62 pass on trial; the new `A_fixed_asset_base_url_shares_one_tag_set_across_path_bases`
fails on main (Assert.Same), the other three new tests pass on both (they guard behaviour that must not change):
distinct no-CDN URLs for 320 path bases, page modules + SRI/CSS + prefetch with a CDN, two distinct nonces never cached
(and a no-nonce response has none), Development manifest reload with a CDN.

## Item 2 — Delayed oversized page buffer: KEEP (variant B)

Variant A (earlier trial, extra `int` field): +8 B per render on every page (64 vs 56 B on `SSSSSSSS`). Rejected.
Variant B (`item2-deferred-oversized-page-buffer.patch`): the deferred hint and `RequestedSpaceBeyondPool` share one `int`
(sign bit = flag), so the writer stays 32 B. **No all-small penalty: 56 → 56 B/render.**

Burst (in-process, BenchApp shared props so S = 160 B, L = 2,103,456 B):

| small after L | main | B |
|---|---:|---:|
| 1st | 2,366,472 | 4,176 (first 4 KiB pool rent in a cold bucket) |
| 2nd | 1,775,896 | 56 |
| 3rd | 1,332,968 | 56 |
| 4th (hint 1,000,689 ≤ 1 MiB → pooled 1 MiB rent, cold pool) | 1,048,656 | 1,048,656 |
| 5th, 6th | 56 | 56 |

Sequences, B/render (3 blocks × 2 processes each, min–max): LLLLLLLL 2,367,486–2,369,035 vs 2,367,771–2,368,734;
LSLSLSLS 3,848,219–3,851,031 → 2,665,210–2,665,864; LSSSSSSL 1,915,185–1,980,391 → 1,082,296–1,279,579;
SSSSSSSS 56 → 56. Stable 4 KiB / 64 KiB: identical to main. **Stable near-1-MiB (1 MiB − 8 KiB string): 4.29 MB → 3.12 MB;
above-1-MiB (1 MiB + 64 KiB): 4.60 → 3.34 MB** — the upfront hint allocation was wasted because Utf8JsonWriter's escaping
size hint for one huge string immediately forces a larger buffer anyway (a gain the review did not predict).
Output length identical for every sequence. Instructions:u: LLLLLLLL 6.6–14.5 M main vs 13.8–17.5 M trial (GC-dominated,
A/A spread larger than any difference); stable1m+ 339–349 k vs 329–339 k; SSSSSSSS (96 k renders) 62.2–65.2 k vs 57.2–64.6 k.
No CPU change detectable.

Byte equality (`pagebytes`): 20 pages (JSON + HTML-safe; `</script>`, U+2028, control char, non-ASCII, emoji, one 2.4 MB
string vs 300 k small strings, interleaved with small/large to drive the hint) — every SHA identical main/A/B.
Tests: PageWriterTests 50/50 on trial (net10+net11); new allocation test fails on main as expected; converter exception
and cancellation with an oversized hint: no bytes written, next render correct.

Kestrel replay (same process client+server, closed loop, 8 s, Server GC, L = 2,103,402 B, S = 106 B — matches the review's
page sizes). Ranges over 2 runs each; load average 15–38 during this block, so CPU/latency/RSS are **very noisy**:

| | main | B |
|---|---|---|
| 1 client LSSSSSSL B/request | 3.16 MB | **2.42–2.45 MB** |
| 1 client gen2 / 1k requests | 87–88 | **63** |
| 1 client CPU µs/request | 8,725–10,813 | 8,252–8,966 |
| 1 client p95 / p99 ms | 30.8–31.4 / 45.8–54.3 | 26.8–38.7 / 45.4–66.7 |
| 1 client RSS peak / settled MiB | 151–163 / 129–136 | 160–170 / 151–152 |
| 32 clients LSSSSSSL B/request | 3.09–3.22 MB | **2.50–2.53 MB** |
| 32 clients gen2 / 1k requests | 25–26 | **18–20** |
| 32 clients CPU µs/request | 5,358–5,603 | 4,570–5,100 |
| 32 clients p95 / p99 ms | 272–333 / 441–504 | 256–266 / 404–427 |
| 32 clients RSS peak / settled MiB | 480–534 / 318–366 | 508–529 / 341–448 |
| 32 clients SSSSSSSS B/request, CPU µs | 4,317–4,368, 275–289 | 4,367–4,369, 294–298 |
| 32 clients LLLLLLLL B/request, CPU µs | 6.63 MB, 14,328–14,858 | 6.63 MB, 13,020–13,766 |

RSS did not improve (peak/settled within noise or worse); allocation and gen2 rate did. All-small CPU: trial 294–298 vs
main 275–289 µs — non-overlapping by 5 µs at load 15–38 while instructions show no difference; not treated as a regression
but must be re-run on a quiet host before shipping (fixed-rate p95/p99 not run: closed loop only).
Break-even: there is no allocation loss case. Deferral only acts when the hint exceeds 1 MiB; a large page then pays one
extra 4 KiB pool rent/return and a ≤ 4 KiB copy (unmeasurable next to a multi-ms 2 MB render), and any page larger than 4 KiB
grows straight to the old hint, allocating exactly what main allocated. Anything with ≥ 1 small full render per oversized hint wins.

## Item 3 — Vary merge: one-pass mask CLOSED; closure fix KEEP WITH CAVEAT

Shape count (`raw/item3-vary-shapes.txt`, Kestrel, 6 pipelines): the Vary header handed to `InertiaResult` (and to the
middleware's 409 path) was **empty in every pipeline**: none, response compression before or after `UseInertia`,
output caching, CORS (2 origins; CORS adds `Origin` at response start, after Inertia). Response compression also adds
`Accept-Encoding` only when the body starts. Only an app setting Vary before the action (simulated `[ResponseCache(VaryByHeader)]`)
produced a non-empty shape. The review's `Accept-Encoding` and already-complete shapes were never observed.

One-pass mask trial (`item3-CLOSED-one-pass-mask-trial.patch`): Accept-Encoding/Origin 312 → 40 B, 6.1 k → 2.9 k instr;
complete 168 → 0 B, 16.7 k → 3.1 k instr. Repeatable, but for shapes that do not occur in representative pipelines → closed.
Finding: main's **empty path allocates 24 B per page** — not the header setter (as the review assumed) but the LINQ lambda's
closure display class, allocated at method entry because it captures `vary`. `item3-vary-closure-only-on-slow-path.patch`
moves the LINQ into a helper: empty 24 → 0 B, all output unchanged. Caveat: 24 B/page, ~1.3% of a 20-prop JSON visit's bytes.

## Item 4 — Broadcast props: KEEP

`item4-broadcast-jsonelement-parse.patch`: `JsonElement.Parse(buffer.WrittenMemory.Span)` replaces Parse + Clone.
Through `Inertia.BroadcastPropsAsync` with flat dotted keys, a rescued value (omitted), async + sync loaders:
raw JSON SHA identical; element read correctly after a second broadcast reused the pool; cancellation throws on both.
B/call (sync props): small 424 → 352, medium (2,965 B) 3,328 → 3,256, large (100 KB) noisy 101.4–104.2 k both.
Instructions/call: small 22.6–23.7 k vs 22.1–23.4 k (neutral), medium 26.8–27.3 k → 23.4–24.1 k, large 196–201 k → 187–191 k.
Added assertion to `AdapterParityTests.Broadcast_accepts_typed_dictionaries_and_scroll_without_page_metadata` (pool reuse).

## Item 5 — Redis: skipped (another agent).

## Item 6 — DevTools recording: KEEP WITH CAVEAT

`item6-devtools-nonmutating-redacted-write.patch`: responseBody no longer deep-clones the page; propValues no longer clone
each value; `Redact` (mutating) replaced by `WriteRedacted` (writes nodes, substituting sensitive keys). Byte accounting
(`WritePropValueBytes` on the original UTF-8) untouched.

| recording on, B per render+record | main | trial |
|---|---:|---:|
| 1 KiB, no redacted fields | 314,050 | 293,170 (−6.6%) |
| 1 KiB, redacted | 238,165 | 219,585 (−7.8%) |
| 32 KiB (21.9 KB page) | 6.69 M | 6.24–6.25 M (−6.8%) |
| 32 KiB redacted (19.5 KB) | 5.37 M | 5.00 M (−6.9%) |
| 128 KiB (88.8 KB page) | 26.87–26.88 M | 25.08–25.09 M (−6.6%) |
| 128 KiB redacted (77.9 KB) | 21.51–21.52 M | 20.02–20.03 M (−6.9%) |
| recording off, any size | 240 B | 240 B |

CPU per record: 128 KiB 57.0–67.7 ms vs 57.2–59.9 ms; others overlap — no speed claim. Stored entry (ids/timestamps removed)
identical main vs trial; the only diff ever seen between runs is `props.errors.durationMs` (timing, also differs main vs main).
No secret leaked in any entry; with nested sensitive fields `propValueBytes` omits `rows`/`nested` entirely on both.
Off path: `Write` is only reached from `CompleteAsync` after `Begin` returned a capture; off allocations unchanged.
Caveat: the clones were only ~7% of recording cost. A 88 KB page costs ~26.9 MB allocated and ~60 ms to record — ~300× the
page. The dominant cost is elsewhere in `Write`/`WriteProps` (not profiled here); that, not the clones, is the real item.

## Combined trial

All kept patches together = `combined-trial-all-kept.patch` (items 1, 2B, 3-closure, 4, 6 + tests + probe).
Build/test and render-probe results: see `raw/combined-*.txt` and the report.
