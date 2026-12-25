# Output cache performance and security plan

**Baseline:** [PR #189 at 8c15dc4](https://github.com/adzamkomladev/Inertia.Net/pull/189), including 1.14.3. Keep the existing public API, prefetch behavior and wire format. Limit the new feature to one diagnostic that tells operators when a page cannot safely be reused.

## What needs to change

With the same URL and region, the ordinary cache returned the English page to a French request even though the handler sent `Vary: Accept-Language`. The compressed policy had the opposite problem with a valid `X-Region` key and a mixed-case, whitespace-padded header list: three visits to two regions ran the handler three times. Both cases reproduced with the new integration test against the baseline .NET 10 library.

[RFC 9111 §4.1](https://www.rfc-editor.org/rfc/rfc9111#section-4.1) requires matching the named request fields for reuse and says a wildcard never matches. [ASP.NET Core output caching](https://learn.microsoft.com/aspnet/core/performance/caching/output) builds the key [before invoking the handler](https://github.com/dotnet/aspnetcore/blob/v11.0.0/src/Middleware/OutputCaching/src/OutputCacheMiddleware.cs). By the time the response supplies `Vary`, adding a key would be too late for that lookup.

## Implementation and release gates

1. **Protect public variants.** Compare the application's `Vary` fields with the configured header keys before writing the page, then check the final response for late changes. Reject wildcards and unknown variants. Preserve the private page default on early rejection. Test both directions of gzip/identity delivery: [.NET 11 compression](https://github.com/dotnet/aspnetcore/blob/v11.0.0/src/Middleware/ResponseCompression/src/ResponseCompressionMiddleware.cs) can add `Accept-Encoding` even when the client requests no compression.
2. **Reduce repeated work.** Scan comma-separated fields as spans, recognize the standard Inertia list when the key covers it, and avoid parsing an absent `Cache-Control`. Compare both storage policies and restored headers separately. Keep secondary-identity, state, nonce, prefetch and negotiated encoding tests green on both runtimes.
3. **Make a bypass actionable.** Count `store` / `unkeyed-vary` using the existing `inertia.output_cache.bypasses` metric. Keep header names and values out of the tags. Avoid automatically creating cache entries for arbitrary request values.
4. **Verify the incoming branch.** [Run 51692784430](https://github.com/adzamkomladev/Inertia.Net/actions/runs/51692784430) lost two Svelte jobs to registry quotas. Use the same Docker Official Image tags from Docker Hub if public ECR fails. PR #189 merged at `44f1235` with improved failure reporting and two timing fixes. A separate PostgreSQL test still raced deferred writes locally. Wait for the page's writes before checking all 16 rows and the exact load count.

## Measurements

The release also covers uncached rendering. Using `--perf-review page dotted 7` on .NET 10 with tiering off, a page with 32 fields under `account.settings` fell from 9,624 to 5,608 allocated bytes per render. Median CPU over seven 10,000-render blocks fell from 14.56 to 12.60 µs. Both runs emitted the same page digest. These figures apply to the shared-prefix workload.

Median process CPU per call, .NET 10.0.16 on Linux x64. The same probe binary ran against the two libraries, pinned to one logical CPU on a shared AMD EPYC VM. Four processes per build ran in alternating order (ABBA twice), each with 50,000 warm-up calls and seven blocks of 100,000 calls per case. The medians use all 28 measured blocks per build.

| Operation | PR #189 (µs) | Candidate (µs) | Allocated bytes per call |
|---|---:|---:|---:|
| Ordinary storage policy | 0.242 | 0.381 | 0 → 0 |
| Restored ordinary `Vary` | 0.191 | 0.037 | 0 → 0 |
| Compressed storage policies | 3.779 | 0.635 | 1,352 → 0 |
| Restored compressed `Vary` | 0.165 | 0.083 | 0 → 0 |

The ordinary policy spends about 0.14 µs more checking variants on a fill. Compressed fills avoid allocating a list of header strings. The restored-header case measures only `AppendVary` on a copy of the stored strings. These probes exclude request setup, early validation, compression, cache I/O and network time. Measure application latency under the actual hit rate before predicting a throughput gain.

To repeat, use the same [probe](../tests/Inertia.Net.Benchmarks/PerfReviewProbe.cs) in both checkouts. On `8c15dc4`, apply only the benchmark file change. Build each in Release, then run:

```sh
DOTNET_TieredCompilation=0 dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --perf-review output-vary 7
```

## Security scope and rollout

PR #189 already includes YamlDotNet 18.1.2 for [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). The direct and transitive NuGet audit covered 32 projects and reported no known vulnerabilities. `eng/check-dotnet-security.py` passed for all six SDK and image pins. These checks cover published advisories and the cache behavior above.

Local Linux verification: the Release build passed with warnings as errors. All 5,808 tests passed across .NET 10 and 11 with PostgreSQL, MongoDB, Redis and a three-node Redis Cluster. The initial cache changes passed Native AOT smoke checks on .NET 10 with Redis and .NET 11 with PostgreSQL. Both Svelte live-scale scenarios passed in Chromium. The workflow passed `actionlint`; a simulated ECR pull failure exercised the Docker Hub fallback with Redis.

Evict existing public entries on upgrade. On one public endpoint, send the same URL with two language values, then repeat the first. With `SetVaryByHeader` expect two renders; without it expect three and the bypass counter. Declare `Vary` consistently on every variant: a cache hit skips the handler. Keep personal data out of shared output. If bypasses increase, check the header declarations and key configuration before expanding caching.
