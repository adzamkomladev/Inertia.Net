# InertiaStarter

An ASP.NET Core Minimal API app with an Inertia.js v3 client, built on [Inertia.Net](https://github.com/adzamkomladev/Inertia.Net).

## Run it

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

To add a page, run `dotnet new inertia-page --component Users/Index` here (add `--framework vue` or `--framework svelte` for those
clients). It writes the page record `UsersIndexPage.cs` and `ClientApp/pages/Users/Index`, typed from the record. Then add
`[JsonSerializable(typeof(UsersIndexPage))]` to `AppJsonContext` at the end of `Program.cs`.

The build script type-checks before it bundles. Three more scripts check the client: `lint` runs [oxlint](https://oxc.rs),
`format` runs oxfmt (its settings are in `.oxfmtrc.json`) and `format:check` only reports.

<!--#if (auth) -->
## Sign-in

In Development you can sign in with `demo@example.com` and the password `password`. In any other environment (Production,
Staging) the demo account is switched off and the login page hides the hint: replace `UserStore` in `Program.cs` with ASP.NET Core
Identity or your user database before you publish.

<!--#endif -->
<!--#if (nodeSsr) -->
## Server-side rendering

The first visit to a page is rendered on the server. In Development, Vite renders it while `dotnet watch` runs. The `build`
script also writes `ssr/ssr.js`, a Node server. In other environments the app starts it (`o.Ssr.UseNodeProcess()`), restarts it
if it exits and stops it with the app, so Node.js and the production `node_modules` must be installed where the app runs. A failed
render falls back to the client, and identical pages share a render for a minute (`o.Ssr.Cache.Duration`). To run the server
yourself, start the `ssr` script and replace `o.Ssr.UseNodeProcess()` with `o.Ssr.Mode = SsrMode.Preferred`.

<!--#elseif (quickJsSsr) -->
## Server-side rendering

The first visit to a page is rendered on the server, inside the app's process, by QuickJS (`o.Ssr.UseQuickJs()`, from the
`Inertia.Net.Ssr.QuickJs` package): no Node.js is needed where the app runs. The `build` script also writes `ssr/embedded.js`
(`vite.embedded.config.ts`, entry `ClientApp/embedded`), a classic script that sets `globalThis.renderInertiaPage`, and publishing
copies it. QuickJS has no Web APIs: `ClientApp/embedded-globals.ts` adds the ones `@inertiajs/core` uses while rendering. In
Development, Vite renders the pages while `dotnet watch` runs (`ClientApp/ssr`). A failed render falls back to the client, and
identical pages share a render for a minute (`o.Ssr.Cache.Duration`).

<!--#endif -->
<!--#if (liveProps) -->
## Live props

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
