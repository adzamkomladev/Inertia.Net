# Inertia.Net.Templates

`dotnet new` templates for ASP.NET Core apps with [Inertia.Net](https://inertia-dotnet.temtem.dev/) 1.15.7 and [Inertia.js](https://inertiajs.com) 3.12.0. The starter references NuGet packages at `1.15.7` and requests `^3.12.0` for the chosen client adapter.

Add `--pwa=install` for install metadata or `--pwa offline` for a public fallback and service worker. The equals sign protects the install value from the SDK command parser. Add `--push` independently for cookie sign-in, a SQLite device store and an alerts screen. Configure Push settings before enrollment. The updated starter stores spending limits in the same persistent SQLite file as the device registry. Choose PostgreSQL or Redis for multiple machines. These opt-ins use Inertia.Net.Pwa and ship their client sources with the template. [Read the guide](https://inertia-dotnet.temtem.dev/docs/pwa).

```sh
dotnet new install Inertia.Net.Templates@1.15.7
dotnet new inertia -n MyApp                       # React (default)
cd MyApp
npm install
dotnet watch
```

To change the starter, choose one of these commands in place of the React creation step. Add `--tfm net11.0` for .NET 11.

```sh
dotnet new inertia -n MyApp --framework vue       # or svelte
dotnet new inertia -n MyApp --auth                # with cookie sign-in
dotnet new inertia -n MyApp --ssr                 # with server-side rendering
dotnet new inertia -n MyApp --ssr-engine quickjs  # embedded QuickJS
dotnet new inertia -n MyApp --ssr-engine v8       # embedded V8 on Linux x64 or Windows
dotnet new inertia -n MyApp --live sse            # the Todos list as a live prop (or --live signalr)
dotnet new inertia -n MyApp --aot                 # publish with Native AOT
```

Run these commands from the app directory to add pages to an existing starter.

```sh
dotnet new inertia-page --component Users/Index   # add a page record and its page file (--framework vue|svelte)
dotnet new inertia-crud --entity Product          # add list and create/edit pages for an entity (--framework vue|svelte)
```

The app is a Minimal API with a typed Todos page: validation that redirects back with errors, flash messages, a deferred prop,
generated TypeScript types for the pages and shared props, CSRF protection, compression, immutable caching of the Vite assets,
chunk prefetching and the Inertia DevTools in Development. Use your package manager to install dependencies and run the `build` script for production. In Development `dotnet watch` also starts
the `dev` script (`o.Vite.StartDevServer = true`) and stops it with the app. npm, Bun, pnpm and Yarn are supported. See the [starter README](https://github.com/adzamkomladev/Inertia.Net/blob/main/src/Inertia.Net.Templates/content/common/README.md) for commands.

On `/todos`, `Prop(todos.All)` loads the list for the initial visit. The deferred `stats` request skips that loader. With `--live`, `Live(todos.All, AppEvents.TodosChanged)` supplies the list instead. `InertiaPropType` on the page record tells the TypeScript generator what each loader returns.

The client is linted with [oxlint](https://oxc.rs) and formatted with oxfmt (`lint`, `format` and `format:check` scripts). The
React starter type-checks with TypeScript 7 (`tsc`). Svelte type-checks with TypeScript 7 through `svelte-check --tsgo`, which also
needs TypeScript 6 installed for its own use. Vue (`vue-tsc`) uses TypeScript 6. Outside
Development the app redirects to HTTPS and sends HSTS.

For [live props](https://inertia-dotnet.temtem.dev/docs/live-props) the app ships two client transports. For SignalR
(`ClientApp/lib/inertia-signalr.ts`), add `Inertia.Net.Live.SignalR`, call `AddInertiaLive().AddSignalR()` and `MapInertiaLiveHub()`,
and uncomment `live: signalr()` in `ClientApp/app`. For Server-Sent Events from one app instance (`ClientApp/lib/inertia-sse.ts`),
add `Inertia.Net.Live.Sse`, call `AddInertiaLive().AddSse()` and `MapInertiaLiveSse()`, and use `live: sse()` instead. `ClientApp/lib/inertia-live-reload.ts` reloads `Scroll` and `Merge` props, which cannot be live,
when an event arrives.

`ClientApp/lib/inertia-props.ts` is set up in `ClientApp/app`, so `.SkipUnchanged()`, `.SendChangedRows()` and `o.FetchDeferredPropsEarly`
([smaller, earlier reloads](https://inertia-dotnet.temtem.dev/docs/smaller-reloads)) work without more client code. The app also sets
`o.AnswerReloadsFromOldVersions`, so tabs opened before a deploy keep updating.

With `--auth` the app also has cookie sign-in: a `/login` page (demo@example.com / password, in Development only) whose form checks fields with
Precognition, a protected `/dashboard`, logout, the signed-in user shared as `auth.user`, and a sign-in rate limit that sends the
form back with a flash message. Inertia visits to a protected page are redirected to the login page (`UseInertiaRedirects()`).
Replace the in-memory `UserStore` with ASP.NET Core Identity or your user database.

`dotnet new inertia-page --component Users/Index` writes `UsersIndexPage.cs` (a page record with `Component => "Users/Index"`) and
`ClientApp/pages/Users/Index.tsx` (`.vue` or `.svelte` with `--framework`), typed with `InertiaPages['Users/Index']`. Run it in the
project directory after the first restore: the record's namespace is the project's root namespace. Then add
`[JsonSerializable(typeof(UsersIndexPage))]` to `AppJsonContext` in `Program.cs`, so the page renders and gets its type.

With `--ssr` the app renders first visits on the server. `ClientApp/ssr` is the SSR entry, the `build` script also writes
`ssr/ssr.js`, and outside Development the app starts and supervises that Node server (`o.Ssr.UseNodeProcess()`); in Development Vite
renders the pages. Identical pages share a render for a minute (`o.Ssr.Cache.Duration`). Publishing copies the bundle with
`package.json` and the lock file: install the production dependencies where the app runs.

Both `--ssr-engine quickjs` and `--ssr-engine v8` enable embedded SSR and work with `--aot`. QuickJS uses `o.Ssr.UseQuickJs()` from
`Inertia.Net.Ssr.QuickJs`. V8 uses `o.Ssr.UseV8()` from `Inertia.Net.Ssr.V8` and requires Linux x64 with glibc 2.39 or later, or Windows x64 or arm64.
The application runs the chosen engine in its own process in production. In Development, Vite handles SSR through `ClientApp/ssr`.

The `build` script runs `vite build --mode embedded-ssr` through the existing `vite.config.ts`. It writes `ssr/embedded.js` from
`ClientApp/embedded`. The shared embedded runtime reads the page JSON, revives opted-in BigInt props and exposes `renderInertiaPage`.
The same generated bundle can also run in a Node sidecar. Publishing includes the optional `ssr-embedded.mjs` adapter, which runs with
`npm run ssr:embedded` from the project directory or `node ssr-embedded.mjs` from the publish directory. Configure
`o.Ssr.UseNodeProcess(n => n.BundlePath = "ssr-embedded.mjs")` in place of the embedded engine registration to let the app supervise
the sidecar.

With `--live sse` or `--live signalr` the Todos list is a live prop: the endpoints that change it publish `TodosChanged` through an
endpoint filter (`AppEvents` in `Program.cs`), and every other open tab reloads it. The option adds `Inertia.Net.Live.Sse` or
`Inertia.Net.Live.SignalR`, maps its endpoint and enables the client transport in `ClientApp/app`.

With `--aot` the project sets `PublishAot`: `dotnet publish` writes a native executable (clang on Linux, the MSVC C++ tools on Windows).

`dotnet new inertia-crud --entity Product` writes `ProductEndpoints.cs` (the record, a validated `ProductInput`, the
`ProductsIndexPage` and `ProductsFormPage` records, an in-memory `ProductStore` and `app.MapProducts()` with named endpoints under
`/products`) and `ClientApp/pages/Products/Index` and `Form`. Pass `--plural Categories` when adding an `s` is wrong. Run it after the
first restore, then register the store, call `app.MapProducts()` and add the three types to `AppJsonContext`, as the comment at the
top of the file shows.

## Shared limits

Generated `--push` projects use the persistent SQLite device file for push and subscription budgets. Use a single shared PostgreSQL or Redis store when deploying across machines. Review [budget monitoring and deployment checks](https://inertia-dotnet.temtem.dev/docs/pwa#monitor-daily-usage) before increasing the defaults.
