# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
Release versions use `MAJOR.MINOR.PATCH`; observable behavior changes are documented with migration guidance.

## [Unreleased]

## [1.15.7] - 2027-01-01

### Added

- SignalR supports per-instance and per-client logical connection limits. New SignalR starters admit 512 connections per instance and 16 per user or anonymous address. Existing library users opt in. Configure trusted proxy forwarding and tune for shared addresses.
- SSE and SignalR report queued bytes. SignalR also reports open connections, admission refusals and queue overflows. Both starters expose event and byte budgets.
- New starters accept `Security__CspMode=off`, `report` or `enforce`. Remove the legacy `Security__ReportOnlyCsp` setting before switching. Test scripts and same-origin forms in report mode first. Existing apps must adopt the starter code explicitly.
- `IPwaLimitStoreProbe` checks marker visibility across workers on a shared limit store without consuming permits.

### Changed

- Large HTTP renderer responses without a declared length grow in blocks. Managed Node uses readiness timestamps and a single timeout snapshot.
- Offline sync reads the partition deadline alongside the queue index when enabled. Rebuild the client and worker together with a fresh worker revision. Existing queues remain compatible.
- PWA sync and enrollment reuse cleared input buffers and retain the 32 KiB limit. Shared SignalR sends reserve idle subscribers atomically and skip the excluded socket.
- Lockfile changes trigger pull request audits in addition to the scheduled checks.

## [1.15.6] - 2027-01-01

### Added

- `RequireProductionInertiaSsr()` checks every enabled mount at startup. `AssertInertiaPolicy` in the testing package checks final endpoint metadata, including inherited conventions.
- `PageRequest.From(HttpContext)` applies the mounted pagination options in manual handlers. An endpoint can lower the page size limit. Existing query-only calls keep their previous behavior.
- PostgreSQL can apply prop recipe byte limits before transferring values. Enable `LimitPropReads` for readers with differing budgets and compare database query counts under load.

### Changed

- Held lists avoid the general row index for small separated edits, middle inserts, single deletions and array-valued rows. Live disconnects copy only matching connections.
- Large, tightly sized HTTP renderer responses can reuse the input array for framed HTML and plain bodies. Managed Node retries interface discovery once. Strict mode stops the worker if inspection remains unavailable.
- The offline client skips reading future retries while scheduling automatic work. Update the client and worker together with a fresh worker revision. Existing queues remain readable.
- New SSE starters cap concurrent streams at 512 per instance and 16 per user or anonymous address. Review those values and trusted forwarding before deployment. Report-only CSP supports a configured HTTPS collector. Existing applications need to adopt starter changes explicitly.
- Updated sample WebSocket dependencies and benchmark locks. The weekly servicing workflow also audits tracked npm locks.

## [1.15.5] - 2026-12-30

### Added

- `WithInertiaSensitive()` and `[InertiaSensitive]` enforce encrypted history, no-store and cache bypass, and suppress DevTools and renderer failure details. SSR still runs when enabled. Apply authorization separately. Inertia.Net.Testing adds `NoStore()`, `AssertDisconnectRequested` and `AssertOfflineReceipt`.
- `INERTIA009` reports incompatible output-cache conventions. New options include DevTools `MetadataOnly`, report-only `PageSizeBudgetBytes`, Redis `MaxPropReadBytes` and `MaxSsrReadBytes`, and workspace `maxSnapshotBytes` and `maxDraftBytes`.

### Changed

- Short prepends to held lists avoid allocating a row index. Cache benchmarks validate decoded values and resident counts.
- Starters support `Demo__ReadOnly=true` to disable writes to the shared todo list and `Security__ReportOnlyCsp=true` to report CSP violations outside Development.
- New starters restrict diagnostics, budget caches and reconnect live clients after 15 minutes. Auth starters skip global render caching and disconnect live users on logout. Compare existing handlers with fresh starter code, purge previous private entries, upgrade NuGet and client packages together and rebuild workers with a new revision.

## [1.15.4] - 2026-12-28

### Added

- `IPwaBudgetMonitor` reads daily usage without spending a permit. Pin `ExpectedLimitPolicy` to check worker settings on startup. New metrics report shared store delays, decisions and Redis retries.
- Enable `ReturnSyncSnapshot` and the client's `returnSnapshot` to save a refresh after an accepted offline write. A matching operation receipt is still required. Older peers keep the 204 plus GET flow.
- Mark background routes with `WithoutInertiaState()` or `[InertiaIgnoreState]` to preserve pending redirects. Set `MaxPropPaths` to limit DevTools detail. Use `liveReload` with optional `jitter` to spread isolated updates.
- The sample feeds offer manual retry after a failed cursor load. Documentation now loads articles by section while embedded rendering still includes all articles.
- Inertia.Net.Pwa can share push attempts, retry counts, event deadlines, fan-out, event rates and write limits through PostgreSQL or SQLite. The optional Inertia.Net.Pwa.Redis package supports Redis and Redis Cluster. The push starter stores limits in its existing SQLite file.
- [Configure the same shared store](src/Inertia.Net.Pwa/README.md#share-limits-across-workers) in every process. Existing apps retain local defaults. The custom `IPushDailyBudget` hook continues to support a daily cap only. Account for attempts already made when switching to a new store.

### Performance and rollout

- PostgreSQL combines changes for each delivery and uses a conditional upsert for fixed windows. Redis checks a fixed window in one script and allows independent events to advance the same day counter without restarting the decision.
- For a multi-worker rollout, deploy matching versions and a single persistent store and scope together. Switch at UTC midnight or account for earlier local usage. Rebuild the offline client and worker together. The default wire protocol is unchanged.

## [1.15.3] - 2026-12-27

### Added

- Mark an MVC action `[InertiaPrecognitive]` to validate previews without invoking the action. `InertiaPage.AssertReloadAsync` checks page identity and accepts `only`, `reset` and `except` together.
- Use `InertiaTypeGeneration.IsActive` to skip startup work, `TypeScript.RouteFile` to select named endpoints and `--inertia-types --check --strict` to fail on contract warnings.
- Use `WithInertiaNoStore()` or `[InertiaNoStore]` for sensitive pages. `State.PreviousUrlPathOnly`, `Ssr.StrictConfiguration` and `Ssr.ReduceLogDetails` are opt-in.
- The client supports `liveReload` options `reloadOnReconnect` and `maxWait`. `respectPartitionRetryAfter` shares the built-in sync write deadline across views, tabs and workers for one login.

### Changed

- Reduced allocations in middleware, dotted prop expansion and validation filtering. Redis applies recipe limits before decompressing cached props. PostgreSQL cache listeners skip unrelated stored live events.
- Redis and PostgreSQL batch output dependency reads. `Ssr.Cache.CombineReads` can save a remote read on misses and refreshes. Compare cache stage durations and fallback counts with it off and on.
- [Allocation and store measurements](docs/evidence/1.15.3/README.md) include the probes and their scope.
- Release checks audit six packed starter configurations, check exact NuGet package identities and compare indexed packages against the tested artifacts. The client workflow checks registry integrity, signatures and provenance.

### Security

- Updated benchmark and V8 preview workflows to Node.js 26.15.1. If your SSR host uses Node.js 26, [upgrade to 26.15.1 or later](https://nodejs.org/en/blog/vulnerability/december-2026-json-parse-vulnerability) and restart the workers. Updating the adapter alone leaves your installed runtime unchanged.

### Upgrading

- Update NuGet references together. With cookie authentication, run authentication and authorization before `UseInertiaAntiforgery`, then `UseOutputCache`. The auth starter disables HTTP and SSR caching on the dashboard. Review existing sensitive pages independently.
- Upgrade `@inertia-dotnet/client` or copy the three live helpers together. Enable sync cooldown in both the foreground workspace and worker, rebuild them and change the worker revision. Existing pending edits keep their IDs and preconditions.

## [1.15.2] - 2026-12-27

### Added

- Inertia.Net.Pwa now limits sync and subscription writes, new installation attempts and sends through `IInboxPushSender` by default, including jobs from custom queues. `PushResult.Limit` identifies refusals. `IPushDailyBudget` supports an additional shared daily allowance.
- The shared client exports `prefetchReport` from its Vite entry point. Sample builds list incremental JS and CSS bytes per lazy page in `artifacts/prefetch.json`.

### Fixed

- Matching subscription credentials no longer trigger a background write. Credential rotation uses `If-Match` and an atomic `IPushSubscriptionRefreshStore` update. The SQLite starter preserves the current preference and rejects stale or revoked registrations.
- Field Notes combines immediate, unclaimed inbox alerts for one registration while preserving each inbox event, scheduled alerts and retries.

### Performance

- The offline workspace moves records to individual IndexedDB keys. Conditional view GETs can return 304. Small sync and subscription requests use a smaller initial buffer and keep the 32 KiB limit.
- Count-capped memory caches check capacity after a batch of eviction probes, avoiding repeated counts inside the publication lock.

### Upgrading

Update Inertia.Net packages together and install `@inertia-dotnet/client@1.15.2`. Deploy the server and updated store first. Refresh copied starter files, rebuild the client and worker with a new asset revision, and reload open tabs. The first open migrates each offline workspace atomically. Older clients cannot reopen a migrated workspace. Export important drafts before rollout and keep the new client available during a rollback.

Review the [default limits](src/Inertia.Net.Pwa/README.md#spending-limits) before deploying. Adjust `PushOptions` and `InertiaPwaOptions.MaxSyncWritesPerPartitionPerMinute` for your traffic. Keep event IDs and expiries stable across retries. Local counters reset on restart. Maintain durable limits on stored devices and queued jobs in the host.

## [1.15.1] - 2026-12-27

### Fixed

- SignalR releases channel membership and the lifetime timer even when the last HTTP request has ended. The presence worker stops on disposal, and in-flight backplane callbacks retain their cancellation token.
- The client checks the pending revision again after refreshing the session. Discarded edits and retired workspaces stop before dispatch. The service worker counts repeated entries toward the 100-download installation limit.

### Security

- The push starter and Field Notes sample now check a server-side login with a fixed eight-hour lifetime. Logout retires the partition and its devices. The SQLite example limits each login to ten devices.
- Field Notes shares write limits, queue capacity and delivery reservations across processes. The example allows up to 1,000 delivery attempts per UTC day including retries. Production stores and job processors choose and enforce their own limits.
- Client CI checks npm advisories and Dependabot tracks the client. The Laravel comparison app has a refreshed lockfile and weekly audit. Its dependencies are confined to benchmark tooling.

### Upgrading

Update Inertia.Net packages together and install `@inertia-dotnet/client@1.15.1` if used. Rebuild the app and worker with a new asset revision. Existing starters should compare their copied worker, push store and login handlers with a freshly generated starter. Export pending sample edits before upgrading. The new login registry requires a fresh sign-in and device enrollment. Field Notes now keeps its device records in `inspections.db`. Retire its old `devices.db` after the transition. See the [PWA rollout guide](docs/Inertia.Net.Docs/content/docs/pwa.mdx) before enabling real delivery.

## [1.15.0] - 2026-12-26

### Added

- The optional Inertia.Net.Pwa package provides a web manifest, authenticated projections, revision-aware commands, subscription management and a scoped Web Push sender for .NET 10 and 11.
- The shared @inertia-dotnet/client package provides independent prop, live, PWA, push and build imports. The React, Vue and Svelte samples include a working offline editor and a downloadable manual.
- The starter accepts `--pwa=install`, `--pwa offline` and `--push`. Push includes cookie sign-in. Configure server-side VAPID credentials before enrollment.

### Fixed

- Applied the [upstream QuickJS correction](https://github.com/bellard/quickjs/commit/cd97c2b4a85a0cbd3bf3a56681c2d2c92f4bda68) for a process crash while formatting an out-of-memory stack trace. Redeploy the native library and restart running processes.

### Upgrading

Upgrade the NuGet references together. Existing apps need no worker or client migration. Keep one Inertia core instance and one worker per mount. Review [the deployment and storage guidance](docs/Inertia.Net.Docs/content/docs/pwa.mdx) before allowing private records or replay. See the [original validation record](docs/evidence/1.15.0/README.md) and [published release](https://github.com/adzamkomladev/Inertia.Net/releases/tag/v1.15.0).

## [1.14.6] - 2026-12-26

### Security

- Bound held-prop headers, verify the base and row ranges before reconstructing values, and redact prop fingerprints in DevTools. Early requests are restricted to the same origin and reject redirects.
- New auth starters give the demo account a stable ID, encrypt dashboard history and clear it after sign-out. New Node starters restrict environment inheritance.
- Updated the optional QuickJS-NG build to 0.19.0. Bellard remains the default.

### Added

- `AllowEarlyFetch` filters deferred groups before a request is sent. The documentation has a Security section covering authentication, authorization, CSRF and browser history.
- Generated URLs accept bigint for 64-bit IDs. QUERY bodies and per-method body and response types are generated. The testing package adds `ReloadQueryAsync` and `ReloadHeldAsync`.

### Performance

- Single edits and appends can skip the row index. For more complex changes, the comparison indexes only the previous list and stops reading the new rows when a delta would be too large. Recent list retention charges estimated overhead and skips tiny values. Owned cached values reuse fingerprints. Presence reads reuse a read-only snapshot until membership changes.
- EF Core avoids retaining long and ad hoc SQL for dependency detection.

### Upgrading

Update Inertia.Net packages together, replace copied `inertia-props.ts` files and rebuild client and SSR bundles. When `FetchDeferredPropsEarly` is on, pair it with `setupInertiaProps({ reuseEarly: true })`. Keep both off with request hooks, private headers or a custom HTTP client. Without the matching client setup speculative requests may be repeated. Apps using ordinary delivery need no changes.

Review [the security guides](https://inertia-dotnet.temtem.dev/docs/authentication) for changes to apply to existing starters. The list budget can now evict entries earlier. Missing bases receive complete values.

## [1.14.5] - 2026-12-26

### Added

- `o.AnswerReloadsFromOldVersions` answers polls, live props and deferred props from pages opened before a deploy. The client ignores the version `409` for these requests, so such pages stopped updating. Link visits still load the new assets. New starters turn it on.
- `.SkipUnchanged()` leaves a prop out of a partial reload when the browser holds the same value. `.SendChangedRows()` also sends only the new and changed rows of a list. Both need the `inertia-props.ts` client file, included in the starters and samples.
- `o.FetchDeferredPropsEarly` requests deferred props from a small inline script while the app's JavaScript is still loading. It needs the same client file.
- `Defer(...).Cache(...).SendWhenCached()` sends a deferred prop with the page when its value is cached, instead of leaving it for a second request.
- `.TrackTables()` and `TrackCachedTables(...)` in Inertia.Net.EntityFrameworkCore remove a cached prop when EF Core writes to a table its loader reads. `InertiaCacheTags.Table(name)` is the tag to remove after other changes.

### Upgrading

Update all Inertia.Net packages together. Existing apps behave as before until they turn these on. To use the client file in an existing app, copy `inertia-props.ts` and call `setupInertiaProps()` before `createInertiaApp`; see [Smaller, earlier reloads](https://inertia-dotnet.temtem.dev/docs/smaller-reloads).

## [1.14.4] - 2026-12-25

### Security

- Inertia output caching skips storage when `Vary` contains `*` or an application header missing from the cache key. Previously, ordinary caching could serve the wrong variant. Evict existing entries on upgrade and configure `SetVaryByHeader` for public variants. The `inertia.output_cache.bypasses` counter reports `store` / `unkeyed-vary`.

### Changed

- Nested page props reuse common path prefixes and defer parsing paths below lazy props until resolution. DevTools batches writes when listing requests.
- Output caching checks `Vary` without splitting the header into strings. Cached pages with the standard Inertia header list skip rescanning it.
- `Inertia.Net.Redis` depends on StackExchange.Redis 3.5.15 (was 2.13.23). Connections use RESP3 by default; add `protocol=resp2` to the configuration string to keep the old protocol. If your app shares the connection, `Execute` now refuses admin commands unless `allowAdmin=true` is set.
- `Inertia.Net.MongoDB` depends on MongoDB.Driver 3.14.2, `Inertia.Net.Postgres` on Npgsql 10.0.4 and `Inertia.Net.Aspire.Hosting` on Aspire 17.0.2.

## [1.14.3] - 2026-12-24

### Security

- Page responses that set no `Cache-Control` send `no-cache, private`, so a proxy or CDN never stores one visitor's page under a lifetime of its own. Pages the output cache may store are left alone. Set `DefaultCacheControl` to change it or `null` to turn it off.
- `IInertiaLive.DisconnectAsync(userId)` ends a user's SignalR and SSE connections on every instance, for sign-out and removed access. Until now they stayed open until the connection's lifetime or sign-in ended.
- `SsrNodeProcessOptions.InheritEnvironment = false` keeps the app's environment variables, such as connection strings, out of the Node SSR process.
- Generated route functions refuse values that add a `.` or `..` path segment and drop leading slashes in catch-alls, which could send a request to another endpoint or origin.

### Added

- `AddInertiaLive().AddPresence()` and `IInertiaLivePresence.Members(channel)` list who is on a presence channel across instances. Props reload with `LiveEvent.PresenceChanged(channel)`.
- `PublishLiveEvents(...)` in Inertia.Net.EntityFrameworkCore publishes live events after `SaveChanges` or the transaction commits.
- `routes.ts` exports `RouteResponses`, the JSON type each route returns, next to `RouteBodies`.
- `InertiaLiveSignalROptions.ConfigureConnections` sets the hub's HTTP connection options. On .NET 11, channels are authorized again when a connection renews its sign-in.

### Fixed

- Validation errors too large for the state cookie no longer lose every error and the flash data: the first errors are kept, with a warning.
- Precognition answers 422 instead of failing when a field has errors without a message.

### Performance

- A page is sent without waiting for its cache writes to Redis, PostgreSQL or another remote store. Removals and requests on the same instance still wait for a write under way, and shutdown finishes them.
- SignalR serializes an event once for all subscribers of a channel when none of them is behind.
- V8 workers after the first load the SSR bundle from code compiled in memory: about 2 to 5 times faster for the React, Vue and Svelte test bundles.

### Upgrading

Update all Inertia.Net packages together. If a CDN caches some of your pages, set `Cache-Control` on those endpoints. Another instance can miss a cached value for the moment between the response and the end of its write. A custom `IInertiaLiveBroadcaster` or `IInertiaLiveLocalTransport` must implement `DisconnectAsync` to support it; until then the call throws `NotSupportedException`. Run every instance on 1.14.3 before relying on `DisconnectAsync` or presence.

## [1.14.2] - 2026-12-22

### Security

- Aspire Hosting requires YamlDotNet 18.1.2 (GHSA-r5w3-c3gf-w53h). Refresh es-toolkit in the sample and documentation locks and postcss-selector-parser in the documentation build.

### Fixed

- Server-managed titles preserve Unicode, apostrophes and plus signs through Inertia.js 3.12.0 SSR and client navigation.
- SignalR and SSE connections leave pending validation errors and flash data for the next page visit.

### Performance

- Samples and new starters preload the current page’s static imports. Set `Vite.PreloadPageImports` to false to disable these extra hints.
- Redis can maintain kind tag sets with `IndexKindTags` for frequent full clears. The default still scans. See the Redis package README for deployment and memory requirements.

### Upgrading

Update Inertia.Net packages together. The starters and examples use Inertia.js 3.12.0 and refreshed frontend dependencies. Update your client adapter and Vite plugin together and rebuild client and SSR assets. Return plain text from custom title callbacks. Live props still require 3.11.0 or later.

## [1.14.1] - 2026-12-17

### Security

- Both output cache policies check all authenticated identities before lookup and storage, including on older ASP.NET Core 10 runtimes. Place authentication and authorization before output caching.
- SSE resume IDs are opaque and bound to the authorized channel set. Reconnecting with a changed set or an old ID reloads live props. The default SignalR transport disconnects slow readers when pending sends exceed `MaxQueuedEvents` (256) or `MaxQueuedBytes` (4 MiB).
- Treat browser-recognized backslash redirects as external visits. Bound remembered URLs, socket IDs and Precognition field lists. Configuration-provided Vite dev server URLs now apply only in Development.
- Verify release ancestry and package hashes. Build QuickJS from freshly extracted, verified sources with hardened compiler flags. New starters send baseline security headers outside Development.

### Fixed

- A failed V8 replacement can recover without restarting the host. Embedded renders retain their deadline when a client disconnects. Managed SSR checks the child process generation before accepting HTML.
- Background SSR has its own queue budget. Timed-out visits release prewarm slots, and lease contention no longer marks a confirmed peer unhealthy.
- Vary negotiated error pages on `Accept`. Handle rejected cursor parameters as invalid cursors.

### Performance

- Redis and PostgreSQL read the generation with prop misses, avoid rejecting unrelated fills when the removal history permits, and back off briefly after a store failure. PostgreSQL batches fenced fills.
- Prop metrics measure top-level values directly during serialization. Use DevTools for nested detail. Vite tags share cached work across path bases and reuse the page nonce.
- Share concurrent Redis backplane connection attempts. Limit PostgreSQL inbox bytes and overlap large message reads while preserving delivery order.

### Upgrading

Update the adapter and extensions together. Existing SSE clients reload once when their old resume IDs are rejected. Evict previously stored public output if you served personalized pages on a cacheable endpoint.

## [1.14.0] - 2026-12-16

### Added

- Automatic SSR renewal before expiry and after clears, distributed leases for Redis and PostgreSQL, render revisions, readiness diagnostics and targeted renderer warmup. Fixed pools remain the default; adaptive embedded pools are experimental.
- Opt-in compressed public output caching, dependency invalidation, active prop renewal and revision checks for unchanged data.
- Prop work diagnostics, deferred visit assertions, typed reload paths, page preloads, field selection for Precognition and compiled EF Core cursor paging.

### Fixed

- Temporary SSR shells and fallbacks no longer enter Inertia output caches. Nested cached props honor their cache and local admission checks the tag set. Coordinated writes reject invalidated generations.
- SSE replay batches writes. Each stream now limits queued bytes as well as event count.

### Upgrading

Update all Inertia.Net packages together. During mixed-version deployments disable local copies on older readers. New readers can serve legacy shared props without admitting them locally; old readers miss on new entries. Use a distinct `RenderRevision` for each SSR bundle, including when page JSON stays identical. Evict old output entries separately from the SSR cache. Review the 4 MiB `MaxQueuedBytes` default if streams carry large events. Stream lifetime remains unlimited by default.

## [1.13.8] - 2026-12-13

No wire-format or protocol change. Response bytes are unchanged.

### Performance

- Partial reloads with four or more `only` selectors index them by top-level key. A reload of 16 of 100 props runs about 54% fewer instructions, and 50 of 1000 about 92% fewer. Before this, a long `only` list could cost more than rendering every prop, and a deferred group of nine or more props hit that on every first page view.
- The `sharedProps` list is encoded once for pages whose shared keys are `errors` and the `Share()` options, until `Share()` is called again. The empty `errors` object is written directly, plain string, integer and boolean props take a shorter path, and the request's abort token is read once per render.
- MVC registers a synchronous model-state filter globally, so a valid action allocates no async filter state.
- Redis: filling an untagged cached prop is one `SET NX` instead of a script. Clearing a kind scans 1,024 keys per round trip instead of 256. Key prefixes are encoded once and sent ahead of each key, so reads and writes build no key string. Key names are unchanged.
- A page whose cached props are all in the local cache (`AddInertiaLocalCache()`) reads them without allocating a task or a lookup table. A page with some local props reads only the rest from Redis or PostgreSQL.
- Cursor pagination reuses one JSON writer per thread when it encodes a cursor.
- The output-cache policy makes its weak ETag with `Random.Shared` instead of the cryptographic generator. The ETag is a validator, not a secret.
- SSE writes a compact event payload as it is instead of re-serializing it, which roughly halves the frame-building time.
- The SSR gateway creates its `HttpClient` once instead of on every render. If an app set `SetHandlerLifetime` on the `Inertia.Net.Ssr` client, renders no longer rotate the handler; the library already gives that client an infinite lifetime.

### Security

- An SSE stream also flushes once about 64 KiB is waiting, so a client that stops reading cannot make the server buffer its whole queue and replay (up to 256 frames plus 4 MiB) per connection. Public channels allowed this anonymously.
- New opt-in `InertiaLiveSseOptions.MaxStreamLifetime` and `InertiaLiveSignalROptions.MaxConnectionLifetime` (default `null`, no change). Live channels are authorized when a stream opens or a channel is subscribed, so a user who signs out or loses access keeps receiving private events until the stream or connection ends. With the cookie defaults that can be 14 days, or forever when the sign-in carries no expiry. Set the lifetime (one hour is a reasonable bound), or close the user's streams on sign-out. Past it, an SSE stream ends with a `retry:` delay and resumes with `Last-Event-ID`, and a SignalR connection is aborted and reconnects. Either way the channels are authorized again.
- `page.url` no longer starts with `//` when the request path does and there is no path base. `GET //evil.example/x` used to put a protocol-relative URL in the page object.
- The `inertia-crud` template's in-memory `WidgetStore` holds at most 100 widgets, like the starter's todo list. Past that, a create redirects back with a validation error.
- Release builds now attest build provenance for the NuGet packages, without a token left in the build checkout. The SSR benchmark workflow passes its `rounds` input through the environment. The Nuxt framework benchmark, which is not shipped, has its critical `cross-spawn` advisory fixed, and Dependabot now covers the framework benchmarks.

### Fixed

- Disposing a service provider synchronously no longer throws when `AddInertiaLocalCache()` is registered.
- A dot key under `errors` in page props or shares (`"errors.field"`) no longer drops the request's validation errors or leaves `errors` out of a partial reload. The dot keys are set on a copy of the errors, which stay an Always prop (protocol deviation 19).

### Changed

- `InertiaLocalCacheOptions.MaxBytes` now counts each entry's overhead (about 160 bytes plus twice the key length) as well as its value, and a full cache trims to just under the budget instead of 90%. The same budget holds fewer small entries: with 50-byte values in 64 MiB, the heap stays at about 64 MiB instead of 310 MiB, and the longest offer took about 16 ms instead of 138 ms. Raise `MaxBytes` if you sized it from value bytes alone.
- `AddInertiaMvc()` now registers an internal synchronous filter instead of an `InertiaModelStateFilter` instance. The behavior is the same. Code that looks up `InertiaModelStateFilter` in `MvcOptions.Filters` no longer finds it. The public class still exists and can be added by hand.

## [1.13.7] - 2026-12-13

### Performance

- SSE reconnects now look up the first missed event directly. A stream that missed a few events skips the rest of the retained history while holding the delivery lock.
- SSE replay avoids allocating a channel key for each event on common subscriptions. Publishing skips key formatting when there are no local listeners. Joining and leaving a channel uses fewer allocations.

### Security

- Updated the benchmark and preview environments to Node.js 24.24.0 and 26.15.0 following the [December security releases](https://nodejs.org/en/blog/vulnerability/december-2026-security-releases). Applications using Node SSR must update Node separately on the host.

## [1.13.6] - 2026-12-11

### Changed

- NuGet packages link to the [project website](https://inertia-dotnet.temtem.dev/). The core README now shows how to start a new app or add Inertia to an existing ASP.NET Core project.
- Updated installation and client guides, package READMEs and the starter walkthrough, including V8 support on Windows x64 and arm64.
- React, Vue and Svelte starters reference Inertia.Net 1.13.6 and refresh Vite, framework tooling and the SignalR client. Existing applications keep their installed dependencies.

## [1.13.5] - 2026-12-11

### Fixed

- The local cache now keeps its byte count consistent when a store read finishes after an invalidation. A late read can no longer displace a newer local entry. Reads during a shared store removal or replacement no longer leave a stale local copy after the operation completes.
- SSE replay now enforces its byte budget as soon as a reconnect encodes previously unseen events. The reconnect still receives its entire replay. A later client whose cursor has fallen outside the retained history reloads its live props.

### Performance

- Bulk prop reads check freshness and size before copying a store reply into the local cache. Props sharing one key and matching tags can now reuse the same local entry across requests.
- The local cache skips copying unrelated live event payloads. SSE reuses temporary storage when encoding frames and skips the history scan when a reconnect is already current.
- Redirects reuse cleared buffers for flash data and validation errors. Restoring a field with one message avoids a temporary list.
- Large HTML pages can escape script data in place when the existing buffer has enough room. Custom views using `GetBodyHtml()` reuse temporary buffers.
- The middleware skips parsing the standard page `Vary` header again when it is unchanged.

## [1.13.4] - 2026-12-11

### Added

- Embedded V8 SSR on Windows: `Inertia.Net.Ssr.V8` now ships `inertia_v8.dll` for win-x64 and win-arm64 next to the Linux x64 library, built from the same pinned Rusty V8 158.1.0 release (V8 15.8.62.23) with the same native ABI (2). JIT and Native AOT hosts are smoke-tested on Windows in CI. The DLL needs the Microsoft Visual C++ 2015–2022 runtime (`vcruntime140.dll`); install the Visual C++ Redistributable on minimal images and Windows containers. `eng/v8/build-native.sh` takes the RID to build (`linux-x64` by default).
- `AddInertiaLocalCache()` (opt-in) keeps a per-process copy of fresh cached props and SSR renders in front of Redis, PostgreSQL or a custom store, so a hit needs no round trip. A 16-prop hit page on Redis takes about 59% fewer instructions and no MGET. Changes made through `IInertiaCache` reach other instances over the live backplane, usually within milliseconds; `MaxAge` (1 minute) bounds an old value if a message is lost or there is no backplane.
- `InertiaStateOptions.RememberWrittenCookies` (off by default) lets the cookie store skip Data Protection when the request after a redirect brings back the state cookie this process just wrote: about 22% less CPU per flash or validation-error round trip.
- `InertiaOptions.CompactHtmlPageJson` (off by default) escapes only `<` in the first visit's page JSON, so rich pages are up to a third smaller and cheaper to write. The script element still cannot be closed.
- `CacheInertiaOutputPerPurpose()` keeps a prefetch and a visit in separate output-cache entries (see Changed).
- SSE: a reconnect sends `Last-Event-ID` and gets the events it missed from a per-instance replay buffer (`InertiaLiveSseOptions.ReplayBufferBytes`, default 4 MiB), instead of reloading every live prop. A reconnect to another instance, after a deploy or after a backplane gap still reloads. The wire change is additive.
- SSE metrics: `inertia.live.sse.streams`, `inertia.live.sse.closed{reason}` and `inertia.live.sse.reconnects{outcome}`.

### Changed

- `CacheInertiaOutput()`: a prefetch and the visit after it now share one output-cache entry, so the page renders once. Responses still vary on `Purpose`. Use `CacheInertiaOutputPerPurpose()` if the handler renders a prefetch differently.
- Output-cached pages carry a weak ETag, so a revalidating client gets a 304 without the body.
- The SSE client helper in the templates and samples closes a tab's stream after it has been hidden for 5 seconds (`closeWhenHidden`, `false` turns it off) and resumes when the tab is shown. On HTTP/1.1 this lets more than six tabs of the app load.
- SSE streams close with a random 1–10 s `retry:` when the app stops, so clients do not all reconnect at once after a deploy.
- Embedded V8: `Workers` defaults to half the processor count, between 1 and 8, as QuickJS does (was 1).
- Redis cache store: a value the store cannot read (another format, or written by hand) is removed when it is read, so the next fill stores a fresh one. Fills now store "if absent" in one script, so `inertia.cache` fill metrics count a fill that lost a race as not stored.
- PostgreSQL cache store: a fill stores "if absent" in one statement, and replaces a row that expired or that it cannot read. Writes that arrive while another is in flight are sent together in one batch: on a page with 16 misses, PostgreSQL CPU drops 63–75%. A batch locks rows in key order (no deadlocks between instances writing the same keys), and if PostgreSQL refuses it, each write is retried alone so one bad row fails only itself. A row locked elsewhere can hold up the instance's other cache writes until the command timeout.
- The template's SSR entry reads `INERTIA_SSR_PORT` at run time, so `NodeProcess.Instances` above 1 works in template apps.

### Fixed

- Redis cache store: a value the store could not read, when read with other props of a page, counted as an empty cached value instead of a miss.
- Redis live backplane: a burst of publishes no longer overflows the subscription's inbox, which dropped messages and reloaded every stream.
- SignalR: one client that stops reading no longer stalls delivery to every other client on its instance until SignalR's timeout.
- Antiforgery with `XsrfCookieRefresh.Lazy`: inserting into a full token memo no longer takes every lock of the memo (a regression in 1.13.3).
- SSR over HTTP: a chunked response that fills the read buffer grows it instead of reading in small steps.

### Performance

- Props: an app's source-generated JSON context is used per type, also when `AddProblemDetails()`, `AddValidation()` or `AddInertiaErrorPages()` put another context first. Before, apps that called them never got the fast path. A typical page renders about 26% faster and a 1,000-row list about 44%. It also stays on with `PreserveBigIntegers` for types that cannot hold a big integer.
- Props: the fixed page metadata names are pre-encoded, lists of plain objects are written in one serializer call, the big-integer walk reads raw UTF-8, and the EF Core keyset builder caches its generic methods.
- Startup: no SSR endpoints or gauges when SSR is off, the SSR process start returns at once without Node or an engine, cheaper options validation, Data Protection resolved on the first state cookie, the Vite manifest read with `Utf8JsonReader`, and caching dictionaries created on first use. Inertia's share of the time to the first response is about 12% lower.
- SSR over HTTP also accepts the embedded engines' framed HTML response, for a render server that skips `JSON.stringify`.
- PostgreSQL cache store: bulk reads return each key's position, and a write whose only tag is the built-in kind tag skips the tag work.
- Live props: one copy fewer per publish, smaller SSE channel dictionaries, and no connection reset per PostgreSQL publish.

### Documentation

- Performance: ReadyToRun halves Inertia's startup cost; how to make your JSON context reach the fast path.
- SSR: one Node process renders on one core; how many instances to run.
- Caching: the local cache, `StaleFor` for refreshing early, output-cache ETags and prefetch sharing.
- Live props: SSE resume, hidden tabs and metrics.

## [1.13.3] - 2026-12-10

### Performance

- SSR: read the renderer's `{head, body}` response with a vectorized unescape for the common shape. This cuts .NET CPU per SSR render over HTTP by about 76% and per embedded V8 render by 14–34%. Unusual responses use the previous reader.
- Props: faster writes of string, number and boolean leaves, synchronous loaders without an async state machine, smaller `InertiaProp` objects, Task loaders kept without an adapter, and pooled per-request async frames. Pages with many shared props no longer compare every key against every shared key. Wide pages render 15–17% faster, and pages with 30 or more shared props 16–47% faster.
- Partial reloads with `only` skip unrequested lazy props before resolving them. The response is unchanged.
- Memory cache store: entries with no tag beyond the built-in kind tag are written without the tag index or its lock. An untagged write is about 3.5x faster and its bookkeeping about half the size.
- Redis cache store: build keys in one step, read bulk values without a second copy (−48% allocated for 16 × 4 KiB), and compress with Brotli quality 2 (about 2x faster writes, output within 1–6%).
- PostgreSQL cache store: when the store builds its own pool from `ConnectionString`, it prepares its statements and skips the per-command connection reset. That halves PostgreSQL CPU per read. A setting the connection string names wins, so `Max Auto Prepare=0` opts out (needed for PgBouncer before 1.21 in transaction mode). On PostgreSQL 14 and later, the value column uses lz4 compression, which writes large values about 3x faster.
- Embedded SSR: `renderInertiaPage` may return the `{ head, body }` object itself instead of its JSON text. QuickJS and V8 then read the HTML straight from the object, so the bundle skips `JSON.stringify` and .NET skips decoding it. The template's `registerEmbeddedRender` returns the object. Bundles that return JSON text keep working, and the optional Node adapter accepts both. The V8 native library's ABI version is now 2, so it must come from the same package version.
- Native AOT: `<InertiaSsrHttp>false</InertiaSsrHttp>` lets the trimmer drop SSR over HTTP (about 0.3 MB) in an app that renders only with an embedded engine or not at all. A configured HTTP renderer then fails options validation at startup. New AOT projects from the template with an embedded engine set it for Release builds.
- SSR cache keys for named mounts no longer allocate the mount name per request.
- Antiforgery with `XsrfCookieRefresh.Lazy`: a validated token pair is remembered for a minute per user, which cuts a page load's CPU by about 65%. Unsafe requests are still fully validated. Lazy is now the recommended mode; `Always` stays the default.
- Antiforgery marks only form-binding endpoints for endpoint routing, so other requests allocate no `HttpContext.Items`.
- `AddInertia` no longer warms the Data Protection key ring at startup unless the app registered Data Protection itself. The ring loads on the first flash instead, which saves about 5 MB of memory at rest (JIT and Native AOT).
- Live props: size the backplane and SSE event buffers from the payload, and write SSE events straight to the response.
- SignalR: after a backplane outage, connections are aborted over 10 seconds instead of all at once, like the SSE transport's `retry:` spread.
- The SSE client helper in the samples and templates keeps its open stream until the replacement connects when the channel set changes. Channels kept across a navigation no longer trigger a reload.

### Documentation

- Live props: how to keep a channel with many subscribers from reloading all at once, and when to prefer SSE over SignalR.
- PostgreSQL cache: connection settings and the PgBouncer requirement.
- Antiforgery: Lazy refresh is the faster mode.

## [1.13.2] - 2026-12-09

### SSR

- SSR prewarming skips responses with caching disabled and validates concrete app-relative URLs, including query variants. On-demand warmup deduplicates URLs, matching startup warmup.
- Compare embedded V8 and QuickJS, Node.js and Bun sidecars, and managed Node.js and Bun processes on the same React pages with JIT and Native AOT. The benchmark includes uncached SSR and first visits with and without prewarming.

## [1.13.1] - 2026-12-09

### Security

- Update the .NET SDK and benchmark images to the December servicing release. Deploy .NET 10.0.16 or .NET 11.0.1 on framework-dependent hosts. Republish self-contained and Native AOT apps with a patched SDK.
- Remove existing SignalR group membership when a repeat subscription is denied. Disconnect if the group removal fails.
- Bound QuickJS dispatch, release cancelled page buffers promptly and apply the startup timeout when replacing workers.
- Redact credentials and nested destinations in DevTools URLs. Apply configured header masks to recording metadata as well as detailed entries.

### Performance

- Avoid repeated splitting and intermediate allocations when merging response `Vary` headers.
- Size eligible DevTools request buffers from the declared body length and check for additional bytes.

## [1.13.0] - 2026-12-08

### Added

- `Inertia.Net.Ssr.V8` brings in-process V8 SSR to Linux x64 with glibc 2.39 or newer. It defaults to one isolate with a 128 MiB heap budget and replaces workers after recoverable faults. It supports JIT and Native AOT.
- Templates can select QuickJS or V8 with `--ssr-engine`. Both use the main Vite config to build one classic bundle and include an optional Node adapter for that same file.
- Shared JavaScript helpers revive opt-in BigInt props and add Web API shims for embedded rendering.
- `LogJavaScriptConsole` enables bounded component-aware JavaScript logging in both embedded engines. `ReloadBundleOnChange` lets a Development host load a rebuilt bundle.

### Fixed

- Keep managed SSR health probes on separate connections from renders. This prevents Bun response interruptions observed when its health probes shared the render pool.

## [1.12.1] - 2026-12-05

This patch release adds three options (`InertiaRedisCacheOptions.MaxSsrEntries`, `InertiaPostgresCacheOptions.MaxSsrEntries` and `SsrNodeProcessOptions.ReadyOutput`) and changes defaults and behavior in the items marked below (M2, L1, L4, L5, L6). It is a security hardening release.

### Added

- `InertiaRedisCacheOptions.MaxSsrEntries` and `InertiaPostgresCacheOptions.MaxSsrEntries` (default 10,000; `null` for no cap; must be positive). SSR cache keys include the page URL with its query string, so `/page?x=<random>` made an unbounded number of entries in Redis or PostgreSQL. Redis removes the SSR renders closest to expiring past the cap on each SSR write, using a sorted-set index (`{KeyPrefix}v2:ssr-index`, under the same prefix, so the Cluster hash-tag rule still applies). PostgreSQL deletes them in its background sweep (on each instance's first write, then every 1,024 writes; a partial index on SSR rows keeps it cheap), so the table can briefly hold up to 1,024 more per app instance until the next sweep or until they expire; the sweep now runs when `AutoRemoveExpired` or `MaxSsrEntries` is set. The in-memory store was already capped. On Redis, renders stored before the upgrade are not in the index and expire on their own TTL.
- `SsrNodeProcessOptions.ReadyOutput` (default `Inertia SSR server started.`; `null` turns the check off), see M2 below.

### Security

- M1: SSR cache entries in Redis and PostgreSQL are capped (`MaxSsrEntries`, above).
- M2: the managed Node sidecar is trusted only once its own process prints the ready line on stdout, the line `createServer` from `@inertiajs/*/server` prints once it listens. An answer on `/health` before that is ignored: another local user could have bound the port first and would receive every page's props and could inject HTML. A warning naming `ReadyOutput` is logged if `/health` answers for 10 seconds without the line. A custom SSR server must print the line or set `ReadyOutput = null`. Use an absolute `Node.Executable` path in production.
- L1: `Inertia.Location(url)` and FastEndpoints `InertiaLocationAsync` throw `ArgumentException` unless the URL is relative or `http(s)`, because the client sets `window.location` to it and a `javascript:` or `data:` URL would run script. The scheme is read as a browser does (tabs, newlines and leading spaces are ignored).
- L2: `X-Inertia-Partial-Data`, `X-Inertia-Partial-Except`, `X-Inertia-Reset` and `X-Inertia-Except-Once-Props` lists with more than 256 entries are ignored: an oversized `X-Inertia-Partial-Data` matches no prop, and the others count as absent.
- L3: the Inertia output-cache policy also refuses to store pages when history encryption is on globally (`InertiaOptions.EncryptHistory`), not only per request.
- L4: the DevTools default reader (no `Authorize`, Development only) also refuses requests with no remote IP address (a Unix socket or named pipe, as behind a proxy) and requests with `Sec-Fetch-Site: cross-site`. Set `Authorize` in those setups.
- L5: `PaginationOptions.MaxPage` defaults to 10,000 instead of `null`. Pages beyond it are empty and run no query, and the page at the ceiling reports no next page (`HasMore` false, `LastPage` at most `MaxPage`; `Total` stays the real count). `null` still means no ceiling.
- L6: the encrypted state cookie (flash data and errors) expires after 1 day, and its Data Protection purpose is now `Inertia.Net.State.v3`.

### Changed

- Behavior changes to check when upgrading: the managed SSR sidecar needs the ready line (M2); `Location(url)` throws for other schemes (L1); the DevTools default reader refuses proxied and cross-site requests (L4); pagination stops at page 10,000 (L5); state cookies written by older versions are dropped once, so pending flash, errors and history flags are lost on upgrade (L6).
- PostgreSQL cache: on first use after the upgrade, `AutoCreateTable` adds the index `{table}_ssr_expires_at_idx` to an existing table, which blocks writes to it while it builds. On a large table, create it beforehand without blocking: `CREATE INDEX CONCURRENTLY IF NOT EXISTS inertia_cache_ssr_expires_at_idx ON inertia_cache (expires_at) WHERE starts_with(key, 'inertia:ssr:');` (use your table name). With `AutoCreateTable = false`, run that statement in a migration.

### Documentation

- Documented that any PostgreSQL role that can connect can `NOTIFY` on the live backplane channel, that the managed sidecar's `/render` and `/shutdown` are unauthenticated on loopback, and that live endpoints (SSE and SignalR) need Kestrel connection limits or a rate limiter.
- Renamed "SSR with QuickJS" to "Embedded SSR" in the docs and READMEs, to describe rendering inside the .NET app. The page still covers QuickJS, the engine used today. The old `/docs/ssr-quickjs` URL redirects to `/docs/embedded-ssr`.
- The Server-side rendering and Embedded SSR pages are rewritten for newcomers: what SSR does and when it helps, the two places renders can run, what each mode means, and how fallbacks keep pages working.
- The docs site serves its favicon, touch icon and social preview image again (`og.png`): the container image left them out.

## [1.12.0] - 2026-12-05

### Added

- SSR render-behind: with `SsrCacheOptions.RenderBehind` (or `WithSsrCache(duration, staleFor, renderBehind: true)`), a `Preferred` page with no cached render is served client-rendered and rendered after its response, once per page and app instance, within the refresh byte budget; the next requests get the cached render. `Required` pages still render during the request. Metric outcome `deferred`, reason `render-behind`.
- SSR prewarm: `SsrCacheOptions.PrewarmPaths` lists pages requested through the app's own pipeline once it has started (after its managed SSR process is ready), two at a time, as anonymous HTML visits carrying `X-Inertia-Prewarm: 1`, so their server-rendered HTML is cached before the first visitor. `IInertiaSsrPrewarmer.WarmAsync` warms pages on demand, for instance after clearing the cache. A prewarm request renders during the request even with render-behind.
- New package `Inertia.Net.Ssr.QuickJs`: `o.Ssr.UseQuickJs()` server-renders pages inside the app's process with QuickJS, with no Node.js sidecar. Renders run on worker threads (`Workers`, default half the processor count, 1–8) through the SSR gateway, so the render cache, render-behind, prewarm, `Ssr.Mode`, `Ssr.Timeout` (which interrupts the script), the circuit breaker, metrics and the health check all apply. Each worker replaces its runtime after `RecycleAfterRenders` renders, above `MaxHeapBytes`, or after an interrupted or out-of-memory render, or a failed one that left promise jobs queued, once the render's response is on its way. Loading the bundle at startup is bounded by `StartupTimeout` (default 10 seconds). With `Ssr.Concurrency.MaxActive = 0`, renders beyond the workers still wait in the gateway, within `Ssr.Timeout`. The bundle is a classic script that sets `globalThis.renderInertiaPage`, with `URL` from `core-js` and empty `File`, `Blob`, `FileList` and `FormData` classes for `@inertiajs/core` (see the package README). The package carries the native library for linux-x64/arm64 (glibc 2.28+), linux-musl-x64/arm64, osx-arm64 and win-x64, and supports Native AOT. On the React, Vue and Svelte fixtures, output matches the Node SSR server byte for byte. One worker over 5,000 renders: native memory grew a median 0.02–0.07 MiB per 500 renders; over 20,000 renders it rose once by about 17 MiB, then stayed flat across 20 runtime recycles. CPU per render of a 25-row page: React 8.1–9.1 ms, Vue 2.7–3.3 ms, Svelte 1.3–1.4 ms on a loaded test VM; 4.95, 1.56 and 0.81 ms on a GitHub-hosted `ubuntu-latest` runner, where CI fails a change above 10 ms (React) or 1.5 ms (Svelte). The linux-musl-arm64 library is built without profile-guided optimization.
- Sample `samples/MinimalApi.React.QuickJs`: a React app server-rendered with `UseQuickJs`, with its embedded bundle config and a Playwright spec (server-rendered first visit, hydration, navigation, no console errors).
- `dotnet new inertia --ssr-engine quickjs` (React, Vue and Svelte): the starter renders pages in its own process with `Inertia.Net.Ssr.QuickJs`. It includes the embedded entry, the Web API globals, `vite.embedded.config.ts`, and a `build` script that writes `ssr/embedded.js`. It also works with `--aot`. Without the option the generated files are unchanged.

### Performance

- Render Vite tags once for every path base when `Vite.AssetBaseUrl` points at a fixed CDN, instead of once per path base.
- Allocate nothing when adding `Vary` to a response that has none.
- Parse broadcast props once into an owned `JsonElement` instead of parsing a document and cloning its root.
- Skip parsing request cookies when no `Cookie` header can hold the Inertia state or session cookie name.
- Return a loaded Vite manifest and its hash without a clock read or candidate scan outside Development.
- `UseInertia` skips the response-body and DevTools feature lookups for requests that are neither Inertia requests nor recorded.
- Pooled props writers reuse their merge, deferred and once metadata lists, and top-level prop paths reuse the key string.
- The SSE stream loop waits on its event queue alone; the idle ping goes through the queue, so delivering an event allocates nothing per subscriber.
- Compute SSR render-cache keys with a per-thread hash and one string allocation.
- A page whose size hint was learned from an earlier page above 1 MiB starts in a pooled 4 KiB buffer and allocates the large size only if it outgrows it.
- DevTools writes redacted response bodies and prop values straight from the parsed page instead of cloning and redacting a copy.
- Write string, integer and boolean props straight to the JSON writer when the built-in converters would write them (5–9% fewer instructions per render on flat pages).
- Skip the shared-key scan for page props whose key cannot match a shared key (13–22% fewer instructions per render with 10–64 shared props).
- Pool the async state machines of props that complete asynchronously (36–43% less allocation per render with yielding props).
- Partial reloads with up to 8 `only` keys skip unrequested plain page props before writing (1 of 100 props: −47% instructions; 1 of 1,000: −64%).
- A page's cache stores run together: a missing prop's loader runs at once, its store (with a read just before it, so a value another app instance wrote meanwhile is kept) is handed to the render, and the render awaits them all before it ends. A page with many missing props uses one store connection per prop at once (65 PostgreSQL connections for 64 props). A page of 16 missing props on Redis: 39–50 ms → 4.1–5.3 ms; on PostgreSQL: 55–57 ms → 8.5–10 ms (on a loaded test VM).
- The Redis store reads a page's cached props with one `MGET` instead of a `GET` each (on Redis Cluster only when `KeyPrefix` has a hash tag; otherwise key by key as before), and a single read goes into a pooled buffer. 16 cached props: 16 commands → 1, client allocation 29.0 → 20.1 KB per page (−30%), p50 −9%, p90 −18% on a local server; at 4 props p50 was +9% and p90 −10%.
- DevTools recording writes an entry in one pass over the page's bytes: nested values share one metadata record, the page and its prop values are copied with sensitive values replaced instead of parsed into a tree, and the entry buffer is sized up front. Recording an 88 KB page: 24.8 → 4.6 MB allocated and 55–81 → 7 ms CPU; 1 KB page: 293 → 47 KB. Stored entries are unchanged; recording off is unchanged (216 B).

## [1.11.0] - 2026-12-04

### Added

- `Inertia.Net.Testing`: `PropJsonAtMost` checks an individual prop's original UTF-8 JSON size.
- `Pagination.PaginateCappedAsync` exposes capped totals to applications using Dapper, raw SQL or other data sources.
- The `Inertia.Net` meter reports prop-cache lookup counts and duration by outcome and mount.

### Performance

- Keep reusable page buffers in the pool when the measured page size leaves enough room below its 1 MiB boundary.
- Skip copying unrequested cached child objects during partial reloads with dotted overrides.
- Batch eligible PostgreSQL prop-cache reads; loader order and cache-miss handling are unchanged.
- Reuse the Vite integrity index across tag sets from the same manifest.
- Avoid growing the SSR response buffer before confirming there are more bytes to read.
- Reuse the recorded UTF-8 metadata for DevTools entry summaries.
- Send idle SSE heartbeats from a timer signal while keeping the channel read pending.

## [1.10.4] - 2026-12-03

### Added

- `WithInertiaLazyShare(key, factory)` for route-group and endpoint shares skips pure factories on partial reloads that leave their key out.
- `Inertia.Net.EntityFrameworkCore`: `ToCursorPageWithComparisonAsync` accepts a provider-translatable comparison for two uniformly ordered keys. Npgsql's row-value comparison can seek directly into a large group of equal leading keys.
- `Inertia.Net.MongoDB`: `ToProjectedCursorPageAsync` fetches just the list fields and both cursor keys. It accepts cursors from the existing two-key pager.
- `Inertia.Net.Testing`: `PageJsonAtMost` asserts the original UTF-8 page size, and `VisitWithOncePropsAsync` reuses the initial page's unexpired once values on a subsequent visit.
- `--inertia-types --check` checks the generated TypeScript declarations and routes without changing files.
- `InertiaHead.Alternate(language, href)` emits several alternate-language links with independent head keys.
- `inertia.output_cache.bypasses` explains why the Inertia output-cache policy vetoed lookup or storage. Recorded DevTools entries include `propValueBytes` for non-redacted props.

### Performance

- Capped EF Core and MongoDB numbered pages skip the count when their lookahead already proves a lower bound strictly greater than the cap.
- Vite components whose module is absent from the manifest share the cached fallback tags.
- Single-token Inertia list headers reuse the original string, and live messages avoid a temporary JSON document clone.
- Pending stale SSR refresh inputs have a host-wide 32 MiB budget (`Ssr.Cache.RefreshMaxPendingBytes`). When the budget is used, stale output is still served and a later request can retry the refresh.
- PostgreSQL cache expiry cleanup runs in bounded background batches instead of delaying the triggering write. Set `AutoRemoveExpired = false` if you already schedule expiry cleanup externally.

## [1.10.3] - 2026-12-02

### Added

- `InertiaOptions.OnVersionChange` and `OnEmptyResponse` hooks for the version-mismatch `409` and the empty-response redirect back.
- A request rejected as too large (`413`) becomes a redirect back with an `upload` error for Inertia forms, and a `422` for `useHttp` and Precognition requests (`RequestTooLargeErrorKey`, `RequestTooLargeMessage`).
- `Inertia.Net.Mvc`: Razor Pages support. `InertiaModelStateFilter` also runs before page handlers, and `PageModel.InertiaView(props)` and `PageModel.Inertia(component, props)` render pages.
- `Inertia.Net.Testing`: `HasMerge`, `HasPrepend`, `HasDeepMerge`, `HasMatchOn`, `HasOnce`, `HasRescued`, `EncryptsHistory` and `ClearsHistory`; `AssertRedirect`, `AssertInertiaLocation` and `FollowRedirectAsync` on responses; `LiveRecorder` and `FakeBackplane.AssertPublished` for live props.
- `ExcludeInertiaPagesFromDescription()` leaves page endpoints out of OpenAPI and API Explorer descriptions.
- Settings for a route group, endpoint or MVC controller: `WithInertiaShare`, `WithInertiaHistoryEncryption`, `WithInertiaSsr` and `WithInertiaRootView`, and the attributes `[InertiaEncryptHistory]`, `[InertiaSsr]` and `[InertiaRootView]`.
- `CacheInertiaOutput()`: ASP.NET Core output caching for anonymous pages, keyed on the Inertia request headers, that never stores a response with per-visitor state.
- `o.ShareAbilities(key, policies...)` shares whether the current user passes each authorization policy.
- `o.Vite.Integrity` adds subresource integrity hashes from the Vite manifest to the asset tags.
- `o.Props.SkipUnrequestedSharedFactories` skips the shared factories a partial reload does not request.
- `Inertia.Net.Postgres`: `AddInertiaPostgresCache()` keeps cached props and SSR renders in an `UNLOGGED` PostgreSQL table, so a deployment needs no Redis for the cache.
- Analyzers INERTIA005 to INERTIA007 report paging calls that throw at run time: an unordered numbered page, an ordered cursor page, and a nullable or unsupported cursor key.
- Capped page totals: `ToCappedPageAsync(request, countLimit: 1000)` for EF Core and MongoDB stops counting after the limit and sets `Page<T>.TotalIsLowerBound` (written as `totalIsLowerBound` only when true).
- `CursorOrder<T>`: cursor pages ordered by any number of keys, each ascending or descending, for EF Core and MongoDB.
- `Inertia.Net.Mvc`: a form over the body size limit that fails MVC model binding gets the `RequestTooLargeErrorKey` error too.
- `dotnet new inertia` options: `--ssr` (SSR entry and build, a Node process the app supervises, and a one-minute SSR cache), `--live sse|signalr` (the Todos list as a live prop that refreshes every open tab) and `--aot` (`PublishAot`).
- `dotnet new inertia-crud --entity Product`: list and create/edit pages for one entity, with named endpoints, validation, an in-memory store to replace, and React, Vue or Svelte pages.
- `Inertia.Net.Aspire.Hosting`: `WithInertiaVite()` runs the app's Vite dev server as a .NET Aspire AppHost resource and passes its URL to the app.
- The configuration key `Inertia:Vite:DevServerUrl` sets `o.Vite.DevServerUrl` of the default mount when code leaves it unset.

### Performance

- Write the page JSON or SSR body of a first visit in flushed 32 KB slices when it is larger than that, as JSON responses already do, so Kestrel no longer holds a second full copy of a large HTML document.
- Unpack dotted top-level props (`auth.user`) without a dictionary per render on pages with up to 16 props: 1,840 to 1,376 B and 3.5 to 2.6 µs per render in the render probe.
- Keep the SSR HTTP handler for the life of the app. The transport already recycles connections every 2 minutes, so the factory's own 2-minute handler rotation only made in-flight renders reconnect together.
- `InertiaCompiledPager.Create(...)` compiles an EF Core page query and its count once. In the SQLite probe a page took 228 instead of 336 µs and allocated 47.8 instead of 64.6 KB.
- EF Core cursor orders of three or more keys also get the inclusive leading-key bound that lets an index seek.
- `Inertia.Net.Live.Sse`: encode each event to UTF-8 once for all subscribers instead of once per stream, and reuse each stream's heartbeat timer instead of creating a linked cancellation source per wait.
- `Inertia.Net.Live.Sse`: after a backplane gap, each closing stream sends a random `retry:` delay of 1 to 10 seconds, so clients reconnect and reload over several seconds instead of all at once.
- `Inertia.Net.Redis`: the built-in `inertia:props` and `inertia:ssr` tags are no longer kept as Redis sets. An entry without tags of its own is a three-command script around one `SET` instead of about ten commands, and no set grows with every cached entry. Clearing a kind scans its keys.
- `Inertia.Net.Redis`: values of 1 KB or more are stored Brotli-compressed when that makes them smaller (`InertiaRedisCacheOptions.CompressionThreshold`).
- Parse each SSR server's render URL once instead of on every render, and reuse the mount's metrics instead of resolving them per response.

### Changed

- `Inertia.Net.Redis`: keys now live under `{KeyPrefix}v2:`, because the stored value format changed. During a rolling deploy, instances before and after 1.10.3 do not share cache entries or invalidations; old entries expire on their own. If stale entries matter, clear props and SSR renders (`IInertiaCache.ClearPropsAsync`, `ClearSsrAsync`) once the rollout ends. `RemoveByTagAsync(InertiaCacheTags.Props)` now removes every cached prop, including an entry written by a custom store caller without that tag.
- An Inertia form whose body is too large now gets a redirect back with an error instead of a raw `413`. Set `RequestTooLargeErrorKey = null` to keep the old behavior.

## [1.10.2]

### Added

- `ExpiresAt(DateTimeOffset)` gives once props a fixed expiry on subsequent visits.
- `Vite.PrefetchEntries` limits production prefetch to selected manifest chunks and their static dependencies.
- `WithInertiaQuery(...)` adds endpoint-specific query types to generated TypeScript routes and exports their `RouteQueries` contracts.

### Performance

- Reuse cached JSON leaves when overlaying dotted props, avoiding copies of values that partial reloads can omit.
- Give eligible two-column EF Core cursor queries an inclusive leading bound so a matching index can seek into deep pages.

## [1.10.1] - 2026-11-28

### Security

- Apply the configured private-channel policy independently for SignalR and SSE. End authenticated SSE delivery at ticket expiry.
- Enforce HTML-safe page data even when an application JSON converter writes raw JSON.
- Omit ordinary markup bodies and credential-bearing URL fragments from DevTools recordings.

### Fixed

- Keep pending flash and errors through speculative redirects, and distinguish prefetch page responses in caches.
- Honor the SSR connection timeout configured for each mount.
- Recover from a PostgreSQL live-backplane queue overflow even when the publisher goes quiet.
- Reconcile retained live props after the SSE client opens a replacement stream.

### Performance

- Learn separate buffer sizes for full and partial responses of the same page.
- Avoid taking a snapshot of every subscriber in the SSE publish loop.

### Migration

- The cookie state store now binds encrypted state to its mount. Old and new instances cannot read each other's pending redirect state during a rolling deployment. This affects flash, validation errors and history flags. Session-backed state has no format change.
- SignalR now uses its explicit `Authorize(...)` rule before the application-wide fallback. If an application relied on a shared authorizer to override the SignalR rule, remove the explicit rule or put the intended policy in it.

## [1.10.0] - 2026-11-28

### Added

- Live props backplanes: every published event reaches every app instance and every worker, so SSE (with no sticky sessions) and SignalR scale out.
  - `Inertia.Net.Redis`: `AddRedisBackplane()` over Redis pub/sub, with sharded pub/sub (`SPUBLISH`) for Redis 7+ clusters.
  - New package `Inertia.Net.Postgres`: `AddPostgresBackplane()` over `LISTEN`/`NOTIFY`, publish on commit (`PostgresLiveBackplane.PublishAsync(message, connection, transaction)`), large messages through a table, `CreateTableSql()` for migrations, and a separate `ListenConnectionString` for PgBouncer.
  - `IInertiaLiveBackplane` and `IInertiaLiveLocalTransport` for other stores and transports; `LiveWire` reads and writes the [wire format](docs/protocol.md#live-backplane-wire-format).
  - When a backplane misses messages, SSE closes its streams and SignalR aborts its connections, so clients reconnect and reload.
  - Metrics `inertia.live.backplane.{published,received,resyncs,oversize,errors}` on the `Inertia.Net` meter.
- `IInertiaLive.CreateMessage(...)` builds the `LiveMessage` that `PublishAsync` would send.
- `Inertia.Net.Testing`: `FakeBackplane` for tests of several instances in one process.
- `InertiaLiveSignalROptions.AllowExternalHubLifetimeManager`.
- `Inertia.Net.Redis` depends on StackExchange.Redis 2.13.23 (was 2.9.17), which routes sharded subscriptions correctly during slot migrations.
- Docs: Live props at scale, Background jobs.

### Changed

- `AddSse()` and `AddSignalR()` register local transports behind one relay broadcaster instead of an `IInertiaLiveBroadcaster` each. An `IInertiaLiveBroadcaster` you register yourself still wins.
- With both SSE and SignalR registered, each uses its own `Authorize(...)`; an `ILiveChannelAuthorizer` you register yourself is the shared fallback.
- An SSE stream closed for falling behind (or after a backplane gap) is aborted if it has not ended 5 seconds later, so a stalled client cannot keep it open.
- The SSE transport delivers through a channel index (no scan of every connection) and reads `InertiaLiveSseOptions` through `IOptionsMonitor` for each new stream.
- With an Inertia backplane, SignalR refuses to start when the hub uses another `HubLifetimeManager` (SignalR's Redis backplane, Azure SignalR), because every event would arrive twice. Set `AllowExternalHubLifetimeManager` to opt out.

### Migration

- `IInertiaLive.CreateMessage` has default implementations, so existing `IInertiaLive` implementations still compile; the page-serializer overload throws `NotSupportedException` on them until they implement it.
- With a backplane, the publishing instance's own clients get an event back through the store (one round trip later) instead of at once, so every instance delivers in the same order.
- Behind a load balancer, SignalR still needs sticky sessions unless clients skip negotiation (WebSockets only); SSE needs none.

## [1.9.11] - 2026-11-28

### Added

- `Inertia.Net.Live.Sse`: live props over Server-Sent Events, with the same channel rules and `ILiveChannelAuthorizer` as SignalR and the client transport `ClientApp/lib/inertia-sse.ts`. For apps that run as one instance; there is no backplane.
- `.Timeout(TimeSpan)` bounds a prop loader, sequential or `Parallel()`. With `Rescue()` the prop is left out and listed in `rescuedProps`; without it the render fails with a `TimeoutException`.
- `o.Vite.StartDevServer` runs the package's `dev` script with the app in Development and stops it with the app. New apps from `dotnet new inertia` turn it on, so `dotnet watch` alone starts both.
- `dotnet new inertia-page --component Users/Index` writes a page record and its React, Vue or Svelte page file.
- Analyzers INERTIA003 (a `Parallel()` or `staleFor` loader that captures an `HttpContext` or a `DbContext`) and INERTIA004 (`Cache(...)` on a loader that returns an `InertiaProp`).
- DevTools records `durationMs` for each prop, and each loader gets an `inertia.prop` activity while a listener is attached.

### Changed

- A validation failure of a `useHttp` request (`X-Requested-With: XMLHttpRequest` without `X-Inertia`) now gets `422` `{ message, errors }` with client keys on Minimal APIs, MVC and FastEndpoints, instead of the `400` validation problem (or, for plain MVC controllers, the action running with an invalid `ModelState`). Requests without `X-Requested-With` are unchanged.

### Fixed

- A prefetch between a redirect and the visit no longer consumes the flash data and validation errors meant for the visit.

## [1.9.10] - 2026-11-28

### Added

- Preload the current lazy page module in first-visit HTML with `Vite.PageModule`.
- Check published Vite entry files and their dependencies with `AddInertiaVite` readiness checks.
- Generate destination components for named GET routes to support instant visits.
- Page projected MongoDB finds with `ToProjectedPageAsync`.
- Test live form validation with Precognition request and response helpers.

## [1.9.9] - 2026-11-28

### Fixed

- DevTools applies the request capture budget to already-bound multipart forms and continues to record file metadata only.
- The generated starter caps shared demo todos at 100 and shows a validation error when full. Projects generated earlier can apply the same cap to their own demo store.
- Queued stale refreshes honor intervening prop and SSR cache invalidations. Cache mutations wait only for pending writes matching their key or tag.
- The Redis adapter disposes multiplexers it creates and leaves the lifetime of injected connections to the application.
- External and fragment redirects eligible for conversion vary on the prefetch header. The default SSR HTTP handler disables cookies and the render parser requires a complete JSON document.
- SSR refresh work reserves capacity before copying page data for pending responses.
- The partial-selector benchmark holds the rendered output constant and measures extra optional loaders separately.

## [1.9.8] - 2026-11-28

### Fixed

- An Inertia page response no longer passes through a second buffer. 1.9.7 routed every Inertia XHR response through a stream
  writer so converted redirects could drop their body; page JSON now goes straight to the server's writer again. On a 475 B page
  this is 1,184 B allocated per request instead of 1,480 B. Redirect bodies are still dropped.
- `IInertiaCache` removals and replacements only discard the loads in flight of their own key or tag. Before, any mutation
  discarded every load in flight on the app instance, so an app that invalidated per-user entries under load stored and shared few
  of its loads. `ClearPropsAsync` no longer discards SSR renders in flight, nor `ClearSsrAsync` prop loads.
- A previous-URL cookie with non-ASCII characters is ignored. `Back()` used to answer `500` on Kestrel for such a hand-made cookie.
- A cursor whose string key holds U+0000 is ignored (the first page is returned), as other malformed cursors are. PostgreSQL
  rejects that character in a text parameter.

### Changed

- The version-mismatch `409` sends the request's path and query in `X-Inertia-Location`, not the absolute URL, so it no longer
  reflects the `Host` header or an unforwarded `http` scheme. The Inertia client resolves it against the page's origin. A path that
  starts with `//` keeps the absolute form. See deliberate deviation 14 in `docs/protocol.md`.
- With a cache store that does not answer at once (Redis), the store reads of a page's cached props start together instead of one
  round trip after another: 20 cached props on a local Redis took about 20 ms and now take about 2 ms. Loaders still run in turn
  unless marked `Parallel()`. A cached prop is therefore read before the loaders of the props ahead of it have run.

### Added

- `Props.CacheMaxBytes`: a byte cap for cached props in the default store. When set, they are kept in a private cache whose least
  recently used entries are evicted, as SSR renders are. The default (`null`) keeps them in the app's `IMemoryCache`.
- `Pagination.MaxPage`: the last numbered page a bound `PageRequest` may fetch. A page beyond it is empty and runs no query or count.
- Starter templates: `lint` ([oxlint](https://oxc.rs)), `format` and `format:check` (oxfmt) scripts. React type-checks with TypeScript 7,
  Svelte with TypeScript 7 through `svelte-check --tsgo`, and Vue with TypeScript 6 (was 5.9). Outside Development the starter
  redirects to HTTPS and sends HSTS.

## [1.9.7] - 2026-11-26

### Fixed

- External and fragment redirects converted to Inertia `409` responses now discard the original body, content length and content
  type. Stream and pipe writes follow the same rule, including on Kestrel; unconverted redirects keep their bodies.
- DevTools list responses now contain metadata summaries rather than full entries. Fetch an entry by ID for its details.
- DevTools redirect metadata prefers Inertia control headers and no longer treats a successful response's ordinary `Location`
  header as a redirect.
- DevTools prop metadata normalizes null/false fields, retains deferred-delivery groups, classifies reset on ordinary values, and
  reports nested merge direction and match-on/deep-merge flags on the owning prop rather than its child values.
- Previous-URL tracking no longer replaces the remembered URL for a non-Inertia AJAX render.
- Cyclic or excessively deep literal props now fail safely during parallel planning instead of overflowing the process stack.
  Manual page JSON writers also respect the configured serializer depth limit.
- Empty `Vary` fields/tokens are discarded. DevTools full navigations no longer inherit an incoming batch ID; untagged entries use
  global rather than per-tab retention, and equal-timestamp entries retain completion order.

### Added

- Bounded DevTools capture for ordinary text/JSON responses, metadata-only summaries of already-parsed multipart uploads, and
  render source locations when symbols are available. Recording never reads file contents just for inspection. Malformed structured
  bodies and invalid UTF-8 remain omitted to prevent raw-text fallbacks from bypassing secret redaction.
- `State.RememberPartialReloads` optionally remembers same-component partial reload URLs; the default remains false.
- `HttpContext.Inertia().FlushShared()` clears configured/request shares for one request without mutating application defaults.
  `InertiaErrorPagesOptions.IncludeSharedProps = false` omits shared data on error pages while retaining validation errors and status.
- `InertiaDevToolsOptions.ExcludePaths` excludes exact paths or trailing-`*` prefixes from recording.
- Regression coverage for upstream-equivalent classifier branches, request-type precedence, body limits, redaction, recorder failure
  isolation, broadcast capture isolation, storage expiration/pruning, pagination, shared/once metadata and SSR diagnostics.

### Compatibility notes

- All packages use version 1.9.7; framework and dependency versions are unchanged.
- Custom DevTools consumers must read list items as metadata objects, not full entries. The detail endpoint is unchanged.
- Upload capture uses the application's parsed form without buffering uploads solely for recording. Configurable body/memory limits,
  authorization, redaction and the documented protocol deviations remain in force.

## [1.9.6] - 2026-11-26

### Fixed

- Inertia `QUERY` requests now follow redirects with `GET`: both ordinary `302` redirects and empty-`200` redirects become `303`,
  matching PUT, PATCH and DELETE. This also covers `Back()` and rate-limit redirects.
- DevTools reads no longer consume pending flash data or validation errors. Entries report absolute request URLs, and discovery
  reports the base path for apps hosted under a subdirectory.
- DevTools prop metadata uses boolean `once` and `live` flags, records always/optional types and merge resets, and includes the
  direction for deep merges. The page's `liveProps` still carries listener details.

### Added

- `HttpContext.Inertia().ForgetFlashed(...)` removes current or restored flash values, including nested paths. Literal dotted
  keys take precedence; remaining values keep their normal lifetime.
- `Render(...).PreserveBigIntegers(bool)` overrides the global setting for one response. Props, cached props and flash follow the
  same choice. Cached numbers can be reused by responses with either setting.
- `BroadcastPropsAsync(http, props)` resolves prop definitions for `IInertiaLive.PublishAsync`, without visit filters or initial-load
  exclusions. Rescued values are omitted and dot-path keys stay flat.
- `Ssr.OnRenderFailed` receives typed diagnostics once before fallback or a Required-mode exception. Callback failures are logged
  without changing the response. Do not expose renderer diagnostics to end users.
- `InertiaTestingOptions` enables optional page-file existence checks. Normal prop/flash assertions decode `$bigint` markers only
  when the page enables preservation; the raw page stays unchanged.
- `InertiaOptions.ComponentTransformer` optionally transforms component names before rendering and page-file checks.

### Documentation

- A README quick start that works without the site, task-based navigation, and an agent guide with source/test locations and
  verification commands. Existing feature/reference anchors are preserved.
- Simpler setup and feature guides, updated plain-text/search indexes, and the `#155dfd` docs accent with readable dark-mode links.
- The official Inertia.js v3 **Kitchen Sink** demo is linked as the upstream Laravel/Vue learning reference, separately from the
  runnable .NET samples.

### Compatibility notes

- No framework or package dependencies changed. All packages use version 1.9.6.
- DevTools consumers must read `once` and `live` as booleans. Listener details remain in the recorded page object's `liveProps`.
- Native .NET completion callbacks run regardless of HTTP status. Unlike Laravel, no callback-suppression middleware is needed.
  A version-mismatch response still skips the handler, so its callbacks are never registered.

## [1.9.5] - 2026-11-20

### Security

- `dotnet new inertia --auth`: the demo account (`demo@example.com` / `password`) now signs in only in Development. A generated app
  run as Production or Staging starts with the demo account switched off, and the login page shows the hint only when it is on.
  Before, the fixed credential passed the normal password check in every environment and received a real authentication cookie.
  **Existing apps created with `--auth`:** the template change does not reach them. Either replace `UserStore` with your user database,
  or gate it the same way: register it as `builder.Services.AddSingleton(new UserStore(builder.Environment.IsDevelopment()))` and have
  `Find` return null when that flag is false. The login handler now uses `RedirectHttpResult.IsLocalUrl` for `ReturnUrl`.
- Cached SSR renders are keyed by mount as well as page JSON. Two mounts with different renderers that produced byte-identical page
  JSON (host-based branches, or a custom URL resolver with matching versions) could serve each other's HTML from the cache, including
  through a shared fill. Keys now start with `2.`, so entries written by earlier versions in a shared store are never read; they expire
  on their own.
- A rendered page (and the version-mismatch `409`) now varies on every request header that selects its content:
  `X-Inertia-Version`, `X-Inertia-Partial-Component`, `X-Inertia-Partial-Data`, `X-Inertia-Partial-Except`, `X-Inertia-Reset`,
  `X-Inertia-Except-Once-Props`, `X-Inertia-Error-Bag` and `X-Inertia-Infinite-Scroll-Merge-Intent`, next to `X-Inertia`. With only
  `Vary: X-Inertia`, a shared cache allowed to store a page could answer a partial reload with the full page, or the reverse, and a
  stale client with a current page. Existing `Vary` values are kept (case-insensitive) and `Vary: *` is left alone. Responses that are
  not pages keep `Vary: X-Inertia` only.
- DevTools recording is bounded by size as well as count and age. A page larger than `InertiaDevToolsOptions.MaxResponseBytes`
  (default 1 MiB) is no longer copied: its entry keeps the component, request type, status and size (`__meta.responseBytes`), with the
  response body omitted as `too-large`. Kept entries are limited to `MaxTotalBytes` (default 64 MiB) in all, oldest first, and the
  list API writes entries one by one instead of buffering a second copy of them.

### Fixed

- Cached props: `RemovePropAsync`, `RemoveByTagAsync`, `ClearPropsAsync`, `ClearSsrAsync` and `SetPropAsync` now wait for this app
  instance's cache writes already under way and stop older loads from storing or sharing their values. Before, a request arriving
  after a removal could join a fill that started before it and receive the old value, and a fill or refresh finishing after
  `SetPropAsync` could overwrite the new value for a full TTL. The request that started the older load still gets its own value.
  A refresh that timed out and later completes neither stores its value nor releases a newer refresh's claim.
- Redis store: removing a tag no longer removes an entry that was stored again under other tags after its first version (and its tag
  index) expired while the old tag's set lived on.

### Changed

- New benchmark `PartialSelectorBenchmarks` measures partial reloads with 1 to 32 selectors (results in `tests/Inertia.Net.Benchmarks/RESULTS.md`).
  Allocation grows with the list, mostly in header parsing; timings on the measuring host were too noisy to justify changing the
  matcher, so it is unchanged.

## [1.9.4] - 2026-11-17

### Fixed

- `--inertia-types` no longer fails the exit code when a named mount (`AddInertia("name", ...)`) has no TypeScript output path.
  Such a mount is skipped; the default mount still fails the run when neither `OutputPath` nor `RoutesOutputPath` is set.

## [1.9.3] - 2026-11-17

### Changed

- Rendering an object whose type has an `object` member (for example `record Row(int Id, string Name, object? Meta)`) no longer
  walks it member by member when those members hold plain values at render time: it is serialized in one call, as other plain DTOs
  are. 1,000 such rows under one prop render about 2.5x faster and allocate 192 B instead of 72 KB, within 1.3x of
  `JsonSerializer.Serialize` on the same array. Members that hold an `InertiaProp`, a props dictionary, a `JsonElement` or a
  `JsonNode`, polymorphic types, and literal objects filtered by a partial reload are still walked. The JSON is unchanged.
- The fixed page keys (`component`, `props`, `url`, `version` and the metadata keys) are encoded once instead of on every render.
  The output is unchanged.

### Security

- `dotnet new inertia --auth`: Precognition validation requests to the login endpoint now have their own limit of 30 a minute per
  client instead of none, so validation can't be called without limit. Sign-in attempts keep their limit of 5 a minute.

## [1.9.2] - 2026-11-15

### Security

- DevTools: without an `Authorize` callback, the read API also refuses a request that carries `X-Forwarded-For`, `Forwarded`,
  `X-Forwarded-Host`, `X-Real-IP` or `Via`. An app run as Development behind a reverse proxy on the same machine (nginx's default
  `proxy_pass` sends a loopback `Host`) served every user's recorded entries to remote clients. A proxy that adds none of those
  headers still looks local; set `Authorize` there.
- `dotnet new inertia --auth`: the login rate limit skips Precognition requests only on an endpoint with
  `WithInertiaPrecognition()`, as the React sample does, so copying the policy elsewhere does not let the header bypass it. A comment
  points at forwarded headers, without which every client behind a proxy shares one bucket.
- `SECURITY.md` describes private vulnerability reporting. The release workflow builds and runs the tests in a job with read-only
  permissions; only the publish job can mint the NuGet key or write the GitHub Release.

### Fixed

- A hand-made cursor with a non-finite `double` key (`1e999`) is treated as invalid (first page) instead of being sent to the
  database, where SQL Server rejects it.

### Changed

- The SSR `HttpClient` no longer logs four `Information` lines per render and per liveness ping (`RemoveAllLoggers()`). SSR outcomes
  are still logged and counted. An app that wants them back calls
  `services.AddHttpClient(InertiaSsr.HttpClientName).AddDefaultLogger()` after `AddInertia`.
- Lines the managed SSR process writes to stdout and stderr are logged truncated to 2 KB, as SSR errors already are.
- Faster page rendering, with byte-identical output:
  - Values that cannot hold props (strings, numbers, records, lists of records) are serialized through the app's source-generated
    `JsonSerializerContext` when it is first in `TypeInfoResolverChain` and its settings match the app's JSON options, as in
    `dotnet new inertia`. System.Text.Json then runs the generated code instead of its general-purpose converters. Apps without a
    context, or whose context's settings differ, are unchanged.
  - One cached lookup per value type instead of two, and plain values are written without going through the async prop walk.
- Inertia (JSON) responses larger than 32 KB are written to the client in 32 KB pieces instead of in one call, so a large page no
  longer has a second full copy in the server's response buffers while it is being sent.
- Page and SSR buffers larger than 1 MB are no longer kept in the shared array pool after the request. Before, one very large page
  kept that much memory reserved for the life of the process; now the memory is freed once the page is sent. Pages under 1 MB
  are unchanged.
- Cursor pagination with a key selector that is not a plain member chain (`x => x.CreatedAt.Date`) interprets the selector instead
  of compiling it on every request.
- The performance page attributes the memory difference at rest to ASP.NET Core Data Protection, which `AddInertia` registers;
  Inertia.Net itself is about 1 MB.

## [1.9.1] - 2026-11-14

### Fixed

- `Inertia.Net.Redis`: a tag set kept the keys of entries that had expired on their own, so the `inertia:props` set grew for as long
  as the app wrote per-user or per-query entries. Writing an entry now removes up to two expired members from each of its tag sets.
- `UseTempDataStateStore()` with `AddSessionStateTempDataProvider()` read the session synchronously, blocking a thread on a
  distributed session store (Redis, SQL Server) and losing the state with a store that only reads asynchronously. The session is now
  loaded asynchronously before TempData reads or writes it.

### Changed

- `ToPageAsync` (EF Core and MongoDB) and `Pagination.PaginateAsync` skip the count query when the page already gives the total: a
  first page with no more rows, or a last page with rows. Middle pages and pages past the end still count.
- Fewer allocations, with unchanged output: head tags (+1,432 B per HTML render with five tags, was +3,608 B), live props (136 B
  each, was 333 B), keyset cursor pages in EF Core (5.3 KB, was 16.2 KB, with a composite key), the MVC Razor root view, the SignalR
  hub's typed authorizer and `AllowedOrigins` check, Redis writes with one tag, `UseInertiaAntiforgery()` requests, SSR requests,
  `PreserveBigIntegers` with `JsonElement` and `JsonNode` values, and the page analyzer and generator in the IDE.

## [1.9.0] - 2026-11-14

### Added

- Page records: a type implementing `IInertiaPage` names its component (`static string Component`), so `Render(new UsersPage(...))`,
  `o.TypeScript.Page<UsersPage>()` and FastEndpoints' `Send.InertiaAsync(page)` need no component string. `AddGeneratedPages()`
  (source-generated, AOT-safe) and `PagesFrom(assembly)` register every page record at once.
- Typed routes: `o.TypeScript.RoutesOutputPath` writes `routes.ts` with a typed function per named endpoint on Minimal API, MVC and
  FastEndpoints (`routes.users.show(1)` is `{ url, method }`), a variant per HTTP method, query strings, a path-base prefix, and
  `RouteBodies` with each route's request-body type.
- `<InertiaGenerateTypesOnBuild>true</InertiaGenerateTypesOnBuild>` writes the TypeScript files after every build, including the one
  in `dotnet publish`; the app runs without listening on a port.
- An analyzer in the `Inertia.Net` package: INERTIA001 (two page records claim one component) and INERTIA002 (a component with no
  page file under `$(InertiaPagesDirectory)`).
- Cookie authentication: `CookieAuthenticationOptions.UseInertiaRedirects()` redirects Inertia visits to the login page (302, or 303
  after POST, PUT, PATCH and DELETE) instead of the cookie handler's 401, and renders the 403 error page on access denied when error
  pages handle 403.
- Rate limiting: `InertiaRateLimiting.OnRejected()` sends a rejected Inertia submission back with a flash message and `Retry-After`,
  answers Precognition with `Precognition: true`, and leaves 429 to the error pages when they handle it.
- Scoped services in loaders: `Prop<TService, T>((service, ct) => ...)` gets the request's instance; parallel loaders and
  stale-while-revalidate refreshes get a scope of their own.
- Server head tags: `Render(...).WithHead(h => h.Title(...).Meta(...).Property(...).Link(...))`, `HttpContext.Inertia().Head`, and
  `o.Head.TitleTemplate`. The tags are in the first HTML response without SSR and travel as the `head` prop for the client's
  `serverHead: true`.
- `Inertia.Net.Redis`: a Redis `IInertiaCacheStore` for cached props and SSR renders shared by every app instance
  (`AddInertiaRedisCache`).
- `Inertia.Net.MongoDB`: `ToPageAsync` and `ToCursorPageAsync` for MongoDB finds, with `ObjectId` keys.
- Reloading scroll and merge props on a live event: `ClientApp/lib/inertia-live-reload.ts` in the templates
  (`liveReload(live, event, { only, reset })`), and `o.TypeScript.LiveEvents(...)` exports event names and channels from
  `routes.ts`. The SignalR client transport now delivers a channel's events to every subscriber.
- `dotnet new inertia --auth`: cookie sign-in with a login page (Precognition), a protected dashboard, logout, `auth.user` and a
  sign-in rate limit, for React, Vue and Svelte.
  Signing in returns to the page that asked for it (`ReturnUrl`, local paths only).
- `Inertia.Net.Testing`: `HasHead(key, contains)`, `WhereRoute(key, url, method)` for `{ url, method }` props, and a test-host recipe
  in the package README.

### Fixed

- `AddInertiaLive().AddSignalR()` put its JSON metadata in front of SignalR's resolver chain, which turned
  off reflection for the app's other hubs: their methods failed to serialize app types. The reflection fallback is now kept when the
  app had not set a resolver (and reflection is enabled).
- `AddInertiaLive()` needed `AddInertia()` even in a process that only publishes.

## [1.8.0] - 2026-11-13

### Added

- .NET 11 support: every library package now ships `net10.0` and `net11.0` assemblies. The repository builds with the .NET 11 SDK
  and C# 15; the public API is unchanged.
- On `net11.0`, `Inertia.Net.EntityFrameworkCore` depends on EF Core 11 and `Inertia.Net.FastEndpoints` on FastEndpoints 9.
- `dotnet new inertia --tfm net11.0` creates a .NET 11 app; the default stays `net10.0` (LTS).
- C# 15 `union` props are written as the JSON of their active case, and the generated TypeScript types a union as the union of its
  case types (`User | Team`).
- On .NET 11, async validators (`AsyncValidationAttribute`, `IAsyncValidatableObject`) report through `WithInertiaValidation()` and
  `WithInertiaPrecognition()`.

### Fixed

- Inertia.Net 1.7.1 does not work on .NET 11: `WithInertiaValidation()` and `WithInertiaPrecognition()` failed with
  `TypeLoadException` (`Microsoft.Extensions.Validation.IValidatableInfo`) because .NET 11 reshaped that experimental API. The
  `net11.0` build uses the new API.
- On .NET 11, `UseInertiaAntiforgery()` answered a form post without a valid token with a 500 (`This form is being accessed with a
  failed antiforgery validation`) instead of `419` when the framework's automatic CSRF check had judged the request cross-site. It
  now replaces that verdict with its own token check, as `app.UseAntiforgery()` does.

### Changed

- Dependency floors: EF Core `10.0.15` on `net10.0` (was `10.0.14`).
- A `net10.0` app that calls `AddValidation()` cannot be rolled forward to the .NET 11 runtime (its generated validation code uses
  types .NET 11 removed); retarget it to `net11.0`. See ".NET 10 and .NET 11" in the README.

## [1.7.1] - 2026-11-10

### Added

- `dotnet run -- --inertia-types` writes the TypeScript declarations in any environment and stops the app, exiting with code 1 when
  they cannot be written, so CI can regenerate them and fail on a stale file. The templates add it as the `types` package script.
- `InertiaOptions.Share<T>(key, Func<HttpContext, T>)`: a factory share is typed by what it returns in the generated declarations
  (`user: UserDto` instead of `unknown`). Existing lambdas such as `o.Share("now", _ => DateTime.UtcNow)` now bind to it.
- Numeric enums in the generated declarations carry their member names in a doc comment (`/** Low = 0, High = 1 */`).

### Fixed

- Stale refreshes no longer stall behind one slow loader: the background queue runs 4 refreshes at a time, cancels each after
  30 seconds (a loader that ignores the token is abandoned), and logs dropped refreshes at most every 30 seconds with a count.
- Requests waiting on a cache fill that failed, was rescued or was cancelled now load or render at once, instead of taking the fill
  one after another.
- A cache fill or stale refresh that started before an `IInertiaCache` removal on the same app instance no longer stores its old
  value after the removal.
- SSR fails over to another server only when the connection could not be made. A response that ended early (for example a render
  that crashed its server) is no longer sent to a second server.
- `Precognition-Validate-Only` matching uses one lookup per path prefix of each error, so a long header no longer costs work per
  field and error pair.
- Keyset pages read the cursor key from the loaded rows without compiling the key selectors on every request.

### Changed

- The README now opens with a link to the documentation site; it stays the complete single-file reference for coding agents.
- The TypeScript docs show that `FlashData<T>()` types the whole `page.flash` object, with a `Toast` example.
- Without `InertiaDevToolsOptions.Authorize`, the DevTools read API in Development answers only requests from this machine (a
  loopback connection to a loopback host name); set `Authorize` to read from a container or another machine.

## [1.7.0] - 2026-11-08

### Added

- Named mounts: `services.AddInertia(name, configure)` and `app.UseInertia(name)` serve a second Inertia UI, such as a library
  dashboard under `app.Map("/dashboard", ...)`, with its own shared props, asset version check, state and previous-URL cookies
  (`.Inertia.State.{name}`, `.Inertia.Previous.{name}`), root view (a keyed `IInertiaRootView`), Vite manifest, SSR gateway and
  managed Node processes, and TypeScript output. `InertiaFeature.Mount` names the request's mount. Startup fails for an
  unregistered mount or mounts that share a cookie name. Existing registrations keep configuring the default mount.
- `AddInertiaErrorPages(name, configure)` registers a mount's error components; a mount without them leaves errors to the pipeline.
- `AddInertiaSsrForMount(mount)` health check, and an `inertia.mount` tag on page, SSR and circuit metrics of named mounts.

### Changed

- Error pages render only for mounts that registered them: `AddInertiaErrorPages()` covers the default mount as before.
- Releases publish to NuGet with trusted publishing (GitHub OIDC from the `release` environment) instead of a stored API key.

## [1.6.3] - 2026-11-04

### Fixed

- Cached props retain caching and live listeners beneath dot keys, including parallel renders.
- Stale prop and SSR refreshes run on a bounded background worker so completed responses release their HTTP connection promptly.
  Background prop loaders must use singleton dependencies or create their own service scope.
- Cache tags publish after successful entry storage; refresh claims are released on rejection and shutdown.
- Validation error keys honor generated JSON aliases and indexed paths. Missing Minimal API validation registration fails when
  the endpoint is constructed. SSR exceptions expose a safe category while retaining diagnostic detail in logs.
- Dictionary property names honor converters, and numeric DOM output handles escaped and segmented values without changing spelling.
- Parallel loader failures log their property path and cancel sibling work. SSR circuit windows use elapsed time.

### Changed

- FastEndpoints setup uses `ConfigureInertia()`, preserving the existing configurator before applying Inertia setup.
- `Fresh()` implies `Once()`, `WithGroup()` implies `Defer()`, repeated `MatchOn()` calls accumulate, and explicit root
  `Append()`/`Prepend()` conflicts throw. Prop instances belong to one request.
- SignalR bounds subscriptions, channel/event names and socket IDs; invalid options fail at startup. Proxy-origin mismatches
  and DevTools recording without a reader produce diagnostics.
- Package builds track public API inventories and enable recommended analyzers without distributing analyzer dependencies.

### Added

- Public Precognition header constants, request detection and endpoint metadata for partitioned rate limiting.
- XSRF testing helpers and validation-error assertions, including named bags and indexed field paths.
- `Ssr.ConnectTimeout` and the `inertia.cache.refresh.dropped` metric for the bounded refresh queue.
- A React login validation demo with separate bounded validation/submission budgets and browser regression coverage.

### Performance

- Built-in integer dictionary keys save 9,904 B per 1,000 entries; GUID keys save 408 B per 500 entries in the paired probes.
  Safe-integer DOM output removes 15,920 B per 500 values. Scroll metadata, converter-backed members and fill waiters allocate less.
- Ordinary render allocation is unchanged. Parallel failure-path reporting adds 8 B per planned loader. Cache-hit memoization
  was rejected because it could hide an earlier loader's invalidation. See the benchmark results for timing intervals and limits.

### Documentation

- Updated the README, package guides and documentation site to describe the current APIs, with a first-ten-minutes walkthrough,
  Precognition guide, rate-limit recipe and runnable testing examples. Removed obsolete version and migration pages.
- Documented npm, Bun, pnpm and Yarn as supported package-manager choices, with equivalent install, development and build commands.

## [1.6.2] - 2026-11-04

### Added

- `Inertia.Net.EntityFrameworkCore`: ordered numbered pagination and keyset cursor pagination for EF Core queries.

- Numbered and cursor pagination values, request binding, in-memory and delegate paginators, `Scroll` metadata integration, and safe Debug logging for malformed cursors.
- Pagination testing assertions and helpers to load the next or previous scroll page.

## [1.6.1] - 2026-11-04

### Added

- Production Inertia error pages through `AddInertiaErrorPages()` and `UseInertiaErrorPages()`, with per-status components,
  shared props, optional extra props and Development opt-in. Inertia requests receive JSON pages; HTML navigations use the root
  template and SSR. API responses, existing bodies, redirects, protocol 409s and antiforgery 419s keep their existing handling.
- Error pages in the React, Vue and Svelte samples and starter templates, plus non-success response status assertions in the testing helpers.
- Opt-in `State.RememberPreviousUrl`: successful page GETs remember their relative URL in a session cookie, so `Back()` and empty-response redirects work without a `Referer`. Read the validated value with `HttpContext.Inertia().PreviousUrl`; customize the cookie with `State.PreviousUrlCookieName`.
- An old-input recipe using explicitly sanitized flash data; Inertia forms already retain their input on validation redirects.

## [1.6.0] - 2026-11-03

### Added

- Live props: props that refresh themselves when the server broadcasts an event (Inertia client 3.11.0 or later).
  - `InertiaProp.Live(LiveEvent)`, `Live(LiveChannel, params string[] events)` and `Throttle(TimeSpan)`, plus the `Live(value|loader, LiveEvent)`
    factories. `LiveChannel` (`Public`, `Private`, `Presence`, `EncryptedPrivate`) and `LiveEvent` define an event once for both sides.
  - The `liveProps` page field, after `onceProps`. Deferred, optional, already-loaded once and rescued live props keep their listeners.
  - `InertiaRequest.SocketId` (`X-Socket-Id`, `InertiaHeaders.SocketId`) and `HttpContext.InertiaRequest()`, which parses the
    request's Inertia headers.
  - `services.AddInertiaLive()` with `IInertiaLive` (publish with or without values, `exceptSocketId`; a `JsonTypeInfo<T>` overload for
    Native AOT), `IInertiaLiveBroadcaster` and `LiveMessage` for transports, and `IInertiaLiveBuilder` for transport packages.
  - Testing: `InertiaPage.LiveProps`, `AssertableInertia.HasLive(path)` and `HasLive(path, channel, event)`. DevTools lists live
    listeners per prop.
- `Inertia.Net.Live.SignalR`: the SignalR transport for live props. `AddInertiaLive().AddSignalR(o => ...)` registers the
  broadcaster and channel authorization (`ILiveChannelAuthorizer`, `o.Authorize(...)`; public channels open, the others refused unless
  allowed); `MapInertiaLiveHub()` maps the hub with an origin check, closes connections whose authentication expires, and exempts the
  hub from `UseInertiaAntiforgery()`. Native AOT compatible.
- The client transport `ClientApp/lib/inertia-signalr.ts` in the `dotnet new inertia` templates (commented out in `app.tsx`/`app.ts`;
  the templates now depend on `@microsoft/signalr`, which loads only when the transport subscribes). The templates and samples use
  `@inertiajs/*` 3.11.
- The React sample's `/live` page (a public counter and a shared private unread count) with end-to-end tests, and live props over
  SignalR in the AOT smoke test.
- Merge, deep-merge and scroll props cannot be live: `Live()` on one, or merging a live prop, throws `InvalidOperationException`.

> Deviation from inertia-laravel: a rescued live prop keeps its `liveProps` entry on partial reloads too (Laravel drops it), so it stays
> subscribed and the next event fetches it again. See `docs/protocol.md`, deviation 13.

## [1.5.3] - 2026-10-26

### Fixed

- DevTools omits malformed JSON bodies, redacts sensitive query parameters in recorded URLs and URL headers, and avoids buffering
  bodies it will not capture. Unknown-length nonseekable request bodies are now omitted as streamed; application reads are unaffected.
- Cache tag invalidation is synchronized with entry publication and replacement, so concurrent mutations cannot lose tag tracking.
- Concurrent prop and SSR cache fills share successful results even when the cache store fails or rejects the entry. Failed and
  cancelled loaders still allow waiting requests to retry.
- Cached SSR renders preserve `Timeout.InfiniteTimeSpan`; SSR path exclusions match case-insensitively, like ASP.NET Core routes.
- Generated TypeScript respects member/type number handling and uses `unknown` with a warning for custom converter output.

### Performance

- In synthetic eight-request bursts, sharing successful fills during prop-cache write failures reduces managed allocation from
  32,696 to 22,072 bytes and latency from 122.97 to 14.03 ms; SSR cache rejection drops from 128,296 to 30,776 bytes and 123.29 to 13.95 ms.
  Both fixtures simulate 10 ms I/O. Ordinary rendering shows unchanged allocation and no measurable timing improvement.
- DevTools avoids spooling 1 MiB to disk for an ignored 1 MiB request body; managed allocation falls from 37,784 to 7,680 bytes.
  See `tests/Inertia.Net.Benchmarks/RESULTS.md` for the paired measurements and limitations.

## [1.5.2] - 2026-10-24

Less allocation on every render, and no parallel planning on pages without parallel props. No public API, wire format or stored-state
format changes; upgrading needs no code change.

### Changed

- Pages without `Parallel()` props no longer run the parallel planning walk once another page in the app has used `Parallel()`. Each
  component remembers whether its renders have parallel props. A component that was first rendered without them and later gets some
  resolves them in turn for that one render; every later render starts them early.

### Performance

- Rendering allocates 416 B less per page: a JSON page with 20 mixed props drops from 2,152 B to 1,736 B, and a partial reload from 984 B
  to 568 B. The props walker and its JSON writer are pooled, and neither the `sharedProps` list nor the page `url` is allocated any more.
- Pages with parallel props allocate less: 20 parallel loaders drop from 6,496 B to 3,992 B per render. The planner skips its semaphore
  when the concurrency limit cannot be reached and no longer keeps a dictionary.
- MVC: the root view reuses one metadata provider, and the `<inertia />` body reuses one UTF-8 decoder per thread (80 B to 24 B per
  render). The SSR bundle path, the Vite tag cache key and the page-duration metric tag are no longer allocated per request.
  See `tests/Inertia.Net.Benchmarks/RESULTS.md` (2026-10-24).

### Documentation

- The README links [Inertia.Net-Samples](https://github.com/adzamkomladev/Inertia.Net-Samples) and its three apps with live demos:
  Inkwell (React), TechLandier (Vue) and CarParker (Svelte).

## [1.5.0] - 2026-10-22

Cached props and the SSR response cache can now be invalidated, replaced, served stale while they refresh, and kept in a store of the
app's choice. Nothing changes for apps that do not use the new APIs: the default store keeps props in the app's `IMemoryCache` and
renders in a private cache bounded by `Ssr.Cache.MaxBytes`, as in 1.4.

### Added

- `IInertiaCache` (registered by `AddInertia()`): `RemovePropAsync(key)`, `RemoveByTagAsync(tag)`, `ClearPropsAsync()`,
  `ClearSsrAsync()` and `SetPropAsync(key, value, duration, staleFor?, tags?)`, which caches a value as if its loader had returned it.
- `InertiaProp.Cache(key, duration, staleFor?, tags?)`. `tags` remove a prop with `RemoveByTagAsync`. `staleFor`
  (stale-while-revalidate) keeps serving a value once `duration` has passed: the first request that reads it gets it at once and the
  loader runs after that response has been sent, while the request's scoped services are still alive. One refresh runs per key and
  app instance, and one that finds a fresh value stored since skips its loader; a failed refresh is logged and keeps the stale value.
- `Ssr.Cache.StaleFor` and `InertiaResult.WithSsrCache(duration, staleFor)`: the same for server-rendered HTML, which renders again after
  the response. A stale hit is recorded as `inertia.ssr.outcomes` with reason `stale`.
- `IInertiaCacheStore`, `InertiaCacheKey`, `InertiaCacheEntryKind`, `InertiaCacheEntryOptions` and `InertiaCacheTags`: register an
  `IInertiaCacheStore` singleton to keep props and renders elsewhere, such as a cache every app instance shares. While a page renders, a
  store that throws is logged (at most once every 30 seconds) and counts as a miss.

### Performance

- Renders that do not use the new features allocate exactly what they did in 1.4.0 (JSON 2,760 B, HTML 2,824 B for the 20-prop
  page), and a cached prop hit too (1,152 B); an SSR cache hit allocates 56 B less (1,256 B). A prop with tags costs its tag array, one
  with `staleFor` 16 B more. Render times are unchanged: in alternating BenchmarkDotNet rounds every render path stayed within the
  band a benchmark without Inertia.Net code moved (up to 7.9%). See `tests/Inertia.Net.Benchmarks/RESULTS.md`.

## [1.4.0] - 2026-10-20

Adds cached props, an SSR response cache, Vite chunk prefetching, CSP nonces, generated TypeScript declarations, the Inertia DevTools
protocol, `MapInertia`, `InertiaView` for MVC and `dotnet new` templates (`Inertia.Net.Templates`). One default changes: a redirect to
another origin, answered to an Inertia request, becomes a `409` with `X-Inertia-Location`; see
[current documentation](README.md). The Inertia v3 JSON protocol and the cookie, session and TempData formats are
unchanged. Update all packages together.

### Changed

- `InertiaOptions.ConvertExternalRedirects` (default `true`): a 301, 302, 303, 307 or 308 whose `Location` has another scheme, host or
  port, answered to an Inertia request that is not a prefetch, becomes `409` with `X-Inertia-Location`, so the client makes a full visit
  instead of an XHR the browser blocks. Same-origin and relative redirects are unchanged; `false` restores 1.3.

### Added

- `InertiaProp.Cache(key, duration)`: the resolved value is kept as JSON in the app's `IMemoryCache` and reused without running the
  loader. Works with optional, deferred, merged, once and scroll props; a parallel cached prop does not start its loader on a hit.
  `AddInertia()` now calls `AddMemoryCache()`.
- `Ssr.Cache.Duration`, `Ssr.Cache.MaxBytes` and `InertiaResult.WithSsrCache(duration)`: server-rendered HTML reused by the SHA-256 of
  the page JSON, in a bounded cache of its own. Hits are recorded as `inertia.ssr.outcomes` with reason `cache`.
- `ViteOptions.Prefetch` (`None`, `Waterfall`, `Aggressive`) and `PrefetchConcurrency`: the code-split chunks the entries can import
  later are prefetched at low priority after the page loads.
- `InertiaOptions.CspNonce`: a nonce on the page script, the Vite tags, the React refresh preamble, the prefetch script and the MVC tag
  helpers. `InertiaRootViewContext.CspNonce` gives it to custom root views.
- `InertiaAntiforgeryOptions.CookieRefresh` (`Always`, `Lazy`): with `Lazy`, a page load whose token still validates keeps it, so the
  response has no `Set-Cookie` and no antiforgery `no-store`.
- `InertiaOptions.TypeScript` (`OutputPath`, `Page<T>`, `SharedProps<T>`, `FlashData<T>`) and `InertiaPropTypeAttribute`: TypeScript
  declarations for typed pages, shared props, flash data and the `InertiaConfig` augmentation, written in Development from the JSON
  contracts.
- `services.AddInertiaDevTools()` and `app.MapInertiaDevTools()`: the Inertia DevTools protocol (discovery tag, correlation headers,
  per-tab entries with redaction, `GET /_inertia/devtools/entries[/{id}]`). Records in Development only by default.
- `InertiaOptions.Pages` (`Directory`, `Extensions`): in Development, rendering a component without a page file throws and names the
  closest component.
- `app.MapInertia(pattern, component, props)`, a GET and HEAD page endpoint; `this.InertiaView(props)` and
  `InertiaMvcOptions.ComponentResolver` in `Inertia.Net.Mvc`.
- `InertiaOptions.UrlResolver` for the page `url`.
- The `inertia.props.rescued` counter.
- `Inertia.Net.Templates`: `dotnet new inertia --framework react|vue|svelte`, a Minimal API app with a typed Todos page.
- Samples: response compression, immutable caching of `build/assets`, the pages check, DevTools; the React sample also prefetches,
  generates its TypeScript declarations and maps `/` with `MapInertia`.

### Performance

- A cached prop hit skips the loader and the serialization: a 500-row loader went from 123–170 µs and 25 KB to 5–6 µs and 1.1 KB
  per render (`--cache-probe`). An SSR cache hit skips the render call: 130–221 µs to 12–22 µs with an in-memory SSR server.
- A render allocates 8 bytes more (JSON) and 24 bytes more (HTML) for the new per-response settings, and each `InertiaProp` 8 bytes
  more for its cache settings. Render times are unchanged: in five alternating BenchmarkDotNet rounds on a 4-vCPU Linux VM every
  render path was within −1.7% to +0.9% (at most 0.12 µs) of 1.3.0, below the ±4% a benchmark without Inertia.Net code moved between
  rounds. A render skips the pages-check and DevTools lookups while those features are off.
  See `tests/Inertia.Net.Benchmarks/RESULTS.md`.

### Fixed

- The FastEndpoints antiforgery conformance tests ran concurrently with the other FastEndpoints apps, which share static configuration,
  and could fail intermittently.

## [1.3.0] - 2026-10-19

Reworks server-side rendering so that a slow, failing or overloaded SSR server cannot slow down or take down the app, adds several SSR
servers and a supervised Node process pool, metrics and traces, and opt-in parallel prop loading. The SSR options change shape, so
existing SSR configuration must be updated; see [current SSR documentation](README.md#server-side-rendering). The Inertia v3 JSON protocol and
the cookie, session and TempData formats are unchanged. Update all four packages together.

### Breaking changes

| Before | After |
|---|---|
| `o.Ssr.Enabled = true` | `o.Ssr.Mode = SsrMode.Preferred` (`UseNodeProcess()` still turns SSR on) |
| `o.Ssr.ThrowOnError = true` | `o.Ssr.Mode = SsrMode.Required`, or `Render(...).WithSsr(SsrMode.Required)` for one response |
| `o.Ssr.Url = "..."` | `o.Ssr.Urls.Add("...")`; with `UseNodeProcess()`, `n.BasePort` instead (`Urls` together with `UseNodeProcess()` fails validation) |
| `o.Ssr.MaxResponseBytes = null` (unlimited) | A positive limit is required (default 16 MiB) |
| `o.Ssr.Timeout = TimeSpan.Zero` | Must be positive or `Timeout.InfiniteTimeSpan`; it now also covers the wait for a render slot |
| Unlimited concurrent renders | 8 per server in flight, 32 queued for up to 250 ms, the rest fall back (`overloaded`); `Concurrency.MaxActive = 0` removes the limit |
| Every render tries the server | After 5 consecutive server failures a server is skipped for 10 s (`circuit-open`); `CircuitBreaker.Enabled = false` turns it off |
| Any page size is sent to the server | Pages over `Ssr.MaxPageBytes` (2 MiB) render on the client (`page-too-large`) |
| `AddInertiaSsr()` calls `GET {Url}/health` | Reports the gateway's circuit and readiness state without a call; `Degraded` when some servers are paused |
| `new InertiaSsrHealthCheck(...)` | Not public; register it with `AddInertiaSsr()` |
| A managed Node server that answers beyond loopback logs a warning | It is stopped and not restarted; `NodeProcess.AllowNetworkExposure = true` keeps the warning |
| A managed Node server that hangs keeps getting renders | It is killed and restarted after 3 failed liveness checks (every 5 s) |
| SSR options changed through `IOptionsMonitor` apply | Options are read once at startup |
| The SSR HTTP client follows redirects and uses the system proxy | It does neither; a 3xx is an `http` failure |
| `"auth" = Prop(...)` with `"auth.user"` next to it runs the `auth` loader while unpacking | The `auth` loader runs only when `auth` is part of the response |
| `Ssr.ExcludePaths` entries are not checked | Entries must start with `/` |

### Added

- `SsrMode` (`Disabled`, `Preferred`, `Required`) and `InertiaResult.WithSsr(mode)` / `WithoutSsr()`. A global `Disabled` is a kill switch;
  otherwise the response's mode wins over `ExcludePaths`. `InertiaRootViewContext.SsrMode` carries it to custom root views.
- Several SSR servers in `Ssr.Urls`: each render goes to the least busy server whose circuit is closed; a refused connection is retried
  once on another server.
- A circuit breaker per server (`Ssr.CircuitBreaker`): consecutive connection, timeout, HTTP and malformed-response failures open it; one
  render probes after `BreakDuration`. A page's own render error never opens it.
- Render slots per server (`Ssr.Concurrency.MaxActive`, `MaxQueued`, `QueueTimeout`), so renders fall back instead of piling up.
- `Ssr.MaxPageBytes`.
- `NodeProcess.Instances` and `BasePort`: the app runs a pool of Node SSR processes on consecutive loopback ports, each told its port in
  `INERTIA_SSR_PORT`. `LivenessInterval` and `LivenessFailureThreshold` kill and restart an instance that stops answering.
  `AllowNetworkExposure`.
- Metrics on the `Inertia.Net` meter (`inertia.page.*`, `inertia.ssr.*`) and `inertia.render` / `inertia.ssr` activities on the
  `Inertia.Net` activity source; `InertiaDiagnostics` holds both names.
- `InertiaSsr.HttpClientName` for configuring the SSR HTTP client (e.g. adding an auth header for a remote renderer).
- Startup validation of every SSR option, naming each invalid setting.
- A startup warning for plain-`http` SSR URLs that are not loopback.
- `InertiaProp.Parallel()` and `InertiaOptions.Props.MaxConcurrency` (default 4): independent async loaders start together, bounded per
  render. Props left out of the response never start; a failure cancels the others and fails the render with the first failure in prop order.

### Fixed

- After a managed Node process exited and its port was taken by another program, the supervisor kept waiting on the exited process
  instead of backing off and restarting once the port was free.
- A managed instance is checked for network exposure before it takes renders, not after.

### Security

- A managed Node SSR server that is reachable beyond loopback is stopped by default (it serves unauthenticated `/render` and `/shutdown`).
- The SSR HTTP client no longer follows redirects (a render POST, with the page props, is never replayed to another host) and no longer
  uses a proxy.
- SSR error text in logs is cut to 2 KB, credentials in SSR URLs are left out of logs and exceptions, and repeated skips are logged at most
  once per 30 seconds per reason.

### Performance

- A failing or overloaded SSR server costs a volatile read per render while its circuit is open, instead of a timeout per page.
- The SSR render keeps its head and body in one pooled array, returned after the root view is written.
- The page and SSR instruments record only while a listener is attached.


## [1.2.0] - 2026-10-18

Adds public API (`UseInertiaAntiforgery`, `InertiaAntiforgeryOptions`, `InertiaStateOptions.CookieSecurePolicy`), so the next release is a
minor version. Public signatures, the Inertia v3 JSON protocol and the cookie, session and TempData formats are unchanged. Update all four
packages together.

### Upgrade notes

- **Turn on CSRF protection.** Replace `UseInertiaAntiforgeryCookie()` (and `UseAntiforgery()`) with
  `services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken)` and `app.UseInertiaAntiforgery()` after `app.UseInertia()`.
  Every POST, PUT, PATCH and DELETE then needs the token: exempt webhooks and token-authenticated APIs with `.DisableAntiforgery()` or
  `ShouldValidate`. Rejected requests get `419`; return `Back().WithFlash(...)` from `OnRejected` to show a message instead.
- **Root views** (`RootView`, `WithRootView(...)`) that resolve outside the content root now throw. Razor view names are unaffected.
- **Relaxed app encoder.** With a custom encoder on the HTTP JSON options, declared property names are HTML-escaped (`<`, `>`, `&`, `/`, ...)
  in page JSON. The parsed JSON is identical; only byte-exact snapshots of such names change.
- **SSR bundle.** In production a present `Ssr.BundlePath` is not checked again, so deleting it at runtime no longer turns SSR off; set
  `Ssr.Enabled = false` or restart. A missing bundle, manifest or template is re-checked once per second.
- **SSR responses** with invalid UTF-8 or an unpaired `\uD800` escape are a `response` failure (fallback or throw) instead of being decoded
  with replacement characters.
- **Releases** run in a `release` GitHub environment: add required reviewers and store `NUGET_API_KEY` as an environment secret there.

### Added

- `app.UseInertiaAntiforgery(configure?)`: issues the `XSRF-TOKEN` cookie and validates every unsafe request (JSON and form bodies),
  answering `419` (or `OnRejected`, e.g. `Back().WithFlash(...)`). Endpoints opt out with `DisableAntiforgery()`, areas with `ShouldValidate`.
  It also satisfies form-binding endpoints, so `UseAntiforgery()` is not needed. The samples use it.
- `InertiaAntiforgeryOptions.SecurePolicy` and `InertiaStateOptions.CookieSecurePolicy` for TLS-terminating proxies that do not forward the scheme.
- Managed SSR logs a warning when the Node server also answers on a non-loopback address.
- README sections: "Deploying behind a proxy", the SSR trust model, payload size guidance, and CSRF in every quick start.
- Repository: Dependabot (NuGet, npm, Actions), CodeQL, SHA-pinned actions, a read-only CI token, a `release` environment
  for publishing, and NuGet audit of transitive packages at every severity.

### Fixed

- Typed dictionaries (`Dictionary<TKey, TValue>`) whose values hold `InertiaProp` members are walked instead of throwing
  `InertiaProp values can only be serialized by Inertia.Net`; keys follow System.Text.Json (key policy, non-string keys).
- With a custom app encoder such as `UnsafeRelaxedJsonEscaping`, a declared property name containing `</script>` could close the page
  `<script>` element in the initial HTML. Property names now use the HTML-safe encoder in that case.

### Security

- The `XSRF-TOKEN` cookie is essential, so a cookie-consent policy no longer withholds it.
- `Back()` upgrades an `http` Referer to `https` on HTTPS requests.
- Root views that resolve outside the content root are refused; the template, manifest and path caches are bounded.

### Performance

- SSR responses are parsed from a pooled buffer into UTF-8 head/body bytes written as-is: about half the allocation of 1.1 and faster.
- The MVC `<inertia />`, `<vite />` and `<vite-react-refresh />` tag helpers stream pre-encoded UTF-8 (a 1 MiB page: about 3 MiB to 80 B).
- The session and TempData state stores skip loading when the request has no session or TempData cookie.
- The SSR bundle check and render URL are cached; `Location()` reads one header; typed objects no longer allocate an enumerator;
  members that differ only by number handling share serializer options; the page buffer starts at the component's recent size.
- `@vite(...)` tags are resolved before the template is written, so a manifest error is a clean exception, not half a page.
- A Vite manifest, template or SSR bundle missing at startup is re-checked once per second in production instead of never.

## [1.1.0] - 2026-10-13

See [current documentation](README.md) for observable behavior changes. This minor release includes behavior corrections that may require application changes, despite retaining public APIs and redirect-state formats. Update all four packages together.

### Changed

- Array descendant partial reloads return complete arrays; descendant exclusions omit the whole array, with `Always` precedence. Omitted/rescued slots preserve their indices.
- Managed SSR requires a dedicated loopback endpoint, rejects occupied ports, gates rendering on owned-child readiness, and stops its owned process tree without URL-based shutdown. Disposal and restart share a lifecycle gate.
- SSR responses stream through a 16 MiB default byte limit (`Ssr.MaxResponseBytes`; `null` disables), including error responses. Oversized responses use failure type `response-too-large`.
- Validation collection keys use dotted indices and FastEndpoints uses its binding serializer naming policy.

### Fixed

- Manual typed serialization preserves registered polymorphism, discriminators, default omission, type/member number handling and callbacks, with reflection and source-generated metadata.
- DOM unsafe integers honor `$bigint` preservation in props, flash and restored redirect state.
- Buffered nonempty Inertia responses retain their status, including stream and pipe writes.
- Flash and history first created during share factories or prop resolution reach the rendered page; cancellation prevents subsequent loaders.
- The configured SSR timeout is authoritative, including infinite deadlines.

### Performance

- Removed duplicate HTTP response buffering in SSR and bounded UTF-8 encoding reservations for large HTML strings.
- Restored and pending state share effective dictionaries, preserving pending precedence without repeated merge copies.
- Large pages with dozens of shared props index shared keys instead of repeatedly scanning them; smaller pages retain the allocation-light scan.
- Added payload, SSR, state-codec and separate-process Kestrel benchmarks. MemoryPack is evaluated only in the benchmark project; production state remains JSON.

## [1.0.3] - 2026-10-06

### Fixed

- Managed Node SSR health checks and shutdown tolerate socket disconnections, including unwrapped socket errors on Linux.

## [1.0.2] - 2026-10-06

### Fixed

- Managed Node SSR shutdown is safe after disposal, and repeated disposal no longer throws.

## [1.0.1] - 2026-10-06

### Fixed

- Typed page props and nested objects now honor property-level JSON converters and number handling.
- JSON extension data is included in props, preserving literal keys, null values, and partial-reload filtering.
- Explicit property ignore rules, including `JsonIgnoreCondition.Never`, take precedence over global null omission.

## [1.0.0] - 2026-10-05

First release: a .NET 10 server adapter for the Inertia.js v3 protocol (v3 only, no v2 compatibility mode).

### Added

- `Inertia.Net.Mvc`: `AddInertiaMvc(o => o.UseTempDataStateStore())` keeps the redirect state in MVC TempData (cookie or session provider), also for Minimal API endpoints.
- `o.Ssr.UseNodeProcess()`: the app starts `node {bundle}`, logs its output under `Inertia.Net.Ssr`, waits for `/health`, restarts it on exit (1 s to 30 s backoff) and stops it on shutdown (`/shutdown`, then a process-tree kill). Not started while the Vite dev server runs. The React sample uses it.

#### Packages

- `Inertia.Net`: the core adapter and Minimal API support (Native AOT and trim compatible).
- `Inertia.Net.Mvc`: MVC integration (`ModelState` errors filter, Razor root view and tag helpers). Not AOT compatible.
- `Inertia.Net.FastEndpoints`: FastEndpoints integration (`Send` extensions, validation pre-processor, Precognition).
- `Inertia.Net.Testing`: fluent assertions and `HttpClient` helpers for Inertia responses.
- `buildTransitive` props that add `global using Inertia.Net;` and `global using static Inertia.Net.Inertia;` when `ImplicitUsings` is enabled (opt out with `InertiaNetImplicitUsings=false`).

#### Protocol

- Page object with `component`, `props`, `url`, `version`, plus `sharedProps`, `mergeProps`, `prependProps`, `deepMergeProps`, `matchPropsOn`, `deferredProps`, `rescuedProps`, `scrollProps`, `onceProps`, `preserveBigIntegers`, `clearHistory`, `encryptHistory`, `flash` and `preserveFragment`, in the inertia-laravel key order and omitted when empty.
- JSON responses (`X-Inertia: true`) and the v3 initial HTML payload, `<script data-page="app" type="application/json">`, escaped so it cannot break out of the script element.
- Asset versioning with a `409` + `X-Inertia-Location`, checked before the handler runs. The version comes from `VersionResolver`, `Version`, or a hash of the Vite manifest.
- `Vary: X-Inertia` on every response, 302 to 303 for PUT/PATCH/DELETE, fragment redirects (`409` + `X-Inertia-Redirect`, except prefetch), empty-200 redirect back.
- `Location(url)`, and `Back(fallback)` with a same-origin `Referer` rule.
- Partial reloads (`only`, `except`, dot paths, `Always` props), `Optional`, lazy loaders (sync, `Task`, `ValueTask`, with or without a `CancellationToken`), run sequentially and only when included.
- Deferred props with groups, merge (append, prepend, nested paths, `matchOn`, deep merge, reset), once props (custom key, `Until`, `Fresh`, `X-Inertia-Except-Once-Props`), infinite scroll (`Scroll`, `ScrollMetadata`, `IProvidesScrollMetadata`, merge intent) and rescued props.
- Shared props (static, per request through `Func<HttpContext, object?>`, and per request through `HttpContext.Inertia().Share`).
- Typed page props: a POCO is walked through its `JsonTypeInfo`, and `InertiaProp` members are resolved by the adapter.
- `PreserveBigIntegers` (`{"$bigint":"..."}`).
- Validation errors with error bags, `X-Inertia-Error-Bag` and `WithAllErrors`; flash data; history encryption (global and per request), `ClearHistory()`, `PreserveFragment()`.
- A state store that carries flash data, errors and history flags across redirects: an encrypted cookie by default (AOT safe, warns above 4 KB), `IInertiaStateStore` for custom stores, and an opt-in session store.

#### Backends

- Minimal API: `.WithInertiaValidation()` (redirect back with errors for Inertia requests; works with .NET 10 `AddValidation()` and with returned `ValidationProblem` results) and `.WithInertiaPrecognition()`.
- MVC: global `InertiaModelStateFilter` (`AddInertiaMvc()`), `[ApiController]` support, Razor root view (`UseRazorRootView`) and the `<inertia />`, `<inertia-head />`, `<vite />`, `<vite-react-refresh />` tag helpers.
- FastEndpoints: `Send.InertiaAsync/InertiaLocationAsync/InertiaBackAsync`, `c.UseInertia()` (validation failures redirect back with errors; Precognition), and returning results from `ExecuteAsync`.
- Precognition (live validation): `204` + `Precognition-Success`, or `422` with `{ message, errors }` limited to `Precognition-Validate-Only`.
- `app.UseInertiaAntiforgeryCookie()`: the `XSRF-TOKEN` cookie for the client's `X-XSRF-TOKEN` header.

#### Rendering, assets and SSR

- Default root template (`app.html`) with `@inertia`, `@inertiaHead`, `@vite(...)`, `@viteReactRefresh` and `@viewData("key")` tokens, parsed once at startup. `IInertiaRootView` for custom views. Per-result `WithRootView`, `WithViewData` and `WithStatusCode`.
- Vite integration: manifest parsing with CSS and `modulepreload` collection, dev-server tags from the hot file or `DevServerUrl`, React Fast Refresh preamble, `PathBase` support and a CDN `AssetBaseUrl`. `ViteAssets` is public.
- Server-side rendering: production Node server (`/render`), Vite dev server (`/__inertia_ssr`), `ExcludePaths`, `BundlePath`, fallback to client rendering on failure (or `InertiaSsrException` with `ThrowOnError`), and `AddInertiaSsr()` health check.

#### Quality

- Native AOT: the core and FastEndpoints packages are AOT compatible; an AOT smoke app is published and exercised in CI.
- Benchmarks: a 20-prop JSON render takes about 14 µs and allocates about 2.7 KB; the middleware allocates nothing.
- Tests: unit tests ported from inertia-laravel 3.x, a protocol conformance suite run against Minimal API, MVC and FastEndpoints hosts, and tests for the Testing package.
- Documentation: README with a full guide and package READMEs; protocol reference in `docs/protocol.md`.

### Changed from the inertia-laravel reference

See "Deliberate deviations from Laravel" in `docs/protocol.md`:

- The version `409` check runs before the handler.
- A deferred `Scroll` prop reports its merge path (`posts.data`) like a resolved one.
- `Back()` uses the `Referer` header with a fallback instead of a stored previous URL.
- Flash data, errors and history flags use a Data Protection encrypted cookie by default, not the session.
- Validation errors survive chained redirects like flash data.
- A typed object given directly as a prop keeps partial-reload filtering for its members.
- Lazy values at top-level dot keys stay lazy; any prop can be once, rescued, merged or deferred; list headers are trimmed.
- An SSR response with an empty body falls back to client rendering; the Vite hot file is only read in Development.
