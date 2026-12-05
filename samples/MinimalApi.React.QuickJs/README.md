# MinimalApi.React.QuickJs

Server-side rendering inside the .NET process with [`Inertia.Net.Ssr.QuickJs`](../../src/Inertia.Net.Ssr.QuickJs/README.md):
a Minimal API app with a React 19 client whose pages are rendered by QuickJS. No Node.js runs in production. The sample has two pages
(`/` and `/users`); the full sample contract lives in [MinimalApi.React](../MinimalApi.React/README.md).

- `Program.cs`: `o.Ssr.UseQuickJs(q => q.Workers = 2)`. That is the whole server side of SSR.
- `ClientApp/embedded.tsx`: the SSR entry QuickJS runs. It sets `globalThis.renderInertiaPage(json)`.
- `ClientApp/embedded-globals.ts`: the Web APIs that `@inertiajs/core` uses while rendering and QuickJS lacks: `URL` and
  `URLSearchParams` from `core-js`, and empty `File`, `Blob`, `FileList` and `FormData` classes for its `instanceof` checks.
- `vite.embedded.config.ts`: builds `ssr/embedded.js` as a classic script (IIFE), with `react-dom/server` pointing at React's legacy
  string renderer, which needs no Web streams.
- `ClientApp/ssr.tsx`: development only. While the Vite dev server runs, pages render through it, not through QuickJS.

## Run

The QuickJS native library comes with the NuGet package. From this repository's project reference, build it once for this machine
(Linux: gcc and curl; macOS: clang), for instance `bash eng/quickjs/build-native.sh linux-x64` from the repository root.

```bash
npm install
npm run build        # wwwroot/build (client) and ssr/embedded.js (QuickJS)
dotnet run           # http://localhost:5104
```

`curl -s http://localhost:5104/users | grep data-server-rendered` shows the server-rendered page. The startup log reports the
workers: `QuickJS SSR started 2 workers with .../ssr/embedded.js`.

For development with hot reload, run `npm run dev` in one terminal and `dotnet run` in another.

## Test

```bash
cd ../../tests/e2e
SAMPLE=react-quickjs npx playwright test specs/quickjs.spec.ts
```
