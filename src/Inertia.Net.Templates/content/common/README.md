# InertiaStarter

An ASP.NET Core Minimal API app built on [Inertia.Net](https://inertia-dotnet.temtem.dev/) 1.15.7 with an Inertia.js client (`^3.12.0` in `package.json`).

## Run it

Use the SDK that matches the target framework in `InertiaStarter.csproj` and Node.js 22.12 or newer for the npm commands. To check the installed SDKs, run `dotnet --list-sdks`. The [first app guide](https://inertia-dotnet.temtem.dev/docs/first-10-minutes) walks through the Todos form and its validation rules.

Install dependencies with the package manager you use for your app. npm, Bun, pnpm and Yarn are supported:

| Package manager | Install dependencies | Start Vite | Build assets |
|---|---|---|---|
| npm | `npm install` | `npm run dev` | `npm run build` |
| Bun | `bun install` | `bun run dev` | `bun run build` |
| pnpm | `pnpm install` | `pnpm run dev` | `pnpm run build` |
| Yarn | `yarn install` | `yarn run dev` | `yarn run build` |

Install the dependencies once, then start the app. In Development it also starts Vite (the package's `dev` script, with the
package manager whose lock file is in the project) and stops it when the app stops:

```sh
dotnet watch       # http://localhost:5180
```

While Vite runs it writes `wwwroot/hot`, and the app serves the pages through it. To run Vite in a terminal of your own instead,
start it first (the app then leaves it alone) or remove `o.Vite.StartDevServer = true` from `Program.cs`. For production, run the build command from
your row to write `wwwroot/build`, then publish with `dotnet publish -c Release`.

Outside Development the app adds HSTS, redirects to HTTPS and sends `X-Content-Type-Options`, `X-Frame-Options` and `Referrer-Policy`
headers. Set `Security__CspMode=report` to try a report-only Content Security Policy with a fresh script nonce per HTML response.
Use `enforce` after testing script loads, redirects and forms. The policy restricts form submissions to the same origin. The default is `off`.
The older `Security__ReportOnlyCsp=true` still enables reporting. Remove it before setting the new mode.
Review violations in the browser console and adjust the policy before enforcing it. Set `Security__CspReportUrl` to an approved HTTPS collector without credentials, query or fragment. Cap report size and rate at the collector, discard URL queries and limit retention. HTML using this policy carries `no-store`.
Behind a reverse proxy that terminates TLS, uncomment the forwarded
headers block in `Program.cs` and list your proxy.

**The todo list is public demo data shared by every visitor**, including when sign-in is enabled. Set `Demo__ReadOnly=true` to disable changes on the server and in the UI. Before storing private data, scope reads and writes to the signed-in user and authorize access.

Open `/todos` and inspect the network requests. The first response includes the list. A partial reload fetches the deferred `stats` without running the list loader again. In `Program.cs`, `InertiaPropType` on `TodosPage` tells the TypeScript generator what each loader returns.

To add a page, run `dotnet new inertia-page --component Users/Index` here (add `--framework vue` or `--framework svelte` for those
clients). It writes the page record `UsersIndexPage.cs` and `ClientApp/pages/Users/Index`, typed from the record. Then add
`[JsonSerializable(typeof(UsersIndexPage))]` to `AppJsonContext` at the end of `Program.cs`.

The build script type-checks before it bundles. Three more scripts check the client: `lint` runs [oxlint](https://oxc.rs),
`format` runs oxfmt (its settings are in `.oxfmtrc.json`) and `format:check` only reports.

<!--#if (withAuth) -->
## Sign-in

The demo ID belongs to one Development account. Use a unique, stable user ID in your application and authorize each resource. The page group sharing the user identity uses `WithInertiaSensitive()` to force encrypted history and bypass caching and diagnostics. Apply it to additional routes with private props. Revoke server access before disconnecting live users. The logout handler signs out and clears the Inertia history key. See the [security guides](https://inertia-dotnet.temtem.dev/docs/authentication).

In Development you can sign in with `demo@example.com` and the password `password`. In any other environment (Production,
Staging) the demo account is switched off and the login page hides the hint: replace `UserStore` in `Program.cs` with ASP.NET Core
Identity or your user database before you publish.

<!--#endif -->
<!--#if (nodeSsr) -->
## Server-side rendering

The first visit to a page is rendered on the server. In Development, Vite renders it while `dotnet watch` runs. The `build`
script also writes `ssr/ssr.js`, a Node server. In other environments the app starts it with restricted environment inheritance (`o.Ssr.UseNodeProcess(n => n.InheritEnvironment = false)`), restarts it
if it exits and stops it with the app, so Node.js and the production `node_modules` must be installed where the app runs. A failed
render falls back to the client. Set `Ssr__NodeExecutable` to the absolute path of Node in production to enable strict validation. Set `Security__RequireProductionSsr=true` to refuse startup if any enabled mount lacks production settings. To run the server
yourself, start the `ssr` script and replace `o.Ssr.UseNodeProcess()` with `o.Ssr.Mode = SsrMode.Preferred`.

<!--#elseif (embeddedSsr) -->
## Server-side rendering

<!--#if (quickJsSsr) -->
QuickJS renders the first visit to a page inside the app's process. The engine is configured by `o.Ssr.UseQuickJs()`.
<!--#else -->
V8 renders the first visit to a page inside the app's process. The engine is configured by `o.Ssr.UseV8()`. The native package
runs on Linux x64 with glibc 2.39 or later and on Windows x64 and arm64.
<!--#endif -->

The `build` script uses the `embedded-ssr` mode in `vite.config.ts` to write `ssr/embedded.js` from `ClientApp/embedded`.
Publishing copies the bundle. `ClientApp/embedded-runtime.ts` supplies the shared renderer entry point and revives BigInt props
when the page opts in.

In Development, Vite renders through `ClientApp/ssr` while `dotnet watch` runs. A failed render falls back to the client.

To debug the embedded engine directly, stop Vite's dev server and turn off `o.Vite.StartDevServer`. Build the initial bundle
with `npx vite build --mode embedded-ssr`, then run the same command with `--watch` in a separate terminal. Set
`engine.ReloadBundleOnChange = true` in the embedded engine's options callback. Development reloads keep the last working bundle
if a rebuild fails. Set `engine.LogJavaScriptConsole = true` to capture bounded JavaScript logs with the component name.

To try the same bundle in Node.js, replace the embedded engine registration with
`o.Ssr.UseNodeProcess(n => n.BundlePath = "ssr-embedded.mjs")`. The app will start the published adapter, which loads the existing
`ssr/embedded.js`. Run `npm run ssr:embedded` to start the adapter manually from the project directory.

<!--#endif -->
<!--#if (liveProps) -->
## Live props

<!--#if (live == "sse") -->
Open streams are limited to `Live__MaxStreams` (512 per app instance) and `Live__MaxStreamsPerClient` (16 per signed-in user or anonymous address). Configure trusted proxy forwarding before relying on client addresses. Tune for shared networks and several tabs. The limit rejects excess streams with HTTP 429. Limit reconnect attempts at your proxy as well.
<!--#endif -->

<!--#if (live == "signalr") -->
The hub admits `Live__MaxConnections` (512) logical connections per instance and `Live__MaxConnectionsPerClient` (16) per user ID or anonymous address. Configure trusted proxy forwarding and limit reconnect rates. Excess connections are aborted.
<!--#endif -->

Tune `Live__MaxQueuedEvents` (256) and `Live__MaxQueuedBytes` (4194304) per connection. Allow room for your largest event. Overflows close the connection.
<!--#if (live == "sse") -->
The per-instance `Live__ReplayBufferBytes` (4194304) is separate. Set it to zero to disable replay.
<!--#endif -->

The Todos list is a live prop. Open `/todos` in two tabs and add a todo in one: the endpoints that change the list publish
`TodosChanged` (`AppEvents` in `Program.cs`), and the other tabs reload `todos`. Publish from a background job with `IInertiaLive`
the same way. To run several app instances, add a backplane (`AddRedisBackplane` or `AddPostgresBackplane`), so a publish on one
instance reaches the tabs connected to the others.

<!--#endif -->
<!--#if (aot) -->
## Native AOT

`dotnet publish -c Release` writes a native executable that starts fast and needs no .NET runtime. It needs clang on Linux or the
MSVC C++ tools on Windows. Every type the app serializes needs source-generated metadata: add it to `AppJsonContext` at the end of
`Program.cs`. The build reports code that Native AOT cannot run as warnings.

<!--#endif -->
## Where things are

| Path | What |
|---|---|
| `Program.cs` | Routes, props, validation and the Inertia.Net setup |
| `app.html` | The HTML shell of the first visit (`@vite`, `@inertiaHead`, `@inertia`) |
| `ClientApp/pages` | One component per page: `Render("Todos/Index")` renders `ClientApp/pages/Todos/Index` |
| `ClientApp/lib/inertia-signalr.ts` | The client transport for live props over SignalR (off until you enable it) |
| `ClientApp/lib/inertia-live-reload.ts` | `liveReload(live, event, { only, reset })`: reloads `Scroll`/`Merge` props, which cannot be live, when an event arrives |
| `ClientApp/lib/inertia-props.ts` | The client side of `SkipUnchanged()`, `SendChangedRows()` and `o.FetchDeferredPropsEarly`: smaller reloads and earlier deferred props |
| `ClientApp/types/inertia.d.ts` | Types for the pages, shared props and flash data, rewritten from the C# types when the app starts in Development |

The template disables reflection-based JSON serialization. Use named DTOs and register their source-generated JSON metadata; anonymous values require reflection-enabled serialization.

## Next steps

- Add a page: a component under `ClientApp/pages`, a route that calls `Render`, and `o.TypeScript.Page<TProps>(...)` for its types.
- Install the Inertia DevTools browser extension: the app records requests for it in Development.
<!--#if (!liveProps) -->
- Live props (props that refresh when the server broadcasts an event): add the `Inertia.Net.Live.SignalR` package, call
  `builder.Services.AddInertiaLive().AddSignalR()` and `app.MapInertiaLiveHub()`, add `@microsoft/signalr` with your package manager, then uncomment `live: signalr()` in `ClientApp/app`.
  For a `Scroll(...)` or `Merge(...)` feed, register its event with `o.TypeScript.LiveEvents(...)` and call
  `liveReload(live, liveEvents.PostCreated, { only: ['posts'], reset: ['posts'] })` from the page (`liveEvents` is in `routes.ts`).
<!--#endif -->
- Server-side rendering, once props, infinite scroll and the rest are in the Inertia.Net README.

<!--#if (withPwa) -->
## Installation and offline behavior

Replace the icons in wwwroot/icons and set your app name and theme in Program.cs. Inspect /manifest.webmanifest on HTTPS or localhost.
<!--#if (withWorker) -->
The worker build writes wwwroot/sw.js separately from the Vite manifest. Run npm run build before publishing. For package managers that skip lifecycle scripts, run node worker.mjs after the client build. Keep the worker URL stable and revalidate it on update.
<!--#endif -->
<!--#if (pwa == "offline") -->
Open the app online first. Disconnect and reload the home or Todos URL to see the public fallback. No personal data is saved by this starter. Follow the [offline guide](https://inertia-dotnet.temtem.dev/docs/pwa) for editable snapshots and safe retries.
<!--#endif -->
<!--#if (push) -->
Pin `Push__ExpectedLimitPolicy` to the approved `IPwaBudgetMonitor.PolicyId` and verify all workers share the same database. Set Push__Subject, Push__PublicKey and Push__PrivateKey in the host environment or secret store. Keep private keys out of the browser and SSR process. Sign in, open /pwa/alerts.html and choose Enable alerts. Preserve devices.db and the Data Protection key ring. Each login lasts up to eight hours and allows ten devices. Sign-out retires that login. Expired bindings are rejected and cleaned up on the next login. The built-in sender and endpoints share spending limits through devices.db. Workers on the same host must use the same persistent file. For multiple machines, replace AddInertiaPwaSqliteLimits with the [PostgreSQL or Redis registration](https://inertia-dotnet.temtem.dev/docs/pwa#share-limits-across-workers) in every process and use a shared device registry. Add an authorized background job and enforce account and queue limits in the host.
<!--#endif -->
<!--#endif -->
