# Inertia.Net.Ssr.QuickJs

Embedded server-side rendering for [Inertia.Net](https://inertia-dotnet.temtem.dev/): full page loads are
rendered inside the app's own process by [QuickJS](https://bellard.org/quickjs/), a small JavaScript engine made for embedding. There is
no Node.js or Bun server to install, start, supervise or call over HTTP, so you deploy one app. QuickJS interprets bytecode and has no JIT
compiler, so rendering is usually slower than on Node.js: pair it with the response cache. The
[Embedded SSR docs](https://inertia-dotnet.temtem.dev/docs/embedded-ssr) explain when to choose it and how it works.

For Inertia.Net 1.15.0 and Inertia.js 3.12.0:

```sh
dotnet add package Inertia.Net.Ssr.QuickJs --version 1.15.0
```

The native libraries include [QuickJS 2026-06-04](https://bellard.org/quickjs/) with the [upstream fix for out-of-memory stack traces](https://github.com/bellard/quickjs/commit/cd97c2b4a85a0cbd3bf3a56681c2d2c92f4bda68). Upgrade the native library alongside the managed package and restart existing processes. For a source build, install `patch` and rerun `bash eng/quickjs/build-native.sh linux-x64` with the appropriate runtime identifier. The build verifies the downloaded archive and the patched source.

The example sets four workers explicitly. The default is half the available processors, bounded to 1–8 workers. Check [worker sizing](https://inertia-dotnet.temtem.dev/docs/embedded-ssr#workers-and-failures), [page modes](https://inertia-dotnet.temtem.dev/docs/ssr-modes) and [render metrics](https://inertia-dotnet.temtem.dev/docs/ssr-diagnostics#observability) before tuning.

```csharp
builder.Services.AddInertia(o => o.Ssr.UseQuickJs(q =>
{
    q.BundlePath = "ssr/embedded.js"; // the default
    q.Workers = 4;                    // default: half the processor count, 1 to 8
}));
```

## The bundle

QuickJS runs a classic script, not an ES module, and has no Node.js or Web APIs. Build the SSR entry as an IIFE that sets
`globalThis.renderInertiaPage(json)` to a function returning (or resolving to) `{ head: string[], body: string }`. The engine reads the
HTML straight from that object; JSON text of the same object also works but costs an extra encode and decode:

```js
// ClientApp/embedded.tsx (React)
import './embedded-globals' // first
import { createInertiaApp } from '@inertiajs/react'
import { renderToString } from 'react-dom/server'

const pages = import.meta.glob('./pages/**/*.tsx', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.tsx`] })

globalThis.renderInertiaPage = async (json) => (await render)(JSON.parse(json), renderToString)
```

While it renders, `@inertiajs/core` builds link URLs with `URL` and `URLSearchParams` and checks props with `instanceof File`, `Blob`,
`FileList` and `FormData`. QuickJS has none of these, so the entry imports them first (`npm install -D core-js`):

```js
// ClientApp/embedded-globals.ts
import 'core-js/actual/url'
import 'core-js/actual/url-search-params'

// Only instanceof checks use these on the server, so empty classes are enough.
for (const name of ['FormData', 'Blob', 'File', 'FileList']) globalThis[name] ??= class {}
```

Code that runs only in the browser (`window`, `document`, `fetch`, timers) belongs in effects or `onMount`, as with any SSR.

```js
// vite.embedded.config.js: npx vite build -c vite.embedded.config.js
import { createRequire } from 'node:module'
import { dirname, join } from 'node:path'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// React's browser server entry also starts the streaming renderer (Web streams); the legacy string renderer needs neither.
const reactDom = dirname(createRequire(import.meta.url).resolve('react-dom/package.json'))

export default defineConfig({
  publicDir: false,
  plugins: [react()],
  resolve: { alias: { 'react-dom/server': join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js') } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    lib: { entry: 'ClientApp/embedded.tsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
    outDir: 'ssr',
    emptyOutDir: false,
  },
})
```

Vue (`createSSRApp` with `renderToString` from `vue/server-renderer`) and Svelte 5 (`render` from `svelte/server`) entries look the
same, with the same globals. [samples/MinimalApi.React.QuickJs](https://github.com/adzamkomladev/Inertia.Net/tree/main/samples/MinimalApi.React.QuickJs)
is a complete React app. `dotnet new inertia --ssr-engine quickjs` scaffolds the entry and the Vite config for React, Vue and Svelte.

The template builds the classic script with `vite build --mode embedded-ssr` through the main Vite config. The shared render helper revives tagged integers into `bigint` when the page opts into `PreserveBigIntegers`. The scaffold includes Web API shims and `npm run ssr:embedded` to run that same bundle in a Node sidecar. On Linux x64 with glibc 2.39 or later or Windows x64 or arm64, choose `--ssr-engine v8` to generate the same assets with V8 registered in .NET.

Enable `ReloadBundleOnChange` to use newly built bundles in Development. To debug the embedded renderer, stop the Vite dev server and rebuild with `npx vite build --mode embedded-ssr --watch`. Enable `LogJavaScriptConsole` for bounded JavaScript messages with component context. [Embedded SSR guide](https://inertia-dotnet.temtem.dev/docs/embedded-ssr)

## How it renders

- `Workers` threads, each with its own QuickJS runtime and context, created from bytecode compiled once at startup. Renders beyond
  them wait for a worker (the gateway's `Ssr.Concurrency` slots and `Ssr.Timeout` bound the wait).
- `Ssr.Timeout` interrupts a running script. A disconnect cancels a queued request but lets a running script finish within its deadline.
- A worker replaces its runtime after about `RecycleAfterRenders` renders (default 1,000, staggered by up to 25%), when the heap is above `MaxHeapBytes`
  (default 64 MiB), and after a render that was interrupted, ran out of memory (`MemoryLimitBytes`, default 256 MiB), left its
  promise pending, or failed with promise jobs still queued. The render's response does not wait for the new runtime.
  Each replacement has the same `StartupTimeout` as the initial load. While workers reload, the engine releases cancelled
  pages immediately and reports overload if all 64 internal dispatch slots fill.
- Everything the gateway does for an SSR server applies: `Ssr.Mode`, the render cache (with render-behind and prewarm),
  `Ssr.MaxResponseBytes`, the circuit breaker, metrics, the health check and `Ssr.OnRenderFailed`.
- While the Vite dev server runs, pages render through it, as without this package.
- If the bundle or the native library is missing, or the bundle does not load within `StartupTimeout` (default 10 seconds),
  startup logs it and pages render on the client (`Preferred`); with `SsrMode.Required` startup fails.

## Warm and size workers

Set `o.Ssr.WorkerWarmupPath = "/"` inside `AddInertia` to exercise each new QuickJS runtime with an anonymous page. This discards the HTML. To save rendered pages for visitors, configure [SSR cache prewarming](https://inertia-dotnet.temtem.dev/docs/ssr-cache) separately.

Fixed workers are the default. To try adaptive sizing instead of `q.Workers`, set `o.Ssr.ExperimentalAdaptivePool = new SsrAdaptivePoolOptions { MinWorkers = 1, MaxWorkers = 4 }`. The pool can add workers when requests queue and retire idle extras. A positive `o.Ssr.Concurrency.MaxActive` also caps growth. Budget for a separate runtime per worker.

## Platforms

The package carries the native library for `linux-x64`, `linux-arm64`, `linux-musl-x64`, `linux-musl-arm64`, `osx-arm64` and
`win-x64`. The glibc builds need glibc 2.28 or later. Native AOT is supported.

QuickJS is licensed under the MIT license; see `THIRD-PARTY-NOTICES.txt` in the package.

## Set up an existing app

The embedded bundle contains your framework’s server renderer and page components. The engine loads it to turn Inertia page JSON into HTML for the first visit. Keep the separate browser build for hydration and later Inertia visits. Build both assets from the same source, publish `ssr/embedded.js` with the app, and verify a full page load with Vite stopped. The [manual setup guide](https://inertia-dotnet.temtem.dev/docs/embedded-ssr#add-an-engine-to-an-existing-app) walks through the render entry, Vite configuration and publish steps.

## JIT and Native AOT benchmarks

Choose a page, worker count and .NET build. Compare caching, prewarming and render-behind side by side, including whether the first visitor gets rendered HTML. [Interactive SSR benchmarks](https://inertia-dotnet.temtem.dev/docs/ssr-benchmarks)
