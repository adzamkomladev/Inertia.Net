# @inertia-dotnet/client

Independently importable ESM helpers for Inertia.Net 1.15.7, React, Vue and Svelte. Use the same `@inertiajs/core` 3.12.x instance as your framework adapter. TypeScript declarations are included.

```sh
npm install @inertia-dotnet/client
# or
bun add @inertia-dotnet/client
```

For a local release candidate, run `bash eng/test-client.sh` from the repository root and install the resulting `artifacts/inertia-dotnet-client-1.15.7.tgz` by path. Templates contain local sources and can run independently of npm publication.

`liveReload` accepts `maxWait` in milliseconds to bound a continuous burst and `reloadOnReconnect: true` to refresh a feed after an unreplayed gap. Use `reset` for merge and scroll props and dispose the helper on unmount. If copying sources, update the helper and both transports together.

`openWorkspace({ base, partition, view, writable: true, respectPartitionRetryAfter: true })` honors the built-in sync 429 across views of the same login. Enable it in the page and the worker. Automatic flushes check the partition deadline alongside the queue index, so a paused queue can skip reading indexed command snapshots. Receipt refreshes still run. Rebuild the worker with a new revision. Existing queues remain readable.

| Import from @inertia-dotnet/client | Use |
|---|---|
| /props | Call setupInertiaProps once before createInertiaApp when using held props |
| /sse | sse transport for the SSE endpoint |
| /signalr | signalr transport, with the optional @microsoft/signalr 11 peer installed |
| /live-reload | liveReload for refreshing scroll and merge props |
| /pwa | Install and update controls, public downloads, saved views, drafts, sync, badges, sharing and worker handlers |
| /push | createPush and pushPermission for enrollment, installPush for the worker and onInbox for refresh hints |
| /vite | hotFile, buildWorker and prefetchReport for Vite 8, build time only |

```ts
import { setupInertiaProps } from '@inertia-dotnet/client/props'
import { sse } from '@inertia-dotnet/client/sse'

setupInertiaProps()
const live = sse() // pass live to createInertiaApp
```

Replace the corresponding copied helpers one import at a time. Never start both copies. Keep local customizations, especially channel authorization options and the early-fetch setting. Import worker handlers only from your worker entry. Start registration and storage from browser code after hydration.

```ts
import { registerPwa, offline, sync } from '@inertia-dotnet/client/pwa'

const { registration, base } = await registerPwa({ base: '/field/' })
const { partition } = await offline.session(base)
const work = await offline.openWorkspace({ base, registration, partition, view: 'inspections', writable: true })
const record = await work.get('gate') ?? await work.refresh('gate')
const stop = sync.watch(work, renderSavedWork, showError)
// Each edit takes the latest displayed record so another tab cannot silently overwrite it.
await work.enqueue(record, { text: 'Gate secured' })
await sync.flush(work)
// On disposal
stop()
work.close()
```

Supply your own UI callbacks. Handle failed promises, stale revisions and missing storage. Public worker assets are explicit. The library never stores the current Inertia page or automatically replays forms. See [the full guide](https://inertia-dotnet.temtem.dev/docs/pwa) for worker setup, the server contract, logout, browser limitations and Web Push.

## Upgrade saved work and push

Set `maxSnapshotBytes` to bound the UTF-8 size of the serialized projection and `maxDraftBytes` to lower the default 32,768-byte draft command limit. Configure the page and worker consistently. The existing snapshot limit of 65,536 JavaScript string units still applies. These checks run after parsing a response. Rejected edits preserve the previous record. Expiry hides old snapshots and preserves drafts. Before logout, offer export or explicit discard, retire the login on the server and call `purge()` on every workspace for that partition. Notify other tabs to clear their views.

Install matching server and client versions. On first open, each workspace moves its records to separate keys in one IndexedDB transaction. Older tabs must reload. Export important drafts before updating, and keep the new reader available if you roll back the server. A conditional refresh keeps the draft and its original write precondition.

Overlapping `reconcile()` calls for the same login, installation and VAPID key share one check. Unchanged credentials need one GET. A changed subscription needs an atomic refresh store. Handle `rotate` by offering explicit re-enrollment. Keep notification permission prompts behind a user gesture.

## Measure prefetch cost

Run this in a Node build script after Vite emits its manifest.

```js
import { prefetchReport } from '@inertia-dotnet/client/vite'

const pages = prefetchReport({
  outDir: 'wwwroot/build',
  loaded: ['ClientApp/app.tsx', 'ClientApp/pages/Home.tsx'],
  maxBytes: 32 * 1024,
})
console.table(pages)
```

Each row reports one reachable dynamic entry, its additional files and uncompressed bytes. Static imports and CSS count once per row. Files already loaded by the current page are excluded. By default the report assumes all manifest entry points are loaded. Supply the actual starting keys for multi-entry apps. Review the results before setting `PrefetchEntriesForPage`. Sizes are per candidate and shared dependencies can overlap.

## Offline sync and live feeds

Set `returnSnapshot: true` in `openWorkspace` on the page and worker. With `ReturnSyncSnapshot` enabled on the server, a matching receipt can include the authorized view and avoid a GET. A legacy server returns 204 and the client still refreshes. Keep `respectPartitionRetryAfter: true` for the built-in write limiter. Rebuild both clients and change the worker revision together.

For occasional bursts, `liveReload(live, event, { only: ['posts'], reset: ['posts'], debounce: 250, jitter: 500, maxWait: 2000 })` assigns each subscription a delay of 250–749 ms. The two-second deadline still caps a continuous burst. The default jitter is zero.
