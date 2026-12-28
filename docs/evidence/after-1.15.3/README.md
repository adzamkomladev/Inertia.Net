# Performance and feature research after 1.15.3

27–28 December 2026 · [main at 0c3c995](https://github.com/adzamkomladev/Inertia.Net/commit/0c3c995c76dc7db23e16beb7df70e54e7f1323a5) and the shared PWA limits branch at `c4f63ff`. The provider code is unreleased. The companion client and core adapter used here match main.

**Start by measuring budget pressure and cutting PostgreSQL round trips.** A sync write can need five sequential database commands even with a warm connection. Under a small artificial response delay, eight simultaneous push reservations sharing the same daily counter took 210 ms at p95 in PostgreSQL and 93 ms in Redis. On the client, the clearest saving to test is removing one of three requests per accepted offline edit. For general Inertia users, a background JSON request can quietly consume a success message. Two runtimes reproduced it.

The [default daily cap](../../../src/Inertia.Net.Pwa/README.md#spending-limits) of 1,000 attempts would average just one attempt every 86.4 seconds if spread evenly. For a small app, the interactive sync path and reliable redirects may be worth more than improving burst throughput. For queued notifications, size the work around actual peak arrivals, queue age and expiry.

To reproduce the baseline, check out [the study revision](https://github.com/adzamkomladev/Inertia.Net/commit/d02f6a6) in a separate directory. Version 1.15.4 includes the section split and changes the reservation paths. On the new client, run the offline probe with `SYNC_SNAPSHOT=1` to compare the optional response with the default.

## Recommended order

Effort is a relative estimate. Small means a contained change or example, medium involves multiple components or provider code, large requires a durable or versioned contract. The measurements below are local. Production workload mix, business cost per request, and the number of users affected are unknown.

| Priority | Proposal | Evidence and decision | Effort |
|---|---|---|---|
| 1 | Show shared budget pressure and contention | Existing provider counters miss store delays and retries. Also detect conflicting worker settings. | Small |
| 1 | Reduce PostgreSQL round trips | Group changed rows first, then test a dedicated write path. Highest delayed p95 in this study. | Medium |
| 1 | Preserve redirect messages on selected background routes | Reproduced a missing toast on .NET 10 and 11. Offer a routing recipe immediately. | Small to medium |
| 1 | Show a retry button on failed feed loads | Client support exists in all three frameworks. Cover the network failure in the samples. | Small |
| 2 | Reduce Redis retries under burst load | Eight concurrent reservations used about 7.5 scripts each with delay. Prototype a bounded, atomic operation. | Medium to large |
| 2 | Return an authoritative snapshot after an offline edit | Could save 20 of 60 requests in the successful 20-edit case. Prototype and verify conflict recovery first. | Large |
| 2 | Load documentation articles by section | A temporary article split cut first-page compressed JS by 57–59% but added a request. Verify hydration and navigation. | Medium |
| 2 | Make large DevTools recordings cheaper | An existing switch cuts retained detail. Document it before touching the recorder. | Small |
| 2 | Refresh once props across redirects | Demonstrate two existing mechanisms. No persisted state extension needed. | Small |
| 3 | Investigate workspace metadata, live fan-out, and SSR cache hits | Run representative mixed workloads before changing formats or defaults. | Medium to large |

## 1. What cross-instance spending limits cost

The [store decision](../../../src/Inertia.Net.Pwa/Limits/SharedLimits.cs) combines the daily total, event deadline, device count, per-installation attempts and per-partition rate in a single reservation. A retried provider call consumes another permit. The [sender](../../../src/Inertia.Net.Pwa/Push/InboxSender.cs) checks the binding before and after the shared reservation. A changed binding can consume a permit without a provider call. The [write endpoint](../../../src/Inertia.Net.Pwa/Endpoints.cs) uses a local guard before the shared fixed window. These distinctions matter when comparing metrics with provider invoices.

The [probe](../../../benchmarks/shared-pwa/Program.cs) calls the unchanged store implementations directly. It excludes local rate limiting, device reads, payload preparation, queue waiting and delivery. Each cell shows p50 / p95 in milliseconds. Each value is the median of three per-round percentiles from [84 measured blocks](limits.csv). Each block has 160 measured reservations, following 32 warmups (30 for ten-device batches). Separate scopes, forward / reverse / forward case order, one process. The proxy adds 0 or 2 ms **per server response chunk**. This is a sensitivity test, with proxy overhead even at zero. The actual elapsed time includes scheduling and storage delays.

| Store and delay | Sync allowed | Sync denied | Fresh event | Per device in a 10-device event | 8 concurrent events | Simple counter control |
|---|---:|---:|---:|---:|---:|---:|
| SQLite file | 4.00 / 12.13 | 0.04 / 0.13 | 4.74 / 10.87 | 3.64 / 10.78 | — | — |
| Redis, 0 ms | 2.77 / 8.11 | 0.81 / 4.15 | 2.81 / 7.69 | 3.89 / 9.27 | 25.95 / 64.21 | 1.95 / 5.16 |
| Redis, +2 ms | 7.58 / 12.35 | 3.17 / 7.42 | 8.66 / 13.94 | 8.14 / 14.02 | 46.51 / 92.58 | 4.38 / 7.14 |
| PostgreSQL, 0 ms | 7.72 / 14.74 | 3.80 / 11.58 | 8.63 / 20.88 | 7.12 / 14.86 | 42.60 / 116.77 | 1.62 / 5.14 |
| PostgreSQL, +2 ms | 22.01 / 33.36 | 14.57 / 25.55 | 32.80 / 53.27 | 26.03 / 34.52 | 115.61 / 209.63 | 6.51 / 10.33 |

Sync uses one partition, a 1,000-write test limit or an already full window. Fresh events rotate through 40 partitions. The burst starts eight distinct events together, waits for all eight and repeats 20 times. All contend on the same application and UTC day. The ten-device case sends sequentially to 16 groups of ten. It reports per-device latency. The control is an isolated conditional counter with one minute expiry or reset, using a single SQL command or Redis script. It omits production cleanup, exact retry reporting, compatibility with existing counters and all push policy checks. **The control measures potential headroom. It cannot replace the shared reservation.** Differences across providers also reflect different durability and execution models.

### Show operators what is happening

The [two existing counters](../../../src/Inertia.Net.Pwa/Push/InboxSender.cs#L66-L72) report provider attempts and policy refusals. Add a reservation duration histogram and count logical decisions, store errors, cancellations and Redis compare failures. Use finite dimensions such as provider, operation and outcome. Keep raw and hashed partitions, endpoints, scopes, account IDs and event IDs out of tags. [Microsoft's metrics guidance](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/metrics-instrumentation) explains the cost of large tag sets.

- A read-only admin snapshot could report used, cap, reset time and store time for the configured scope. Return unknown when unavailable or when the app supplies a custom daily hook without read support. No probing by consuming a permit, scanning events, or creating a public route. A stale snapshot must never authorize a send.
- Alert on elevated store latency, store errors and daily exhaustion separately. Compare the configured cap with reservation volume. A queue may also have an independent claim budget, as in [Field Notes](../../../samples/Pwa/InboxDelivery.cs#L90-L115). Adding those counts together would double count a single job.
- Verify with a metrics listener, two app instances, retries, revocation after reservation, cancellation and an unavailable store. Repeated reads must leave allowance unchanged. Check the no-listener allocation cost and prevent one logical attempt from being counted once per internal retry.

### Detect differing limits during a rolling update

All workers need the same scope and configuration. [ReserveDay](../../../src/Inertia.Net.Pwa/Limits/SharedLimits.cs#L89-L102) persists a count and takes the maximum from the caller. For example, with 1,000 counted, a worker configured for 1,000 refuses and one configured for 1,200 can still reserve. Splitting scopes creates independent budgets. This is a consequence of the current contract, derived from code.

A useful follow-up is an optional startup or readiness check comparing an explicit policy version and a digest of effective limits against a deployment-owned setting. Compare scope, provider identity and all shared policy values. Exclude machine-local queue sizes. Keep policy data off the request path. Define who may update the expected policy, how to lower a cap in the middle of a day, and how an old worker is drained. Never reset usage as a side effect of changing limits. Test mixed versions, a lower cap than current use, a stale worker and a database restart. A check in one database cannot discover unrelated instances pointing at the wrong database.

### PostgreSQL

[SqlLimits](../../../src/Inertia.Net.Pwa/Limits/SqlLimits.cs#L49-L129) serializes push reservations on the daily advisory lock. In a warm successful transaction the command sequence is lock, read the current snapshot, delete up to four expired rows, upsert each changed row and commit. A fresh event changes three rows. Independent sync partitions lock separately. Increasing worker count alone leaves the daily critical section in place.

1. Combine the two or three changed rows into **one multi-row upsert**, validate the affected count and keep the lock, subsequent fresh read, bounded cleanup and commit. This targets two fewer commands on a new event. Preserve the existing generic `DbConnection` registration. [Npgsql batching](https://www.npgsql.org/doc/basic-usage.html#batching) is another option for already independent commands if a provider-specific adapter proves worthwhile.
2. For single-key writes only, prototype a conditional [PostgreSQL upsert](https://www.postgresql.org/docs/18/sql-insert.html#SQL-ON-CONFLICT) returning the decision and reset from store time. Test expired windows and blocked transactions. Do not mix a new layout with older writers unless both enforce the same allowance during rollout. Grouping push rows will not accelerate a one-row write.
3. Alternate old and new implementations on identical data. Include heavily expired rows, zero remaining capacity, one hot partition, many independent partitions, 1/8/32 callers and process restarts. Measure lock hold time, database work, connection pool wait, row growth and HTTP p95. Proposed gate for the burst path is at least 20% lower delayed p95 with no material single-caller regression. Any extra accepted operation disqualifies a candidate.

### Redis and SQLite

[RedisLimits](../../../src/Inertia.Net.Pwa.Redis/RedisLimits.cs) reads with server time, makes the decision in .NET and uses a second script to compare and commit. It retries up to 32 times. A refusal needs only the read. The [command counts](limits.csv) show 2 scripts per isolated success, 1 per denial and a median of 7.06 per successful burst reservation at 0 ms or 7.45 at +2 ms. With delay, eight callers finished a median 92.6 operations/s versus 106.2 for sequential fresh events. This experiment provides no reason to raise the retry count.

Start with a fixed-window script, then consider the full push decision only if contention warrants duplicating policy. [Pipelining](https://redis.io/docs/latest/develop/using-commands/pipelining/) cannot remove a dependency on a value the client has yet to read. [Redis scripts](https://redis.io/docs/latest/develop/programmability/eval-intro/) execute atomically and block other work while running. Keep all keys in one cluster slot, validate before the first write, bound input and execution cost, and run randomized decision sequences against the managed implementation. Test cluster routing, request timeouts, old data, midnight and the final permit across multiple processes. Measure unrelated client latency too.

The [runner](../../../benchmarks/shared-pwa/run.py) used Redis 8.2 with append-only persistence, `appendfsync always` and `noeviction`, and PostgreSQL 18 with its container defaults. Recovery after failover depends on [Redis durability settings](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/). The local experiment did not simulate lost acknowledgements or promotion of a stale replica. Never cache permission to send during an outage.

SQLite is a convenient same-host option with a persistent file. [Microsoft.Data.Sqlite runs async methods synchronously](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async). The probe therefore omits the asynchronous burst case for SQLite. Test with separate processes sharing a file, concurrent device writes, lock timeouts, disk pressure and worker starvation before recommending higher concurrency. Retain the [documented deployment boundaries](../../../src/Inertia.Net.Pwa/README.md#share-limits-across-workers). Unconfigured applications retain local limits and queue capacity remains per process.

## 2. Make successful offline sync cheaper

[1.15.3 already reduces requests from 220 to 62 when 100 edits meet a 20-permit allowance](../1.15.3/README.md#offline-writes). This experiment instead isolates an unconstrained successful replay. [Workspace.send](../../../packages/client/src/workspace.ts#L145-L203) gets a session, rechecks the local revision, sends a conditional PUT, persists the matching receipt, then fetches the latest view. A pending refresh cannot reuse the old ETag. This protects against adopting the submitted draft as server truth.

The [browser fixture](../../../benchmarks/after-1.15.3/offline.cjs) uses the built workspace, separate browser contexts, real IndexedDB, 4 KiB text fields, distinct keys and `respectPartitionRetryAfter`. A fetch stub echoes each operation ID in a 204, advances the ETag and optionally waits 25 ms per request. Counts exclude seeding. Each run verifies distinct acknowledged IDs, final revisions and an empty pending queue. Here are the [27 runs](offline.csv) summarized by median elapsed time over three trials per browser and condition.

| Edits | Stub delay | Session / PUT / refresh calls | Index writes | Entries passed to index writes | Chromium | Firefox | WebKit |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 20 | 0 ms | 20 / 20 / 20 | 40 | 800 | 184 ms | 166 ms | 195 ms |
| 20 | 25 ms | 20 / 20 / 20 | 40 | 800 | 1,745 ms | 1,841 ms | 1,983 ms |
| 100 | 0 ms | 100 / 100 / 100 | 200 | 20,000 | 698 ms | 929 ms | 1,159 ms |

These are foreground flush times with a synthetic network. Browser throttling, real stores and service worker scheduling are outside the measurement. The index counters count metadata entries passed to `put`. They do not measure disk bytes or prove that copying dominates elapsed time. The [workspace](../../../packages/client/src/workspace.ts#L19-L99) already stores each full record separately.

### Include the authorized projection in the acknowledgement

For 20 accepted edits, replacing all 20 refreshes would reduce 60 requests to **40**, saving 500 ms of artificial waiting at 25 ms per call before any change in server work or response size. This estimate assumes the current sequential execution. Only the existing client was timed.

- Keep [session validation](../../../packages/client/src/api.ts), revision checks, write limits, per-command preconditions and idempotent receipts. Dropping session checks to save a call could allow replay after a login change.
- The [current contract](../../../src/Inertia.Net.Pwa/Endpoints.cs#L155-L188) returns a status and operation ID. Explore an opt-in command response with an authoritative, newly authorized projection and revision. [RFC 7240 `4.2](https://www.rfc-editor.org/rfc/rfc7240.html#section-4.2) defines `Prefer: return=representation`. [RFC 9110 `9.3.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.4) restricts returning an ETag on a successful PUT when the server transformed the request representation. An explicit POST command contract with a versioned result is an option if PUT semantics do not fit.
- Preserve the existing 204 plus GET for old peers. Only a matching receipt acknowledges the command. If the receipt is valid but projection data is unusable, retain `refreshPending` and fetch again. If the acknowledgement is lost, retry the same operation ID. A duplicate receipt cannot authorize a stale snapshot. A 409 or 412 must retain the draft and refresh for conflict resolution.
- Test cross-tab discard, logout during the request, schema and size limits, a changed server record since the first commit, crash between acknowledgement and refresh, 429 cooldown and a mixed-version deployment. Measure requests, server reads, bytes, foreground p95, and time to the last consistent snapshot. Stop if the extra projection work offsets the saved request.

### Avoid repeatedly rewriting a full metadata list

For a fixed workspace of N records, every successful command writes two indexes of N entries. The all-pending fixture therefore submits 2N² entries. The current cap is 100. Try a compact work queue or per-record metadata only after a trace attributes a significant fraction of flush time to index operations. Preserve atomic revision checks, expiry, retirement, the workspace cap, quota error recovery and migration from older tabs. A successful response carrying a fresh projection could also remove one of the two mutations, so measure that first.

## 3. Redirect state and once props

A real HTTP [Kestrel fixture](../../../benchmarks/after-1.15.3/redirect/Program.cs) used the default cookie store, one cookie jar per scenario and a manual redirect. POST `/save` flashed “Saved” and returned 302 to `/catalog`. [Both .NET 10.0.16 and 11.0.1](redirect.csv) gave the same results.

| Request inserted before following the 302 | What the inserted request saw | Toast at the destination |
|---|---|---|
| None | — | Saved |
| Prefetch of the catalog | No toast | Saved |
| JSON GET of a counter, with or without the AJAX header | The number 12 | Absent |
| Partial catalog GET selecting only posts | Saved | Absent |

[Middleware state loading](../../../src/Inertia.Net/InertiaMiddleware.cs#L78-L87) and [cleanup](../../../src/Inertia.Net/InertiaMiddleware.cs#L307-L327) explain the result. A normal JSON response can clear pending state without displaying it. The partial gets the toast itself. The test forces a particular request order. The frequency of this ordering in real browsers is unknown. [Client PR #3433](https://github.com/inertiajs/inertia/pull/3433) describes a related problem involving a live reload. The [existing protocol exceptions](../../protocol.md#7-flash-clearhistory-preservefragment) cover prefetches, live transport endpoints and DevTools. The [PWA starter](../../../src/Inertia.Net.Templates/content/common/Program.cs#L193-L206) already excludes its companion paths through `UseWhen`.

**Document routing** for read-only background JSON endpoints. Then consider endpoint metadata that skips only the state load, save and clear operations. Keep authentication, authorization, antiforgery, response negotiation and ordinary page visits intact. A marked route redirecting with its own flash must leave pending data untouched. Test cookie, session and MVC TempData stores, validation errors, chained redirects and [output-cache bypass](../../../src/Inertia.Net/InertiaOutputCachePolicy.cs#L205-L213). Exempting all partial requests would hide legitimate form results. Separate background route metadata cannot fix a race between two visits to the same page.

### Once props after edits

[Laravel issue #839](https://github.com/inertiajs/inertia-laravel/issues/839) and [discussion #3064](https://github.com/inertiajs/inertia/discussions/3064) describe a stale selection list. In the [same test](redirect.csv) putting `Fresh()` on a POST share left the held value omitted on the redirected GET. Both `Fresh()` on the destination and switching the once key from `plans-r1` to `plans-r2` returned revision 2. This follows the [.NET writer](../../../src/Inertia.Net/PropsWriter.cs#L1575-L1583) and [client key matching](https://github.com/inertiajs/inertia/blob/v3.12.0/packages/core/src/page.ts#L442-L455).

Document revisioned keys when a cheap authoritative revision exists. Invalidate any server cache separately. Test cross-component redirects, a subsequent visit reusing the new key and deferred props. A durable refresh-on-next-visit API would need expiry, a bounded list, prefetch handling and partial selection rules. Defer that API until applications need more than the recipe.

## 4. Live feeds and upstream features

The [conformance map](../../adapter-conformance.md), [client 3.12.0](https://github.com/inertiajs/inertia/releases/tag/v3.12.0), [Laravel adapter 3.8.0](https://github.com/inertiajs/inertia-laravel/releases/tag/v3.8.0) and [client page types](https://github.com/inertiajs/inertia/blob/v3.12.0/packages/core/src/types.ts#L332-L373) show no missing mandatory page field in this comparison. The following opportunities are based on upstream reports and local examples. Local demand remains unmeasured.

### Give a failed feed load an explicit retry

[Issue #3402](https://github.com/inertiajs/inertia/issues/3402) reports a feed stuck after losing connectivity while the trigger stays visible. [Client #3454](https://github.com/inertiajs/inertia/pull/3454) exposes `failed` and `fetch` through the previous and next slots. The [React](../../../samples/MinimalApi.React/ClientApp/pages/Feed/Index.tsx), [Vue](../../../samples/Mvc.Vue/ClientApp/pages/Feed/Index.vue) and [Svelte](../../../samples/FastEndpoints.Svelte/ClientApp/pages/Feed/Index.svelte) examples render only the list. Add an accessible Retry button using the existing slots. In [Playwright](../../../tests/e2e/specs/pagination.spec.ts), fail one page load, retry the same cursor once, check for unique rows, and scroll again. Cover cancellation and an error page separately because the [client distinguishes those from transport failures](https://github.com/inertiajs/inertia/blob/v3.12.0/packages/core/src/infiniteScroll/data.ts#L169-L212). No server protocol change is needed.

### Measure total reloads before adding timer variation

[Upstream PR #3373](https://github.com/inertiajs/inertia/pull/3373) describes a crowd refreshing the same expensive comments list. For ordinary live props, first consider [publishing common values or sharing a cache fill](../../Inertia.Net.Docs/content/docs/live-props.mdx#L173-L192). For merge and scroll feeds, the [liveReload helper](../../../packages/client/src/inertia-live-reload.ts) offers debounce, a maximum wait and reconnect handling.

A [Node timer experiment](../../../benchmarks/after-1.15.3/reload.mjs) ran the actual helper with a mocked router and clock, 1,000 subscriptions, identical incoming events and a reproducible random offset per subscription. The [React example](../../../samples/MinimalApi.React/ClientApp/pages/Live/Index.tsx#L34) uses a 2-second maximum wait. Here are the [dispatch counts](reload.csv) in fixed 50 ms bins.

| Debounce / deadline | One event, peak | One event, p95 delay | 20 events at 100 ms intervals, peak | Burst total |
|---|---:|---:|---:|---:|
| 250 ms / 2 s | 1,000 | 250 ms | 1,000 | 1,000 |
| 250–749 ms / 2 s | 116 | 729 ms | 1,000 | 1,000 |
| 250–1,249 ms / 2 s | 64 | 1,209 ms | 1,000 | 1,000 |
| 250–749 ms / 1,500–1,999 ms, same offset | 116 | 729 ms | 116 | 1,794 |

During a sustained burst every fixed deadline synchronized the whole group again at 2 s. Varying both timers lowered the peak while raising total calls by 79.4%. These are timer dispatches. Actual HTTP arrivals, database work and time to visible updates need a browser and server test. Keep defaults. Test both transports with background tabs, active visits and reconnections before considering an option. [1.15.3's existing recovery test](../1.15.3/README.md#feed-recovery) measures one tab.

### Track linkable dialogs and split views

A [production user](https://github.com/inertiajs/inertia/pull/3236#issuecomment-6607879440) described using layer routes on a fork. The [maintainer moved Layers back to draft](https://github.com/inertiajs/inertia/pull/3236#issuecomment-6572258457) while exploring a lower-level primitive. Wait for a tagged client and [reference implementation](https://github.com/inertiajs/inertia-laravel/pull/903) to agree before implementing fields. Then test direct links, SSR, PathBase, browser history, close-with-flash and fallback navigation before expanding the [.NET page writer](../../../src/Inertia.Net/InertiaPageWriter.cs#L272-L320), testing helpers and DevTools.

## 5. Server-side performance

### Large DevTools recordings

[The existing recording probe](../../../tests/Inertia.Net.Benchmarks/PerfReviewProbe.cs#L481-L561) renders a nested page where each row includes a token field for redaction. We compared disabled recording, full capture and `MaxResponseBytes = 0`. The 64 and 256 arguments are workload labels. The actual serialized pages were 38,864 and 158,714 bytes. These [measurements](devtools.txt) show median process-wide allocated bytes per call across four warmed blocks. A sample serialized entry gives a separate measure of retained detail. Neither is a measurement of peak resident memory.

| Page bytes | Recording off | Recording on | Capture capped at zero | Sample entry, full → capped |
|---:|---:|---:|---:|---:|
| 38,864 | 216 | 937,600 | 539,882 | 216,691 → 141,007 |
| 158,714 | 224 | 2,331,963 | 762,669 | 447,474 → 141,010 |

[Recording defaults to Development when registered](../../../src/Inertia.Net/InertiaDevTools.cs#L22-L76). For large pages, document `ExcludePaths` or a lower response limit first. Setting the limit to zero loses body and prop-value detail. It leaves status, component, timing and work information. The setting does not reduce bytes sent to the browser. The fixture reuses a context with a null response stream. Individual wall times on this shared host varied too much for a production speed claim.

For both capped samples, the serialized `props` metadata measured 84,113 bytes and `propWork` measured 55,732 bytes. Together they account for about 99% of each entry. Both already report truncation. [The recorder tracks up to 512 paths](../../../src/Inertia.Net/DevToolsWork.cs#L10-L46), [writes work details for those paths](../../../src/Inertia.Net/DevToolsWork.cs#L157-L176) and [serializes prop metadata separately](../../../src/Inertia.Net/InertiaDevTools.cs#L979-L1004).

Prototype an opt-in detail limit for repeated nested rows. Compare 32, 128 and 512 paths and a top-level-only mode. Prioritize user-defined loaders, skipped props and cache outcomes over repeated plain array leaves. Keep the existing default, truncation flag, redaction of nested values and omission of sensitive size information. Test a sensitive field beyond the recorded prefix, identical rendered responses, valid extension output, Native AOT and zero additional work when recording is disabled. Skip new public settings if the existing path exclusions solve the workload.

### Keep SSR cache policy workload-specific

In the [1.15.3 HTTP comparison](../1.15.3/README.md#http-latency), combined PostgreSQL reads on a miss moved p95 from 39.67 to 22.50 ms versus 1.15.2, but the 100%-hit workload measured 14.59 ms with combined reads versus 13.16 ms under the 1.15.3 default. Hit p95 exceeded the old baseline in 11 of 15 blocks. Leave combined reads opt-in. Repeat with 50%, 90% and 99% hits, realistic dependency counts, refreshes and invalidations. Track database CPU, commands per page, pool waits, hits, TTFB and p99. Percentiles of mixed traffic cannot be derived by averaging the separate hit and miss percentiles.

The same [release evidence](../1.15.3/README.md#allocation-per-call) shows the ordinary middleware path at zero incremental bytes and 32 nested fields at 184 bytes versus 4,480 for dotted fields. Prefer nested input where convenient. Revisit dotted expansion only with traces showing it matters. [Changed rows and warm deferred props](../../plan-performance-features-2026-12-25.md) and [shared PostgreSQL event reads](../1.15.3/README.md#postgresql-live-with-a-local-cache) already shipped.

## 6. Reduce the cost of the first documentation visit

The [documentation page resolver](../../Inertia.Net.Docs/ClientApp/lib/page-content.ts) eagerly imports all 58 articles. [The Vite configuration](../../Inertia.Net.Docs/vite.config.ts#L82-L86) calls out the benefit for navigation. During the normal production build the article chunk alone was 4.06 MB before compression.

A [temporary client build](../../../benchmarks/after-1.15.3/docs.py) used one dynamic import per article behind a lazy React component. For each page the script sums unique JavaScript files reachable from the app entry, Docs/Show, the article and their static dependencies in the Vite manifest. Each file was gzipped separately at level 6. The [byte counts](docs.csv) exclude HTML, fonts, CSS, optional search and server-side code.

| Articles loaded | Current JS files | Split JS files | Current gzip bytes | Split gzip bytes | Change |
|---|---:|---:|---:|---:|---:|
| Introduction | 5 | 6 | 604,102 | 250,600 | −58.5% |
| Installation | 5 | 6 | 604,102 | 256,317 | −57.6% |
| PWA | 5 | 6 | 604,102 | 262,100 | −56.6% |
| All articles, each file counted once | 5 | 63 | 604,102 | 645,962 | +6.9% |

This measures build output only. The client trial used a blank loading fallback. It has no production hydration or navigation guarantees. A cold visit needs another request and a long session could fetch many additional files. Test section-sized bundles alongside the current design and this per-article variant. Keep the [embedded QuickJS renderer](../../Inertia.Net.Docs/ClientApp/embedded.tsx) synchronous, preload the initial article when known, and avoid blank content during transitions. Check direct URLs, anchors, back/forward navigation, hydration warnings and offline failures. Measure first paint, interaction latency, total transferred bytes and time until the next article is visible at cold and warm cache. Prefer the current behavior if common multi-page visits regress.

## Reproduction and limits

Run from the root of this research commit on a disposable development machine. The study used Linux x64, SDK 11.0.101, .NET 10.0.16 for timing, .NET 11.0.1 for the second redirect probe, Node 26.15.1, Bun 1.5.0, the committed client and Playwright lockfiles, Python 3.12 and Docker. Install the Playwright host dependencies before running the browser probes. [Offline results](offline.csv) include browser versions. [The build configuration](../../../Directory.Packages.props) pins the database clients.

```sh
dotnet build Inertia.Net.slnx -c Release -warnaserror
python3 benchmarks/shared-pwa/run.py > limits.csv

(cd packages/client && npm ci && npm run build)
(cd tests/e2e && npm ci && npx playwright install chromium firefox webkit)
node benchmarks/after-1.15.3/offline.cjs > offline.csv
node benchmarks/after-1.15.3/reload.mjs > reload.csv

(cd docs/Inertia.Net.Docs && bun install --frozen-lockfile && bun run build)
python3 benchmarks/after-1.15.3/docs.py > docs.csv

project=benchmarks/after-1.15.3/redirect
dotnet build "$project/Probe.csproj" -c Release -warnaserror
echo 'runtime,case,held_key,intervening_response,flash_after,plans_after,key_after' > redirect.csv
for tfm in net10.0 net11.0; do
  dotnet "$project/bin/Release/$tfm/Probe.dll" >> redirect.csv
done

b=tests/Inertia.Net.Benchmarks/bin/Release/net10.0/Inertia.Net.Benchmarks.dll
for size in 64 256; do
  for mode in off on; do
    dotnet "$b" --perf-review devtools "$mode" "$size" 1 4
  done
done > devtools.txt
for size in 64 256; do
  dotnet "$b" --perf-review devtools capped "$size" 1 4
done >> devtools.txt
```

The store runner creates a temporary SQLite file plus isolated loopback containers and collects Redis command statistics using `INFO`. This diagnostic permission is local to the benchmark. [The package](../../../src/Inertia.Net.Pwa.Redis/README.md) does not require it. Run away from UTC midnight, use a quiet host, keep trials within the fixed windows, and repeat before making deployment choices. No live push provider, real user records, billing, managed-store failover or production traffic were involved.

The strongest signals are reproducible request and command counts and observed state transitions. Treat timings as workload-specific. For shipping decisions repeat on isolated machines with representative durability settings, separate application processes and real network paths. Preserve the [integration tests](../../../tests/Inertia.Net.IntegrationTests/PwaTests.cs) across PostgreSQL, SQLite, Redis and Redis Cluster. Confirm the last permit remains exclusive, an unavailable store stops protected work, and the same 429 cooldown and receipt semantics survive retries and restarts.
