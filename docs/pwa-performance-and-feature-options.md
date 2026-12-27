# PWA and adapter performance priorities

Research against [1.15.1 at `fdd8eab`](https://github.com/adzamkomladev/Inertia.Net/tree/fdd8eab). The original observations and proposals below describe 1.15.1. The linked implementation now includes the changes in 1.15.2.

## Results in 1.15.2

- Three simultaneous checks of an unchanged subscription now share one GET and make no writes. The [client test](../packages/client/test/client.test.mjs) covers a 412 after a concurrent mute or revoke. The [two-process test](../tests/e2e/pwa-receipts.mjs) exercises actual SQLite transactions.
- The [sample queue test](../tests/Inertia.Net.IntegrationTests/PwaTests.cs) puts five immediate events into one unclaimed job. A simulated provider sees the correct unread count. Scheduled alerts and retries keep separate jobs.
- A repeat of the 100-edit browser probe below read 100 full records and wrote 200, down from 40,100 and 20,000. Each engine issued 401 IndexedDB gets and 400 puts including small index updates. Previously it issued 401 gets and 200 puts of the whole collection. The 300 HTTP requests stayed the same because each edit still gets fresh authorization and a changed snapshot. Unchanged projections can now use a bodyless 304.
- A local run of the same flush took 1,698 to 433 ms in Chromium, 3,374 to 2,910 ms in Firefox and 982 to 831 ms in WebKit. These are individual runs with mocked network calls under variable machine load. Use the record counts for comparison. The timings do not predict production performance.
- Sync and subscription PUTs with a known small body allocate a probe buffer one byte longer than that body. An unknown length starts with 1,025 bytes. The 32 KiB limit also applies to chunked bodies.
- The [cache probe](../benchmarks/capacity-matched/README.md#isolating-the-entry-cap-in-1152) now separates overhead and entry count. Sample builds emit [prefetch size reports](../packages/client/README.md#measure-prefetch-cost) without expanding the prefetch list.

## What the new spending limits cost

The [package limits](../src/Inertia.Net.Pwa/README.md#spending-limits) add a [subscription lookup](../src/Inertia.Net.Pwa/Endpoints.cs) to each valid enrollment PUT. This distinguishes a new installation from a preference update at capacity. Eliminating unnecessary refresh PUTs therefore saves a lookup as well as a bind.

The [sender](../src/Inertia.Net.Pwa/Push/InboxSender.cs) checks exhausted local daily capacity before querying the device registry. In the [concurrent job test](../tests/Inertia.Net.IntegrationTests/PwaTests.cs), a cap of seven admitted seven of 40 jobs to the simulated provider. A shared daily budget adds an atomic reservation and, after success, another binding lookup to catch revocation during that reservation. Measure both operations when sizing a shared database. The attempt count alone cannot predict a currency amount.

## 1. Keep a background subscription refresh from undoing a mute

[Reconciliation](../packages/client/src/push.ts) reads the binding, requests a session and writes the browser subscription with the preference it read earlier. [Field Notes](../samples/Pwa/editor.js) runs it on focus. The [SQLite example](../src/Inertia.Net.Templates/content/push/DeviceStore.cs) checks the registration on deletion, but a bind can replace any current registration for that owner and installation.

**Reproduced in Chromium** with a mock server accepting the last write. Pause reconciliation at its session request after reading `enabled=true`, complete `preference(false)`, then resume. The final PUT restores `true`. Three concurrent reconciliations of an unchanged subscription also issued nine requests.

Separate credential refresh from preference changes. Return a strong ETag derived from the registration ID. Require [If-Match](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1) on refresh and check it **inside the store transaction**. Preserve the current preference, never recreate a revoked row and reread on 412. A separate lookup before `BindAsync` still races. For custom stores lacking atomic updates, keep automatic checks read-only and offer explicit re-enrollment.

Share an in-flight check per login and installation. Avoid rewriting identical credentials, accounting separately for stores that track last use. Keep checking for [browser subscription rotation](https://www.w3.org/TR/push-api/#subscription-refreshes) even when the application key is unchanged. Test two tabs, mute, revoke and rotation against the [two-process fixture](../tests/e2e/pwa-receipts.mjs). Count requests and committed writes.

## 2. Combine redundant inbox alerts before sending

The [sender](../src/Inertia.Net.Pwa/Push/InboxSender.cs) already uses the `inbox` topic. [Web Push replacement](https://www.rfc-editor.org/rfc/rfc8030.html#section-5.4) applies to outstanding messages at the provider. Each [sample job](../samples/Pwa/InboxDelivery.cs) still incurs a separate attempt.

For interchangeable “inbox updated” alerts, preserve every durable inbox event and combine only unclaimed jobs for the same partition, installation and registration. Keep delayed deliveries separate, respect retry deadlines and expiry, and leave individually meaningful alerts alone. Compare a burst of ten events with spaced arrivals using a fake provider. Check provider calls, oldest alert delay, final unread count and recovery after a worker crash or revocation.

## 3. Stop copying the whole workspace for each edit

[Workspace operations](../packages/client/src/workspace.ts) read or replace a single [IndexedDB value](../packages/client/src/store.ts) containing all rows. IndexedDB [serializes record values and supports atomic transactions](https://www.w3.org/TR/IndexedDB-3/). A single successful `flush(false)` gave these counts.

| Pending edits | Session GETs | View PUTs | View GETs | IndexedDB gets | IndexedDB puts |
|---:|---:|---:|---:|---:|---:|
| 1 | 1 | 1 | 1 | 5 | 2 |
| 10 | 10 | 10 | 10 | 41 | 20 |
| 100 | 100 | 100 | 100 | 401 | 200 |

Both browser probes used Chromium 156.0.8078.4 with the shared TypeScript client, real IndexedDB and mocked Fetch and push APIs. Seed one workspace with 4 KiB of text per snapshot and a small pending edit per row. Count object-store calls during flush, echo each operation ID in a 204 and return a changed snapshot. These counts establish work performed. Device latency and allocation savings remain unmeasured.

Prototype one record per workspace key plus small metadata for pending keys, count and retirement. Update both atomically. Keep the revision check after session acquisition, durable receipt handling and failed-refresh recovery. Compare median and p95 edit and drain times across Chromium, WebKit and Firefox. Require [cross-tab, restart and logout tests](../tests/e2e/specs/pwa.spec.ts) plus interrupted migration with an old tab still open.

## 4. Revalidate unchanged saved views

[View GETs](../src/Inertia.Net.Pwa/Endpoints.cs) already return an ETag. Send [If-None-Match](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.2) only with a usable local snapshot. Authorize and read first, retain `no-store`, then return a bodyless 304 on a match. Handle 304 before checking `response.ok`. Refresh the timestamp only if the local revision still matches. Preserve draft data and its original write precondition. Compare transferred bytes and parse time for unchanged and changed views. The initial implementation still pays for the store read.

## 5. Reduce temporary memory for small PUTs

[BodyAsync](../src/Inertia.Net.Pwa/Endpoints.cs) allocates a 32,769-byte array for even a tiny valid subscription or edit. Try a small first buffer for short or unknown lengths, growing only if full. Preserve the final overflow byte and enforce the limit on actual bytes read. [ReadAtLeastAsync](https://learn.microsoft.com/en-us/dotnet/api/system.io.stream.readatleastasync?view=net-10.0) can return a short count at end of stream. Compare allocations and p95 latency for 512-byte, 32 KiB and one-byte-over requests with known and chunked lengths. Check cancellation, truncated JSON, 413 responses and Native AOT.

## Beyond PWA

- **Measure contention in the private prop cache.** The [1.14.0 hot workload](../benchmarks/capacity-matched/README.md) held hits at 79.79% while median aggregate wait rose from 0.71 to 94.19 thread-seconds per 30-second window with both cost accounting and a count cap. Run each switch independently on current code. Correlate [.NET contention events](https://learn.microsoft.com/en-us/dotnet/fundamentals/diagnostics/runtime-contention-events) with [trimming and tag publication](../src/Inertia.Net/MemoryInertiaCacheStore.cs) before changing locks. Compare late batches, retained heap and hit rate alongside wait time.
- **Select Vite prefetch candidates by size.** The [1.14.0 browser study](../benchmarks/browser-matched/prefetch/README.md) saw the form appear 83–87 ms earlier with a correct prediction, 500 ms dwell and simulated 80 ms latency. [Page selection, file count and data-saver checks](../src/Inertia.Net/ViteAssets.cs) already exist. Generate a build-time size report over each page’s [Vite import graph](https://vite.dev/guide/backend-integration.html), excluding shared files already loaded. Compare immediate clicks, wrong predictions and no click using initial bytes, first paint and click-to-form time before expanding any allowlist.
