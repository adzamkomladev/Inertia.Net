# MinimalApi.React.QuickJs

This Minimal API sample uses React 19 and [`Inertia.Net.Ssr.QuickJs`](../../src/Inertia.Net.Ssr.QuickJs/README.md) for embedded SSR:
its pages are rendered inside the .NET app by QuickJS. No Node.js runs in production. The sample has two pages
(`/` and `/users`); the full sample contract lives in [MinimalApi.React](../MinimalApi.React/README.md).

- `Program.cs`: `o.Ssr.UseQuickJs(q => q.Workers = 2)`. That is the whole server side of SSR.
- `ClientApp/embedded.tsx` registers the React renderer with the shared scaffold runtime. The runtime revives integer markers when the
  page opts into `PreserveBigIntegers`. The `/users` page demonstrates rendering an identifier larger than JavaScript's safe integer range.
- The [shared globals](../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-globals.ts) provide URL parsing, base64,
  microtasks, and cloning supported values through `core-js`. File and form checks work with plain page props. Creating browser file or
  form objects requires an environment with those APIs.
- `vite.config.ts` builds the client normally and writes the classic `ssr/embedded.js` bundle in `embedded-ssr` mode.
- `ClientApp/ssr.tsx`: development only. While the Vite dev server runs, pages render through it, not through QuickJS.

## Run

The QuickJS native library comes with the NuGet package. From this repository's project reference, build it once for this machine
(Linux: gcc and curl; macOS: clang), for instance `bash eng/quickjs/build-native.sh linux-x64` from the repository root.

```bash
npm install
npm run build        # wwwroot/build (client) and ssr/embedded.js (QuickJS)
npm run test:ssr     # checks the same bundle in a minimal V8 context and in the Node sidecar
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
