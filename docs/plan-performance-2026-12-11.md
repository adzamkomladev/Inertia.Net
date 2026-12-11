# Performance plan: SSR, caching, props, live props and the core, round 3 (research, 2026-12-11)

Status: research only; nothing is implemented. Round 4 (startup, props, caching, SSR, SSE) is at the end. The base is `perf/1.13.3` at `c041477`, which is v1.13.3 plus embedded SSR object results and the `InertiaSsrHttp` switch.

This plan follows [plan-performance-2026-12-10.md](plan-performance-2026-12-10.md), which shipped in 1.13.3. It does not repeat any item that plan shipped, dropped or rejected. IDs restart in each area; when one is cited from outside its section, it carries a "this round" or "last round" prefix.

## Method

The same five areas were profiled again in parallel and from scratch, each in its own worktree:

- SSR;
- caching;
- props;
- live props;
- the core request path.

This round also tested what the last one skipped:

- a real Node sidecar, end to end;
- real Redis 8.2 and PostgreSQL 18, for the cache stores and the live backplanes;
- realistic DTO pages and EF Core paging;
- the flash and errors round trip.

Every idea has a trial patch and before/after numbers. The patches, probes and findings are in [evidence/perf-2026-12-11/](evidence/perf-2026-12-11/), and each patch applies cleanly to `c041477`; this was checked with `git apply --check`.

The investigations ran at the same time, so the box was loaded (load average 6–29). As before, the ranking rests on numbers that load does not change: user-mode instructions, exact allocated bytes, statement, command, send and round-trip counts, server CPU from pg_stat_statements and cgroups, and RSS. Wall-clock figures come only from paired, interleaved runs, and are estimates until they are measured again on a quiet machine.

Size: S means hours, M means a day or two, and L means a week or more.

## Summary

The library's own CPU is no longer where the time goes. Large pages are bound by System.Text.Json, SSR by Node (about 95% of a render's instructions), and live fan-out by the kernel. This round's biggest findings fall into two groups: **two robustness bugs in live props**, and **round trips to Postgres**.

| Area | Item | Gain |
|---|---|---|
| Live | L1 Redis inbox overflow (bug) | A 1,000-publish burst: 366–487 dropped messages and 1,000 streams reloaded → 0 and 0 |
| Live | L2 a stalled SignalR client blocks its instance (bug) | Healthy clients starved about 10 s → p99 9–12 ms |
| Core | G4 the XSRF memo's `.Count` takes every lock (regression from 1.13.3) | 111.9k → 1.1k instructions per memo insert when the memo is full |
| Caching | C1 + C2 fill "if absent" in one call, plus Postgres write batching | Page with 16 misses: Postgres CPU −63 to −75%, statements 33 → about 4 |
| Core | G1 remember the state cookie the store just wrote | Flash round trip −24%, errors round trip −22% |
| SSR | S1 HTML framing over HTTP (needs our own Node server) | Per render −12% (React) to −36% (Svelte) of total instructions |
| Props | R2 plain lists in one `Serialize` call | 1,000-row list −10.7%, close to the STJ floor |
| Core | G7 recommend ReadyToRun (docs) | Inertia's startup cost −44% |

## Live props

The last round only used in-memory backplanes. Against real Redis and Postgres, two failure modes turned up that cost far more than any CPU item.

### L1. Redis inbox overflows on bursts (S, bug)
The Redis subscription's inbox holds 256 messages (`src/Inertia.Net.Redis/RedisLiveBackplane.cs:191`; the inbox type is at `src/Inertia.Net/LiveBackplane.cs:250`). A burst of 1,000 publishes from instance A to a cold instance B made B drop messages, resync, and close every stream.

The fix has two parts:

- raise the capacity to 10,000 messages, bounded by 64 MiB;
- once a gap is queued, take nothing new until the inbox drains, so one overload produces exactly one gap.

The Postgres inbox gets the same gap handling.

Measured (B with 1,000 SSE streams, paired ×2):

| | Before | After |
|---|---|---|
| Messages dropped on B | 366–487 | 0 |
| Resyncs | 2–3 | 0 |
| Streams closed and reloaded | 1,000 | 0 |

In process, a 20,000-message burst at 50 µs per delivery went from 136 resyncs to 1.

Verified: one new unit test; `LiveBackplaneTests` 38/38; the Redis tests pass. Risk: queued memory is now bounded by bytes, up to 64 MiB, instead of by 256 messages. Patch: `live/live-redis-inbox.patch`.

### L2. One stalled SignalR client blocks everyone on its instance (S, bug)
`SignalRLiveTransport.DeliverAsync` (`src/Inertia.Net.Live.SignalR/SignalRLiveTransport.cs:49`) returns the group send, and the relay awaits each delivery in order (`LiveBackplane.cs:317, 398`). One client that stops reading stalls every publish until SignalR's 30 s client timeout fires. The fix is to stop awaiting the group send.

Measured with 1 stalled client, 9 healthy clients and 2,000 × 16 KB publishes:

| | Before | After |
|---|---|---|
| Time for 2,000 publishes | 17.4–20.6 s | 7.0–7.2 s |
| Healthy clients | received nothing for about 10 s | p99 9–12 ms |

With a backplane, the stall also fills the inbox, which feeds L1.

Verified: integration tests 57/57 on net10.0 and net11.0. Risk: per-connection order depends on SignalR's write lock being first-in, first-out (it is today), and writes for a stalled client queue up until its timeout. Needs a regression test that fails on today's code. Patch: `live/live-signalr-nonblocking-send.patch`.

### L3. Postgres backplane: no `DISCARD ALL` per publish (S)
When the backplane builds its own pool from `ConnectionString`, set `No Reset On Close` (`PostgresLiveBackplane.cs:40`). This is the cache store's C1 from last round, applied to the backplane.

Measured: statements per publish 2 → 1; server time per publish 30–178 → 6–20 µs. A data source the app registers is left alone and only documented. Patch: `live/live-pg-noreset.patch`.

### L4. One fewer copy per publish (S)
`LiveWire.Write` writes into a pooled buffer, and Postgres table mode binds the body as `ReadOnlyMemory<byte>` (`LiveBackplane.cs:81`, `PostgresLiveBackplane.cs:179`).

Measured, allocation per write:

| Payload | Before | After |
|---|---|---|
| 100 B | 984 B | 528 B |
| 2 KB | 4,784 B | 2,424 B |
| 64 KB | 128,784 B | 64,424 B |

The agent's findings file says the wire bytes are identical, but its report says it did not compare them byte for byte. Add a byte-comparison test before shipping. Patch: `live/live-wire-pooled-write.patch`.

### L5. Smaller SSE channel dictionaries (S)
Create each channel's member dictionary with concurrency level 1, since writers already hold a lock (`src/Inertia.Net.Live.Sse/SseLiveConnections.cs:35`).

Measured: idle heap per stream with 3 private channels is 16.3–16.8 → 14.7 KB on 8 cores, and 23.4–25.3 → 14.8 KB with 64 cores. The saving grows with the core count. Patch: `live/live-sse-channel-dict.patch`.

### L6. Stale pooled connection after a Postgres restart (S, backlog, not trialled)
After a Postgres restart, 1 in 30 publishes failed on a stale pooled connection. Retrying once on a broken connection, or validating connections in the pool, would fix it. Not measured further.

### Live: looked at and left alone
- **Round trips:** Redis makes 1 `PUBLISH` per publish. Postgres messages over 7,900 B go through the table and keep their values, so there is no reload herd.
- **Latency, instance A to B:** p50 at 100 B is 1.1 ms on Redis and 1.3 ms on Postgres. At 64 KB it is 1.7 ms on Redis and 4–6 ms through the Postgres table.
- **Fan-out to 1,000 subscribers over Redis:** about 62% of the CPU is the kernel. Allocation per publish is 19.7 KB for SSE and 2.0 MB for SignalR, which is SignalR's own code.
- **Idle memory per connection:** SSE 13.2–15.0 KB of heap, SignalR 31.8–33.8 KB. The docs already recommend SSE for large audiences.
- **Custom backplane:** about 5 KB and 40 µs per message over none, which is inherent to the byte contract.
- **Outages:** a Redis or Postgres restart gives exactly one resync. Redis paused for 20 s lost nothing.
- **Rejected:** batching `pg_notify`. Postgres merges identical notifications within one transaction, so a value that goes 1 → 2 → 1 would end at 2.
- **Rejected:** removing the Redis pump thread hop. Its reconnect handling depends on it.

## Caching

### C1. A fill stores "if absent" in one call (S–M)
`StoreIfAbsentAsync` (`src/Inertia.Net/InertiaPageWriter.cs:1086`) reads the key and then writes it. That is two round trips, with a race between them. The change adds an internal `IInertiaAddStore` and an `ifAbsent` flag on `InertiaCaching.SetAsync` (`InertiaCache.cs:485`):

- **Redis:** the existing scripts gain an `EXISTS` guard.
- **Postgres:** the upsert becomes `DO UPDATE WHERE` the row has expired or its first byte differs.
- **Custom stores:** keep the read-then-write path.

Measured:

| Page | Before | After |
|---|---|---|
| Postgres, 16 misses: statements | 33 | 17 |
| Postgres, 16 misses: Postgres CPU | 8.7 ms | 5.8–5.9 ms (−33%) |
| Postgres, 16 misses: client allocation | 120 KB | 85 KB |
| Redis, 16 misses: GETs | 16 | 0 |
| Redis, 16 misses: client allocation | 68.4 KB | 56.7 KB |

Risks:

- The miss path records one fewer `inertia.cache.prop.lookups` measurement. Decide whether that counts as a metrics change.
- A Redis value that cannot be decoded now blocks fills until it expires; today it is overwritten.

Patch: `cache/cache-fill-add-one-call.patch`.

### C2. Postgres write batching, group-commit style (M; builds on C1)
The first write runs alone, as today. Writes that arrive while it is in flight go together in one `NpgsqlBatch`, as an `unnest` upsert (`PostgresInertiaCacheStore.cs:224`).

Measured on a page with 16 misses:

| | Before | After |
|---|---|---|
| Postgres CPU | 8.2–9.9 ms | 2.0–2.9 ms (−63 to −75%) |
| INSERTs per page | 16 | 2.3 |
| Client allocation | 120 KB | 55 KB |
| Pool connections | 16 | 2 or fewer |

A lone write is unchanged.

Risks:

- Each instance's writes queue behind one statement, so a slow write delays the others.
- One failing batch fails every write in it.

**Before shipping, measure it under many concurrent requests, with large values in a batch, and behind PgBouncer.** None of these were run. Patch: `cache/cache-pg-write-batching.patch` (includes C1).

### C3. Postgres bulk read returns the key's position (S)
`SELECT array_position($1, key), value` instead of reading back and looking up the key strings (`PostgresInertiaCacheStore.cs:137, 211`).

Measured: a 16-key read allocates 12.1 → 9.4 KB (−21%); Postgres time is unchanged. Patch: `cache/cache-pg-bulk-read-by-position.patch`.

### C4. Skip LINQ when the only tag is the implied kind tag (S)
`RedisInertiaCacheStore.cs:349`, `PostgresInertiaCacheStore.cs:241`. A Redis write allocates 1,842 → 1,606 B and a Postgres write 3,262 → 3,125 B. Patch: `cache/cache-write-implied-tag-fastpath.patch`.

### Caching: looked at and left alone
- **Hits splice raw bytes** with no re-parse (except under `PreserveBigIntegers`). The memory store makes no copy and Redis and Postgres make one. Pages with two or more cached props make one round trip.
- **A memory L1 in front of Redis or Postgres:** client cost per 16-prop hit page is 160k instructions against about 300k, plus one round trip saved. It needs invalidation fan-out across instances (size L) and was not trialled. Candidate for a later feature.
- **A partial GIN index:** no CPU gain, only a smaller index.
- **Postgres SSR cap sweep:** about 3.5 µs per write, amortized.
- **A plain Redis SET instead of the script:** 3.7 µs against 20.3 µs, but it loses the atomic tag-index cleanup and conflicts with C1.
- **Rejected:** a Postgres bulk read through `unnest ... WITH ORDINALITY`. Postgres time went from 104–109 to 162–201 µs.

## Core request path

### G4. The shipped XSRF memo takes every lock on each insert (S, regression from 1.13.3)
`InertiaAntiforgery.cs:214` calls `memo.Count` before each insert. A default `ConcurrentDictionary` grows its lock array with the table, and `.Count` takes every lock. That costs 1.1k instructions on a small table and 111.9k at 4,096 entries. The fix is a fixed lock count, or the store's own counter as in G1.

It costs once per memo miss, which is one per user per minute. The in-app scale is estimated, not measured. Patch: `core/core-af-memo-locks.patch`; it shares a line with G3, and `core/core-combined.patch` holds both.

### G1. Remember the state cookie the store just wrote (M)
`InertiaStateStore.cs:48-56, 72-77, 95-104`. The store remembers each cookie it writes, up to 4,000 characters, together with its plaintext, for up to 1,024 entries. A remembered cookie that comes back once within 60 s is read without Data Protection. A replayed or unknown cookie is decrypted as before.

Measured:

| Round trip | Before | After |
|---|---|---|
| Flash: instructions | 369k | 280k (−24%) |
| Flash: allocation | 12,082 B | 10,650 B |
| Errors: instructions | 400k | 310k (−22%) |

A full memo shows no slowdown.

Risks:

- It only helps when the next GET reaches the same process; without sticky sessions it gains nothing and costs nothing.
- A Data Protection key revoked within the 60 s window can still be read once.
- Memory is estimated at 1–2 MB at most.

Needs a decision (see [Decisions](#decisions)). Patch: `core/core-state-memo.patch`.

### G3. Fewer allocations on lazy-antiforgery page loads (S)
`InertiaAntiforgery.cs:191, 200`:

- check that a content type exists before `HasFormContentType`;
- read the user from `IHttpAuthenticationFeature`;
- use a tuple as the memo key.

Measured: an HTML page with valid cookies allocates 2,873 → 1,801 B (−37%) and runs 105k → 101k instructions. Same check, same identity key. Patch: `core/core-af-lazy-allocs.patch`.

### G2. Read the state with `Utf8JsonReader` (S)
`InertiaStateStore.cs:243`. In isolation, restoring state goes from 19.5k to 11.1k instructions. On the server it is about −2%, which is near noise. Adds tests for malformed input. Patch: `core/core-state-restore-reader.patch`.

### G5. Short-cut local-path redirects (S)
`InertiaMiddleware.cs:208`. A path like `/x` (but not `//x`) is treated as same-origin before `Uri.TryCreate`, which on Unix parses it as a `file:` URI. A 303 allocates 568 → 456 B. Tests cover `/` and `/\dashboard`. Patch: `core/core-redirect-local-path.patch`.

### G6. Load fewer assemblies at startup (S)
`System.Diagnostics.Process` and `System.Diagnostics.StackTrace` load only when the Vite dev server or DevTools is used (`ViteDevServer.cs:18-27`, `InertiaResult.cs:40-60`). Assemblies loaded: 95 → 93. Startup to first response: −1%. Patch: `core/core-startup-lazy-loads.patch`.

### G7. Recommend ReadyToRun in the docs (S, docs)
Instructions from launch to the first response:

| Build | Plain app | Inertia app | Inertia adds |
|---|---|---|---|
| JIT | 863–875M | 1,405–1,409M | 545M |
| ReadyToRun | 828–832M | 1,135–1,138M | 307M (−44%) |

No page in the docs mentions ReadyToRun today.

### Core: looked at and left alone
- **Data Protection itself:** Unprotect 83.8k and Protect 98.6k instructions. On .NET 11 these drop to 66.9k and 85.4k with no work. Protect on the redirect POST is required.
- **Non-Inertia requests:** about +5k instructions. A JSON visit costs 79k and 792 B; a 409 costs 39.8k.
- **MVC:** +13k instructions, all in MVC's action invoker.
- **Precognition and valid POSTs:** dominated by model binding.

## SSR

About 95% of each render's CPU is in Node: 3.3–3.6M instructions against .NET's 175–194k for React todos-25. .NET serializes the page once and reuses that buffer as the request body. Node parses it, writes it again into `<script data-page>`, and `JSON.stringify({head, body})` escapes everything a third time; .NET then unescapes it.

### S1. Accept the embedded engines' HTML framing over HTTP (M, plus a Node server)
`SsrGateway.cs:661` would accept the embedded engines' result format: `0x00`, the head length (u32 LE), the head, then the body. JSON responses keep working, because JSON never starts with `0x00`.

Measured per render, stock JSON against a Node server that skips `JSON.stringify`:

| Page | .NET instructions | Node instructions |
|---|---|---|
| React todos-25 | 184k → 78k | 3.32–3.37M → 3.02–3.06M |
| Svelte todos-100 | 501–508k → 101–108k | 4.03–4.08M → 2.83–2.86M |

Total per render: −12% for React and −36% for Svelte. Head and body bytes are identical on 3 pages × 2 frameworks, and the 200 SSR tests pass.

**The catch:** the stock `@inertiajs` server cannot produce this format. Shipping it means a Node server of our own in the templates, which has to keep `/health`, `/shutdown`, the ready line, JSON error bodies and BigInt revival. The reference is `ssr/server.mjs` with `SSR_VARIANT=raw` in `ssr/ssr-probe-and-helpers.patch`. Needs a decision. Patch: `ssr/ssr-http-html-framing.patch`.

### S2. Grow the buffer when a chunked response fills it (S)
When the buffer is full, `SsrGateway.cs:645` reads 1 byte at a time, so every later read goes through the connection's 4 KiB buffer. React todos-100: −1.5% .NET instructions, and receive calls drop from 10 to 6.7 per render. It no longer matters if S1 ships. Patch: `ssr/ssr-chunked-read-growth.patch`.

### S3. Docs: one Node process renders on one core (S, docs)
Measured at concurrency 8:

| Setup | Renders/s |
|---|---|
| 1 instance | 1,465–1,800 |
| 4 instances | 2,921–3,739 |
| `cluster: true` with 4 workers, against 4 instances | 1,659–2,255 against 2,254–3,478 |

The cluster mode also spreads load unevenly. Each instance costs 100–160 MiB of RSS. The default stays 1, because a build that ignores `INERTIA_SSR_PORT` breaks with more instances. Patch: `ssr/ssr-docs-node-instances.patch`.

### SSR: looked at and left alone
- **QuickJS object results (shipped in c041477), first local numbers:** React −1.7% and Svelte −11.7% instructions per render. QuickJS React takes 16× Node's instructions.
- **Turning off thread-pool spinning:** CPU per render at concurrency 1 dropped 1.97 → 1.09 ms, but throughput at concurrency 8 fell in 3 of 3 pairs.
- **Node GC flags (`--max-semi-space-size`, `--single-threaded-gc`):** no gain.
- **Bun 1.4.5:** slower in 3 of 3 pairs, though at 65 against 125 MiB of RSS.
- **Unix domain sockets:** the stock server can't listen on one; the gain is estimated at a few µs against 300–700 µs of Node CPU.
- **A raw-socket client instead of `HttpClient`:** estimated under 2% after S1.
- **The keep-alive race** (Node closes idle connections after 5 s, .NET keeps them 1 min): no fallbacks in 30 renders timed at the edge.
- **Not run:** the V8 engine, because the local library is ABI 1 and a rebuild needs the V8 download.

## Props

There are no big hotspots left. On a typical page, Inertia's own walk is about 16% of samples and System.Text.Json about 60%. Large DTO lists cost about 20k instructions more than System.Text.Json alone.

### R2. Write lists of plain objects in one `Serialize` call (S–M)
`PropsWriter.cs:909` and `InertiaPageWriter.cs:422`. A materialized `IList` of non-polymorphic objects whose `object` members hold no props is serialized in one call instead of item by item. This does not apply with number handling, a `ReferenceHandler` or a DevTools capture.

Measured: 1,000 rows 2.994M → 2.673M instructions (−10.7%), against an STJ floor of 2.66M. Allocation goes up by 312 B; every other row is within ±0.2%. Two new tests. Risk: the list is enumerated twice. Patch: `props/props-plain-lists-one-call.patch`.

### R1. Pre-encode the fixed metadata names (S)
The once, scroll and live metadata names become `JsonEncodedText` (`PropsWriter.cs:28-32` and others). 20 once props −6.2%, 100 once props −7.9%, a typical page −0.7%. Same bytes. Patch: `props/props-metadata-encoded-names.patch`.

### R3. Cache `MakeGenericMethod` in the EF Core keyset builder (S)
`KeysetExpression.cs:23, 80, 89`. A single-key cursor page drops −2% instructions and 424 B. Patch: `props/efcore-keyset-generic-method-cache.patch`.

### R4. Docs: the generated fast path (S, docs)
The source-generated fast path costs 1.27M instructions per 1,000 rows, against 2.07M on metadata (−39%). Inertia only uses it when the app's JSON context options match its own (`InertiaPageWriter.cs:439`). Document how to qualify.

### Props: looked at and left alone
- **Deep nesting:** no penalty per level.
- **Parallel planner:** +24% instructions, but it is opt-in and loader-bound.
- **More than 64 once or deferred props:** the pools are rebuilt each render, by design.
- **EF Core `ToPageAsync`:** +3% over a hand-written query; `CompiledPager` is 19% cheaper.
- **Hoisting the per-item type lookup:** about 60 instructions per item.
- **Not measured:** MongoDB helpers, `BigIntegerConverters`, and EF Core on Postgres.

## Decisions

Four items change behavior, or add something we must maintain, so they needed an answer before they ship. Each is explained below in plain terms.

**Decided on 2026-12-11:**

1. **S1:** .NET side only. The gateway accepts the HTML framing, and the templates keep the stock `@inertiajs` server. We do not ship our own Node server for now.
2. **G1:** off by default. The flash and errors memo ships behind an option that apps turn on themselves.
3. **C2:** load-test first, under concurrency and behind PgBouncer. If it holds up, it becomes the default.
4. **C1:** ship it, and make the write also replace values it cannot read, so a damaged entry never sticks. The metric change goes in the CHANGELOG.

### 1. Should we ship our own Node SSR server? (SSR S1)

**What happens today.** When a page is rendered on the server, .NET sends the page data to a small Node program that comes from the `@inertiajs` package. Node turns the page into HTML. Then it packs the head and body into JSON text, which means escaping every quote in the HTML, and .NET unpacks it again. That pack-and-unpack step does no useful work, and it costs CPU on both sides.

**The improvement.** Node could send the HTML as it is, in the simple format our embedded V8 and QuickJS engines already use. Each render would then cost 12% less CPU for React and 36% less for Svelte. Node is most of the cost of a render, so this is the only big lever left on SSR CPU.

**The catch.** The stock `@inertiajs` server can only send JSON. To use the new format, the templates would ship a small Node server file of our own instead. That file must keep working through `@inertiajs` updates. It also has to keep:

- the health check and shutdown endpoints;
- the "ready" line;
- error reporting;
- BigInt support.

The .NET side would accept both formats, so existing apps and the stock server keep working either way.

**The choices.**

- **(a) Opt-in first.** .NET accepts the new format, and the templates offer our server as a choice. After one release, it becomes the default.
- **(b) Default now.** New apps use our server from the start.
- **(c) .NET side only.** Nothing changes for users yet.

Round 4 is building a realistic prototype, so its real size and maintenance cost will be known before any code ships.

### 2. Should the server remember the flash cookie it just wrote? (Core G1)

**What happens today.** After a form POST with a flash message or validation errors, the server redirects. It keeps the message in an encrypted cookie, and on the next request it decrypts that cookie with ASP.NET Data Protection. The decryption is the expensive part.

**The improvement.** For 60 seconds, the server process remembers each cookie it wrote and what is inside it. If the very next request brings back exactly that cookie, the server skips the decryption. That saves 22–24% of the CPU for the whole round trip, which happens on every form submit with a message or with errors.

**The trade-off.** If an administrator revokes a Data Protection key, a cookie that the same server wrote less than 60 seconds earlier can still be read once.

- That cookie only ever holds the app's own flash message or validation errors, never credentials.
- The match is on the full encrypted string, so an attacker cannot forge or replay their way in.
- It only helps when the next request reaches the same server: one instance, or sticky sessions. Elsewhere it does nothing, and costs nothing.
- Memory is capped at about 1–2 MB.

**The choices:**

- (a) on by default, with an option to turn it off;
- (b) off by default, with an option to turn it on;
- (c) don't ship it.

### 3. Should Postgres cache writes be batched? (Caching C2)

**What happens today.** When a page has several cached props that are not in the cache yet, each value goes to Postgres as its own INSERT, on its own connection.

**The improvement.** The first write goes out at once. Writes that arrive while it is in flight are grouped into one statement. On a page with 16 cache misses, Postgres uses 63–75% less CPU, and the page uses 2 connections instead of 16. A single write is unchanged.

**The risks.**

- Within one app instance, cache writes wait in line behind the statement in flight, so one slow write delays the others.
- If a batch fails, every write in it fails. Because this is a cache, nothing is lost: those values are loaded again on the next miss.
- It has not yet been tested with many users at once, or behind PgBouncer.

**The choices:**

- (a) load-test it, then make it the default;
- (b) ship it as an opt-in setting;
- (c) don't ship it.

### 4. Are the two side effects of the one-call cache fill acceptable? (Caching C1)

**What happens today.** When a cached prop misses, the server loads the value, asks the store "is it there now?", and then writes it. That is two round trips, and two servers can race between them.

**The improvement.** One atomic "write if absent" call. On a page with 16 misses, Postgres runs 17 statements instead of 33, and Redis makes no extra GET calls instead of 16.

**The two side effects.**

- The `inertia.cache.prop.lookups` metric records one fewer lookup per miss, because the extra read no longer happens. Dashboards that show lookups or a hit rate will shift a little, and the new numbers are arguably more accurate.
- Suppose Redis holds a damaged value for a key (in the current format version). Today a miss overwrites it. After the change, the fill sees that something is there and skips the write. The prop then loads from its source, uncached, until that entry expires. Pages stay correct; only caching of that one key is lost for a while.

**The choices:**

- (a) accept both, and note them in the CHANGELOG;
- (b) also have the write replace values it cannot read, at the cost of a slightly bigger script;
- (c) don't ship it.

## Order of work

| Phase | Items | Why together |
|---|---|---|
| 1 | L1, L2, G4 | Bugs in released code; small; need regression tests that fail on 1.13.3 |
| 2 | L3, L4, L5, C3, C4, G3, G5, G6, S2, R1, R3 | Small, no API or behavior change, patches ready |
| 3 | C1, R2, G2 | Internal changes with new tests; C1 needs decision 4 |
| 4 | C2, G1 | Need decisions 2 and 3, and measurements under load (C2) and across instances (G1) |
| 5 | S3, G7, R4 | Docs |
| 6 | S1 | Only if decision 1 is yes: the Node server, templates and Playwright |
| Backlog | L6, the memory L1 cache in front of Redis or Postgres | Not trialled |

Every item ships with:

- a regression test;
- a CHANGELOG entry;
- README and docs-site updates where behavior or guidance changes;
- before and after numbers, measured again on a quiet machine;
- a row in `tests/Inertia.Net.Benchmarks/RESULTS.md`.

Before release, run the full verification: the `-warnaserror` build and the full test suite on net10.0 and net11.0, `eng/aot-smoke.sh`, and the Playwright suites. During this research, the patches were tested only per area (test counts are in each findings file). Nothing ran against all the patches together.

## Not run in this research

- AOT smoke on any patch, and a full-solution build or test run.
- Redis Cluster.
- Postgres batching under concurrency or behind PgBouncer.
- Multiple instances without session affinity (G1).
- The V8 engine.
- Vue through Node.
- MongoDB.
- EF Core on Postgres.
- Playwright.
- Any wall-clock measurement on a quiet machine.

# Round 4: startup, props, caching, SSR and SSE upgrades (research, 2026-12-11)

These five areas were researched again after the decisions above, with the same method and the same loaded box (load average 5–16). The patches, probes and findings are in [evidence/perf-2026-12-11/round4/](evidence/perf-2026-12-11/round4/). Every patch applies cleanly to `c041477` (`git apply --check`). The SSE patches stack on the live L1–L5 patches, which are copied into that folder.

Windows support for embedded V8 ran separately. It is on branch `feat/v8-windows`, and its CI passes: the win-x64 and win-arm64 DLLs build, and the JIT and AOT smoke tests run on Windows. On Windows the DLL needs the Visual C++ 2015–2022 runtime.

## Round 4 summary

| Area | Item | Gain |
|---|---|---|
| Props | P1 the generated JSON fast path matched per type | It is used by **no sample app today**. Typical page −26%, 1,000-row list −44% |
| SSE | E1 resume with Last-Event-ID | Reconnect of 1,000 streams: 1,000 forced reloads → 0 |
| SSE | E4 hidden tabs give back their stream | On HTTP/1.1, an 8th tab never loaded → 8/8 load |
| Caching | K1 memory L1 in front of Redis or Postgres, kept current through the live backplane | 16-prop hit page 315k → 128k instructions, and no store round trip |
| Startup | T1–T6 lazy or cheaper start-up work | Inertia's added cost to first response −12% (516M → 454M) |
| SSR | N1 template SSR entry reads its port at runtime | `NodeProcess.Instances > 1` works in template apps (today it cannot) |
| Props | P2 shorter escaping of the page JSON in HTML | Rich HTML page −34% bytes, −39% render instructions |
| Caching | K3 ETag on output-cached pages | Conditional repeat visit: full body → 304 with no body |

## Props (round 4)

### P1. Use the generated fast path per type, not only when the app's context is first (M)
**Why it is off today.** `AddProblemDetails()` puts `ProblemDetailsJsonContext` first in the JSON resolver chain. `AddValidation()` calls it, and so does Inertia's own `AddInertiaErrorPages()` (`InertiaServiceCollectionExtensions.cs:198`). Inertia only uses the app's source-generated context when it is the first resolver (`InertiaPageWriter.cs:441`). In instrumented sample runs:

- MinimalApi.React and FastEndpoints.Svelte had 0 of 6 DTO types on the fast path;
- Mvc.Vue has no context at all;
- the template and the benchmarks app register in the same order (checked by reading, not run).

**The change.** Each type uses the first leading context that knows it, provided that context's options write the same output. `NumberHandling` is compared on its write flags only.

**Measured:**

| Case | Before (instr) | After (instr) |
|---|---|---|
| 1,000 rows | 2,289,569 | 1,289,568 (−43.7%) |
| Typical page as JSON | 139,142 | 102,426 (−26.4%) |
| Typical page as HTML | | −25.0% |

The samples now put 6 of 6 types on the fast path.

**Verified:** byte-identical on the four checks and on 7 sample pages. Three new tests, two of which fail on base. Patch: `round4/props/P1-generated-context-per-type.patch`.

### P3. Keep the fast path with `PreserveBigIntegers` for types that cannot hold a big integer (S)
With `PreserveBigIntegers` on, a type keeps the fast path when it has no long, ulong, Int128 or UInt128, BigInteger, `object`, `JsonElement` or `JsonNode` anywhere in its graph, and no custom converter. Measured: 1,000 rows −38 to −39%. Patch: `P3-bigintegers-keep-generated-path.patch`.

### P4. The BigInteger DOM walk reads raw UTF-8 instead of building strings (S)
This runs on every cached-prop hit when `PreserveBigIntegers` is on. Measured with 100 rows: −43% instructions, and allocation drops from 18,832 to 432 B. Patch: `P4-bigint-dom-no-strings.patch`.

### P5. The Mvc.Vue sample registers a JSON context (S, sample; needs P1)
With P1, the sample moves from reflection to the generated path: 25 rows −29%, 1,000 rows −39%. Patch: `P5-mvc-sample-json-context.patch`.

### P2. Shorter escaping of the page JSON in HTML (S, needs a decision: see [round 4 decisions](#round-4-decisions))
The HTML page writer would use `UnsafeRelaxedJsonEscaping`. The existing pass already escapes every `<`, which on its own keeps the script element closed. Measured:

- rich HTML page: −34% bytes, −8.6% after Brotli, −39% render instructions;
- sample `/users`: −4.6% bytes raw, −3.3% compressed.

JSON responses are unchanged. Patch: `P2-html-page-json-short-escapes.patch`.

### Props, round 4: looked at and left alone
- **A raw-JSON API for shared props:** not worth it. For 20 settings, a typed record adds 6.7k instructions and `.Cache()` adds 3.5k. The docs should recommend those.
- **Compression:** on a typical page it costs about as much as rendering it (gzip Fastest 83k, Brotli Optimal 449k, against a 101k render).
- **Deferred groups:** the client sends one request per group, and the protocol gives the server no way to merge them.
- **IAsyncEnumerable props:** they throw `NotSupportedException`; pages are fully buffered.
- **MongoDB paging:** the count query dominates (23–27 ms against about 1 ms without it). Documentation only.

## Startup (round 4)

On JIT, Inertia adds 516M instructions to the first response and 13.8 MiB of RSS at rest over a plain app. The first render alone is 266M, mostly JIT: 452 methods are compiled. By build type, Inertia's extra cost is +285M with ReadyToRun, +189M with composite ReadyToRun, and +39M with Native AOT.

| ID | Change | Saved (instructions to first response) |
|---|---|---|
| T1 | `SsrGateway.cs:124-131`: no endpoints, ready hook or gauge when SSR is Disabled | −8.0M (and one assembly fewer) |
| T2 | `SsrNodeProcess.cs:96`: `StartAsync` returns synchronously when no Node or engine is configured | −7.2M |
| T3 | `InertiaOptionsValidator.cs:23`: duplicate-page check only with 2 or more pages | −4.2M |
| T4 | `InertiaStateStore.cs:47`: Data Protection resolved on the first state cookie | −8.3M (conflicts with G1's constructor) |
| T5 | `ViteAssets.cs:431`: Vite manifest read with `Utf8JsonReader` | −26.6M (11 new tests) |
| T6 | `InertiaCache.cs:202-205`: caching dictionaries created on first use | −8.1M |

All six together, first response:

| Build | Before | After |
|---|---|---|
| JIT | 1,327.7M | 1,266.0M |
| ReadyToRun | 1,084M | 1,046M |
| Native AOT | 155.7M | 147.9M |

RSS at rest goes from 84.2 to 83.0 MiB. With all six applied, the solution builds with `-warnaserror` and the unit, integration, QuickJS and AotSmoke tests pass. Patch: `round4/startup/combined-T1-T6.patch`.

**G7 docs, now with numbers:**

| Setting | Startup to first response | RSS |
|---|---|---|
| ReadyToRun | −18% | — |
| Trimmed self-contained ReadyToRun | −28% | −19 MiB |
| Composite ReadyToRun | −39% | +14 MiB |
| Native AOT | −88% | — |

`TieredPGO=0` saves a further 4.7% at startup, but steady-state throughput was not measured.

## Caching (round 4)

### K1. Memory L1 in front of Redis or Postgres, kept current through the live backplane (L, needs a decision)
**How it works.**

- Reads fill a small in-process copy, but only with fresh entries.
- Each cache mutation (a set, a remove or a tag clear) publishes one message on the existing live backplane, and other instances drop their copy.
- A generation counter stops reads that were already in flight from refilling stale data.
- A backplane gap clears the L1.

**Measured on a 16-prop hit page:**

| Store | Before | After |
|---|---|---|
| Redis | 315k instructions | 128k (−59%) |
| Redis round trips | 1 MGET | 0 |
| Redis allocation | 13.2 KB | 8.3 KB |
| Postgres | 247–290k instructions | 128–131k |

Each entry costs 101 B on top of its value, and each mutation costs one extra PUBLISH or `pg_notify`.

**Staleness.** After a write, other instances keep serving the old value for p50 1.5–3.7 ms (p99 10–33 ms, max 72 ms). After a Postgres connection drop, the old value was served for 1.1 s. If the invalidation message is lost, the old value is bounded by `MaxAge` (1 min by default).

Redis client-side caching (CLIENT TRACKING) is not usable from StackExchange.Redis 2.13. Patch: `round4/cache/cache-k1-local-l1-backplane.patch`.

### K2. Early refresh (S)
A hit in the last N% of its fresh time is served and refreshed in the background. With a 200 ms loader, requests that waited for the loader dropped from 48 to 8 (only the cold first miss), and p999 went from 202 to 3–5 ms on the memory store and from 233 to 48–66 ms on Redis. The existing `StaleFor` already gives the same result, so this needs a public option or a docs pointer to `StaleFor`. Patch: `cache-k2-early-refresh.patch`.

### K3. ETag on output-cached pages (S)
`InertiaOutputCachePolicy.CacheRequestAsync` sets a weak ETag before the handler runs, so the output cache answers a matching `If-None-Match` with 304. Today a conditional repeat visit gets a 200 and the full body. Measured with 1,000 rows: 72 KB → 0 B, and 389k → 204k instructions. A real browser was not checked. Patch: `cache-k3-output-cache-etag.patch`.

### K5. A prefetch and the visit that follows share one output-cache entry (S, needs a decision)
The output-cache key drops `Purpose`; the response `Vary` header is unchanged. Measured: 100 prefetch-then-visit pairs need 100 renders instead of 200. Patch: `cache-k5-output-cache-prefetch-key.patch`.

### Caching, round 4: left alone
- **SSR cache key:** SHA-256 costs about 2.7 instructions per byte of page JSON. Keying on cached-prop versions needs an entry-format change, for a small gain.
- **ETags from a body hash on pages that are not output-cached:** the full render still runs, so only network bytes are saved.

## SSR (round 4)

### N1. The template SSR entry reads its port at runtime (S, bug-class)
`@inertiajs/vite` writes the port into `ssr/ssr.js` at build time, so `NodeProcess.Instances > 1` cannot work in a template app today. `ssr.ts` now passes `port: Number(process.env.INERTIA_SSR_PORT ?? 13714)`. HTML is byte-identical on 12 of 12 pages (3 frameworks × 4 pages), and dev SSR is unchanged. The `dotnet new` CI job still needs to run. Patch: `round4/ssr/ssr-template-runtime-port.patch`.

### N2. Docs: instance count for the stock server
React todos-25 at concurrency 8:

| Instances | Renders/s | Node RSS |
|---|---|---|
| 1 | 1,336–1,452 | about 167 MiB |
| 4 | 1,396–2,093 | about 448 MiB |

Each instance costs about 100 MiB, and the gain only shows when cores are free. Keep the default at 1, and document how to raise it (after N1).

### N3. The SSR benchmark harness understated Node about 3× (S, test-only)
`tests/Inertia.Net.HostingProbe/Program.cs:56` sets `MaxActive = workers`, which allows one request in flight per Node process. With `MaxActive` 8, one Node process does 1,336–1,452 renders/s instead of 372–624. **Earlier Node-against-embedded comparisons should be re-run with this fixed** before anyone quotes them. Patch: `ssr-r4-harness.patch`.

### N4. Throughput per CPU-second, end to end, one worker
| Page | Node | QuickJS | V8 |
|---|---|---|---|
| Home | 609–626 | 511–531 | 1,493–1,674 |
| todos-25 | 306–343 | 88–103 | 630–760 |
| todos-100 | 164–178 | 30–32 | 260–297 |

V8 runs about Node's instruction count. It wins by skipping the HTTP hop, the second process and the JSON round trip.

### N5. V8's default worker count (S, recommended)
V8 defaults to 1 worker (`V8SsrOptions.cs:19`). Going from 1 to 4 workers took throughput from 1,083–1,419 to 5,387–6,306 renders/s for +17 MiB. Recommended: use QuickJS's default of half the cores. QuickJS recycling and bytecode are already fine: a fresh runtime is about 0.05% of the cost at the default `RecycleAfterRenders`.

### Owning the Node server (closed by decision 1)
For the record, it would take about 107 lines of JS plus a 2-line Vite alias per template. Output is byte-identical, and dev and HMR are unaffected. It stays out, as decided.

## SSE upgrades (round 4)

Measured first: a stalled SSE client does **not** block others. The healthy clients got 2,000 of 2,000 events, and the stalled stream was closed when its queue overflowed. That is unlike SignalR's L2.

### E1. Resume with Last-Event-ID instead of reloading every live prop (M)
Each event gets an id. The server keeps recent events in a per-instance replay buffer capped by bytes (new `ReplayBufferBytes`, default 4 MiB). A reconnect whose last id is still in the buffer gets the missed events instead of a "disconnected" reload of every live prop.

Measured:

- 1,000 streams with 50 missed events: forced reloads 1,000 → 0.
- In the browser, a reconnect reloads only the prop that changed, instead of all of them.
- Instructions per delivery: no regression visible within noise. Allocation is +235 B per event.

The wire change is additive: `id:` lines, an optional `resumed` field and an optional `lastEventId` query parameter. Old clients behave as today.

**Limit:** the ids are per instance. A reconnect to another instance, a deploy or a backplane gap still reloads.

Patch: `round4/sse/e1-resume-last-event-id.patch`.

### E4. Hidden tabs give back their connection (M, needs a decision)
New client option `closeWhenHidden`, default 5,000 ms. A tab that stays hidden that long closes its stream; when it is shown again, it reopens and resumes through E1.

This matters because HTTP/1.1 allows 6 connections per origin. Today, an 8th tab of the app never loads at all, not just its live props; with the patch, 8 of 8 tabs load in 130–323 ms. HTTP/2 has no such limit, so this helps mostly in plain-http development and behind HTTP/1.1 proxies. Visibility was emulated in the test. Patch: `e4-hidden-tab-release.patch`.

### E2. Streams close with a spread-out retry on deploy (S)
On app stop, every stream now gets a random 1–10 s `retry:` before it closes. Before, the stopping token cancelled the streams first, so clients reconnected together at the browser default (3 s in Chromium, from its source). Measured on 1,000 streams: 1,000 of 1,000 got a retry, spread over 1.0–10.0 s. Patch: `e2-shutdown-retry-spread.patch`.

### E3. SSE metrics (S)
Adds `inertia.live.sse.streams`, `.closed{reason}` and `.reconnects{outcome}`, at no cost per event. Patch: `e3-sse-metrics.patch`.

Verified with L1–L5 and E1–E4 applied: live tests pass on net10.0 and net11.0 (integration 69/69, unit 58/58), and the Playwright `live.spec.ts` (React, SSE) passes 10/10.

### SSE: not prototyped
- **Compression:** small frames shrink to 14–26%, but it costs per connection (gzip about 210 KB of memory per stream) and carries a BREACH-style risk. Leave it off, or make it opt-in later.
- **One connection per browser through a SharedWorker:** it breaks `toOthers`, because every tab would share one socket id, and Chrome Android has no SharedWorker. E4 covers most of the need.
- **Re-checking auth on long-lived streams after sign-out:** today only ticket expiry is enforced. Worth a follow-up design.
- **Server-side coalescing:** the client already throttles each prop to one reload per second.
- **fetch-based SSE for bearer tokens, and per-user connection caps:** later.

## Round 4 decisions

Four items change visible behavior, so they needed an answer.

**Decided on 2026-12-11:**

- **P2:** an opt-in option. Today's escaping stays the default.
- **K1:** an opt-in option. Default behavior is unchanged.
- **K5:** shared by default, with a documented option to keep prefetch and visit separate.
- **E4:** on by default at 5 s. Apps can change or disable it.

What each one means:

5. **P2, shorter escaping in the HTML page.**
   - **Today:** the page data embedded in the HTML escapes characters such as `"` and `+` as `"`, which is long.
   - **The change:** use short escapes. Every `<` stays escaped, so the HTML stays safe.
   - **Gain:** −34% bytes and −39% render CPU on a rich page.
   - **Cost:** the escaping promised in `docs/protocol.md` and the README changes. An app with a custom root view that puts the page JSON inside an HTML attribute, instead of the script element, would break.
6. **K1, memory cache in front of Redis or Postgres.**
   - **Gain:** cached pages cost about 60% less CPU and need no store round trip.
   - **Cost:** after a change, other servers can serve the old value for a few milliseconds, and for up to a minute if the invalidation message is lost.
7. **K5, a prefetch and the visit after it share one cached page.**
   - **Gain:** half the renders when output caching is on.
   - **Cost:** if an app's handler returns something different for prefetch requests, the visit would get the prefetch's version.
8. **E4, hidden tabs close their live stream after 5 seconds.**
   - **Gain:** fixes "the 7th tab never loads" on HTTP/1.1, and frees server connections.
   - **Cost:** a tab shown again reconnects and resumes, which takes a moment, and reloads props if the missed events are no longer in the buffer.

## Round 4 order of work

| Phase | Items | Why together |
|---|---|---|
| A | N1, P1, P3, P4, P5, T1–T3, T5, T6, E2, E3, N3 | Bug-class fixes, or no behavior change; patches and tests ready |
| B | E1, K3, N5 | Additive wire or response change, or a default change, with tests |
| C | P2, K1, K5, E4 | After decisions 5–8 |
| D | T4 merged with G1; K2 as an option or a docs pointer to `StaleFor` | Overlap with earlier items |
| Docs | G7 with numbers, N2, shared-props guidance, the MongoDB count note, SSE compression stance | — |
| Re-run | The Node vs embedded benchmarks, after N3 | Earlier numbers understated Node |

As before, nothing has run against all the patches together: no full-solution build, no AOT smoke test across them, and no quiet-machine wall-clock numbers.
