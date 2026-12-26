# @inertia-dotnet/client

Independently importable ESM helpers for Inertia.Net 1.15.0, React, Vue and Svelte. Use the same `@inertiajs/core` 3.12.x instance as your framework adapter. TypeScript declarations are included.

```sh
npm install @inertia-dotnet/client
# or
bun add @inertia-dotnet/client
```

For a local release candidate, run `bash eng/test-client.sh` from the repository root and install the resulting `artifacts/inertia-dotnet-client-1.15.0.tgz` by path. Templates contain local sources and can run independently of npm publication.

| Import from @inertia-dotnet/client | Use |
|---|---|
| /props | Call setupInertiaProps once before createInertiaApp when using held props |
| /sse | sse transport for the SSE endpoint |
| /signalr | signalr transport, with the optional @microsoft/signalr 11 peer installed |
| /live-reload | liveReload for refreshing scroll and merge props |
| /pwa | Install and update controls, public downloads, saved views, drafts, sync, badges, sharing and worker handlers |
| /push | createPush and pushPermission for enrollment, installPush for the worker and onInbox for refresh hints |
| /vite | hotFile and buildWorker for Vite 8, build time only |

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
