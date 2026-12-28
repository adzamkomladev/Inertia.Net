# Samples and the shared sample contract

The samples reference the adapter projects in this checkout. This checkout targets **Inertia.Net 1.15.4**. Each sample requests its Inertia.js client at `^3.12.0`; the npm lockfiles select **3.12.0**.

| Sample | Backend | Client | Backend port | Vite dev port |
|---|---|---|---|---|
| `MinimalApi.React` | Minimal API | React 19 | 5101 | 5173 |
| `Mvc.Vue` | MVC controllers | Vue 3 | 5102 | 5174 |
| `FastEndpoints.Svelte` | FastEndpoints | Svelte 5 | 5103 | 5175 |
| `MinimalApi.React.QuickJs` | Minimal API, embedded SSR with QuickJS | React 19 | 5104 | 5176 |

## Field Notes

Build the shared client once before building any of the three main samples. Run these commands from the repository root, replacing MinimalApi.React with Mvc.Vue or FastEndpoints.Svelte as needed.

```sh
npm ci --prefix packages/client
npm run build --prefix packages/client
cd samples/MinimalApi.React
npm ci
npm run build
dotnet run -c Release
```

Follow **Field Notes** in the layout. Start an inspection online, save the public manual, then disconnect. Save a draft and queue the change. Reopen the home URL in the same profile and reconnect. Choose **Sync now** to retry. An eight-hour login cookie keeps each demo workspace independent and survives a browser restart. Use sample text only. **End session** removes the local workspace. The server keeps the session, notes, receipts, devices and jobs in a disposable inspections.db. Export drafts before upgrading from 1.15.0, sign in again and re-enroll any devices. The sample no longer reads its former devices.db.

Each demo login can bind ten devices, issue 120 sync PUTs and 30 subscription PUTs per clock minute, and create ten inbox events per rolling minute. The queue holds 100 jobs. Immediate alerts for the same registration can share an unclaimed job. Every event still lands in the inbox. Delayed alerts and retries remain separate. A worker claims one job every three seconds, reserves an attempt before dispatch and rechecks the registration. Each job expires after five minutes and gets at most five attempts. All workers using the same database share a ceiling of 1,000 reservations per UTC day. A stale binding or a crash can consume a reservation. The sample returns 429 when the event or delivery budget is exhausted. Set deployment-specific limits for sign-ins, tenants and storage before exposing this demo to other users.

On upgrade, rebuild the worker and reload old tabs. Each offline workspace migrates on first use. Check `artifacts/prefetch.json` in each sample after `npm run build` for the additional JavaScript and CSS bytes per lazy entry.

For a disposable device test, run `PWA_CONTACT=mailto:your-team@example.com bash eng/pwa-device.sh` from the repository root with a real contact. The script generates temporary keys and runs the React host on loopback. Follow the [HTTPS and device checklist](../docs/evidence/1.15.0/validation.md#test-on-devices). Choose **Send in 30 seconds**, wait for the queue confirmation and close the app to test a notification with no open window.

For a push demonstration with persistent keys, set Push__PublicKey, Push__PrivateKey and Push__Subject through your host's secret store. Use stable VAPID credentials, restart and enable alerts on a consenting device. Send a test alert to that demo login. The worker opens the live inbox. This single-worker example uses a SQLite job queue and shares the existing demo unread count. Replace the demo identity and global count with your own authorization, private live channel and persistent inbox before deployment.

Run `PWA_BROWSERS=1 SAMPLE=react npx playwright test` from tests/e2e with Chromium, Firefox and WebKit installed. Run `node push-worker.mjs` there to inject a local Chromium push into the built worker. Run `node pwa-receipts.mjs` after a Release build of the React host to check concurrent writes and server restarts in a temporary directory. A live provider and a device tap need separate checks.

## Shared contract

The first three samples implement the shared contract below. From [`tests/e2e`](../tests/e2e), run
`SAMPLE=react npx playwright test` for the React sample, or replace `react` with `vue` or `svelte`.
`MinimalApi.React.QuickJs` is not part of the contract: it has two pages and its own spec
(`SAMPLE=react-quickjs npx playwright test specs/quickjs.spec.ts`).

The QuickJS sample builds its browser assets and `ssr/embedded.js` with one Vite config. The Users page demonstrates BigInt revival above JavaScript's safe integer range. After building the sample, run `npm run test:ssr` to check the shared runtime and run the embedded bundle under Node.

To generate a separate V8 app on Linux x64 (glibc 2.39+) or Windows x64 or arm64, run these commands in an empty directory:

```sh
dotnet new install Inertia.Net.Templates@1.15.4
dotnet new inertia --ssr-engine v8 --framework react
```

The .NET project of a sample builds without Node (`dotnet build`); the frontend is built separately
inside the sample, writing `wwwroot/build` with a Vite manifest. npm, Bun, pnpm and Yarn are supported:

| Package manager | Install dependencies | Start Vite | Build assets |
|---|---|---|---|
| npm | `npm install` | `npm run dev` | `npm run build` |
| Bun | `bun install` | `bun run dev` | `bun run build` |
| pnpm | `pnpm install` | `pnpm run dev` | `pnpm run build` |
| Yarn | `yarn install` | `yarn run dev` | `yarn run build` |

Use the package manager and lockfile chosen for your app. Repository CI uses `npm ci` with the committed `package-lock.json`
for reproducible sample and Playwright installs; that verification command is not an application requirement.

## Pages

The layout (used by every page) shows:
- shared prop `appName` in `data-testid="app-name"`;
- nav links with `data-testid` `nav-home` (`/`), `nav-users` (`/users`), `nav-contacts` (`/contacts/create`), `nav-feed` (`/feed`),
  `nav-live` (`/live`) and `nav-login` (`/login`);
- a flash area `data-testid="flash"` that shows `page.flash.success` when present (empty otherwise).

| Route | Component | Contract |
|---|---|---|
| `GET /` | `Home` | `data-testid="home-title"`. |
| `GET /users` | `Users/Index` | `users`: a `Page<User>` of `{id, name}` with the items under `data`; each row `data-testid="user-row"` with a button `data-testid="delete-user-{id}"` that calls `router.delete('/users/{id}')`. `stats`: `Defer` (default group), the server sleeps about 300 ms; rendered with `<Deferred data="stats">`: `data-testid="stats-loading"` first, then `data-testid="stats"` containing `stats.total` (the number of users). `plans`: `Once` prop `{items: [...], resolvedCount}`; `data-testid="plans"` with `resolvedCount` in `data-testid="plans-count"`. The server increments a counter each time the loader really runs and sends it as `resolvedCount`, so the E2E can tell the prop was not re-resolved when the page is visited again. A button `data-testid="users-refresh"` calls `router.visit('/users')` (the client only sends `X-Inertia-Except-Once-Props` for once props held by the page it is currently on, so the test needs a Users to Users visit). |
| `DELETE /users/{id}` | n/a | Removes the user from an in-memory list and returns `Back()` with flash `success` = `User deleted`. Must reach the client as a **303**. |
| `GET /contacts/create` | `Contacts/Create` | Form 1 (`useForm`): inputs `data-testid="name"`, `data-testid="email"`, button `data-testid="submit"`, error slots `data-testid="error-name"`, `data-testid="error-email"` (empty element when no error). `POST /contacts` validates a record with `[Required] Name` and `[Required][EmailAddress] Email` using the framework's validation plus the adapter's validation glue; on failure it redirects back with errors, on success it redirects to `/` with flash `success` = `Contact created`. Form 2, error bag `newsletter`: input `data-testid="newsletter-email"`, button `data-testid="newsletter-submit"`, error slot `data-testid="error-newsletter-email"` showing `errors.newsletter.email`; `POST /newsletter` (`[Required][EmailAddress] Email`, sent with `X-Inertia-Error-Bag: newsletter`), success redirects to `/contacts/create` with flash `success` = `Subscribed`. Form 3 (`useHttp`): inputs `data-testid="http-name"`, `data-testid="http-email"`, button `data-testid="http-submit"`, error slots `data-testid="http-error-name"`, `data-testid="http-error-email"`; `POST /contacts/check` validates the same record and answers `422` `{ message, errors }` or `204`, after which `data-testid="http-ok"` shows (`specs/http.spec.ts`). |
| `GET /nope` (unmatched route) | `Error` | HTTP 404 on both first visits and Inertia navigation; `data-testid="error-status"` contains `404`, shared layout remains available, and `Return home` navigates to `/`. |
| `GET /feed` | `Feed/Index` | `posts`: a `Scroll` prop (wrapper key `data`), 10 items per page, 5 pages, page number in query `page`. Rendered with `<InfiniteScroll data="posts">`; every item `data-testid="post"`. Items must be tall enough (about 160 px) that 10 of them overflow a normal viewport. |

All samples enable `o.State.RememberPreviousUrl = true`. The shared `specs/back.spec.ts` test applies a `no-referrer` policy and verifies that invalid contact submissions return to the form with its input and errors intact.

All samples call `setupInertiaProps()` (`ClientApp/lib/inertia-props.ts`, the same file as in the templates) and set `o.FetchDeferredPropsEarly` and
`o.AnswerReloadsFromOldVersions`. `specs/props.spec.ts` checks them on `GET /__e2e/props` (`PropsRegression`): the live posts as a
`SendChangedRows()` prop in `data-testid="held-row"` rows, a `data-testid="reload-rows"` button and a deferred `data-testid="early-stats"`.

## Pagination

`/feed` and `/live` use `Scroll(() => ...)` for in-memory pagination. `/feed/cursor` uses `Scroll(ct => ...)` and passes the cancellation token to EF Core. A partial reload that requests only `counter` on `/live` skips the posts loader entirely. Compare the [Minimal API](MinimalApi.React/Program.cs), [MVC](Mvc.Vue/Controllers/PagesController.cs) and [FastEndpoints](FastEndpoints.Svelte/Endpoints/Pages.cs) feed handlers.

| Route | Component | Contract |
|---|---|---|
| `GET /feed/cursor` | `Feed/Cursor` | 50 posts ordered by descending `id`, 10 per cursor page. `<InfiniteScroll data="posts">` renders `data-testid="post"`. EF Core queries a seeded in-memory SQLite database with keyset predicates; the paginator supplies opaque cursors. |
| `GET /users?page=` | `Users/Index` | Classic `Page<User>`, five users per page. `data-testid="pager"` contains `page-{n}` buttons that call `router.get` with `only: ['users']` and `preserveState`. |

`specs/pagination.spec.ts` seeds twelve users using the E2E-only
`POST /__e2e/pagination/seed-users` hook after resetting; other specs keep the three standard users.

## Live props

Every sample also delivers [live props](../README.md#live-props) over SignalR (`Inertia.Net.Live.SignalR`): the hub is mapped at
`/inertia-live`, the client uses the transport file `ClientApp/lib/inertia-signalr.ts` (`createInertiaApp({ live: signalr() })`), and the
channel authorizer allows the demo user's private channel `users.1` (the sample has no sign-in). `specs/live.spec.ts` runs with
every sample. With `LIVE_TRANSPORT=sse` (server) and `VITE_LIVE_TRANSPORT=sse` (client build) the sample uses Server-Sent
Events instead (`Inertia.Net.Live.Sse`, `MapInertiaLiveSse()`, `ClientApp/lib/inertia-sse.ts`); CI runs `specs/live.spec.ts` against
both transports.

| Route | Component | Contract |
|---|---|---|
| shared | every page | `inbox`: shared live prop `{unread}` on `LiveChannel.Private("users.1")`, event `InboxChanged`. |
| `GET /live` | `Live/Index` | `counter`: live prop `{value}` on `LiveChannel.Public("counter")`, event `CounterChanged`, rendered in `data-testid="counter"`; `data-testid="counter-loading"` shows while `useProp('counter').loading`. `inbox.unread` in `data-testid="inbox"`. A checkbox `data-testid="hold-updates"` registers `router.on('live')` returning `false` for `counter`, and `data-testid="held"` counts the events it held back. `posts`: a `Scroll` prop of `{id, title}`, newest first (15 to start, page size 10), in `<InfiniteScroll data="posts">` rows `data-testid="live-post"`; the page calls `liveReload(live, liveEvents.PostCreated, { only: ['posts'], reset: ['posts'] })` (`ClientApp/lib/inertia-live-reload.ts`) to reload it when `PostCreated` arrives on `LiveChannel.Public("posts")`. A button `data-testid="add-post"` posts to `/live/posts`. |
| `POST /live/posts` | n/a | Adds a post and publishes `PostCreated`, leaving out the sender's socket (`X-Socket-Id`), then redirects back. |
| `POST /__e2e/live/increment` | n/a | Increments the counter and publishes `CounterChanged` without values (clients reload `counter`). |
| `POST /__e2e/live/increment-with-value` | n/a | Increments the counter and publishes `CounterChanged` with `{ counter: { value } }` (clients apply it without a request). |
| `POST /__e2e/live/posts?count=N` | n/a | Adds N posts (default 1), publishing `PostCreated` for each. |
| `POST /__e2e/live/inbox` | n/a | Increments `unread` and publishes `InboxChanged` on `users.1`. |

### Live props on several instances

With `LIVE_BACKPLANE=redis` (and `REDIS_URL`) or `LIVE_BACKPLANE=postgres` (and `POSTGRES_URL`) the sample adds the matching
backplane, so two instances share live events. Start two, publish on one and watch `/live` on the other:

```sh
docker run -d --rm -p 5432:5432 -e POSTGRES_PASSWORD=postgres postgres:18-alpine
export E2E=1 LIVE_BACKPLANE=postgres POSTGRES_URL="Host=localhost;Username=postgres;Password=postgres"
dotnet build samples/MinimalApi.React -c Release
dotnet run --project samples/MinimalApi.React -c Release --no-build --no-launch-profile --urls http://localhost:5100 &
dotnet run --project samples/MinimalApi.React -c Release --no-build --no-launch-profile --urls http://localhost:5200 &
curl -X POST http://localhost:5100/__e2e/live/increment-with-value   # with E2E=1; the counter on :5200/live goes up
```

`POST /__e2e/live/backplane-gap` (with `E2E=1`) cuts the backplane's subscription connection (Redis `CLIENT KILL TYPE pubsub`,
PostgreSQL `pg_terminate_backend` on the `LISTEN` connection), so every client reconnects and reloads. `specs/live-scale.spec.ts`
runs both instances in CI for every sample, for SSE with Redis, SSE with PostgreSQL and SignalR with PostgreSQL.

When the page sets `window.__e2e = true` before the app starts (the spec does, with `addInitScript`), the app exposes its hub
connection as `window.__inertiaLive`, so the spec can stop it and check that missed events are caught up on reconnect.

## Login validation

`GET /login` shows a dummy email/password form using Precognition on blur. Its POST endpoint has two bounded per-client
rate-limit buckets: 30 sliding-window validations per minute and five fixed-window submissions per minute. Both reject with
429; only validation responses carry `Precognition: true`. Accepted submissions update a demo counter without signing in.
`specs/precognition.spec.ts` covers field errors, validation beyond the strict submission limit and both rejection paths.
The E2E reset hook resets this counter and the rate-limit partitions too. The MVC sample maps `/login` as a Minimal API endpoint beside its controllers, because
`WithInertiaPrecognition()` builds on Minimal API validation.

In the [FastEndpoints login demo](FastEndpoints.Svelte/LoginDemo.cs), the POST endpoint carries `InertiaPrecognitionMetadata`. The validator uses `InertiaPrecognition.ShouldValidate` to skip password rules when the browser asks to validate only `email`, and vice versa. A normal submit runs both sets of rules.

## CSRF

Every sample registers `services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken)` and calls `app.UseInertiaAntiforgery()`
after `app.UseInertia()`. Page loads set the `XSRF-TOKEN` cookie, which the Inertia client sends back as `X-XSRF-TOKEN`; a `POST`, `PUT`,
`PATCH` or `DELETE` without a valid token gets **419**. The test hooks below are exempt (`DisableAntiforgery()`).

## Test hooks (only mapped when the environment variable `E2E=1`)

- `POST /__e2e/bump-version`: changes the asset version (the sample's `VersionResolver` reads a mutable singleton; it is `null`, meaning the hash of the Vite manifest, until bumped).
- `POST /__e2e/reset`: restores the three seed users (ids 1 to 3), resets the once-prop counter and clears the version override (and the
  live counter, unread count, live posts and login demo state). The spec calls it before every test.
- `GET /__e2e/boom`: throws an exception; the `Error` page renders with HTTP 500 and `data-testid="error-status"` containing `500`.
- The live publish hooks in [Live props](#live-props).

Seed users: `1 Ada Lovelace`, `2 Grace Hopper`, `3 Alan Turing`.

## Production and dev wiring (all samples)

- Vite: `base: '/build/'`, `build.outDir: 'wwwroot/build'`, `build.manifest: true`; the dev server writes `wwwroot/hot` (its origin) while it runs and deletes it on exit.
- Root template `app.html` with `@inertiaHead`, `@vite("<entry>")` (plus `@viteReactRefresh` for React) and `@inertia`.
- Backend started for E2E as `dotnet run --project samples/<X> -c Release --no-launch-profile --urls http://localhost:510N` (Production environment, so the hot file is ignored).

## Production and development extras (all samples)

- Error pages: `AddInertiaErrorPages()` and `UseInertiaErrorPages()` before `UseInertia()` render navigation errors in Production. Development keeps the diagnostic modal unless `E2E=1`.
- Response compression (`AddResponseCompression()`) and `Cache-Control: public, max-age=31536000, immutable` for `/build/assets`.
- Development only: the pages check (`o.Pages.Directory = "ClientApp/pages"`) and the Inertia DevTools recorder
  (`AddInertiaDevTools()`, `MapInertiaDevTools()`); install the browser extension to see the visits.
- `o.Vite.Prefetch = VitePrefetch.Waterfall`, `MapInertia("/", "Home")` (the MVC sample maps this one page outside its controllers,
  so `routes.home()` carries the component for the instant link), and TypeScript declarations in
  `ClientApp/types/inertia.d.ts` (shared props and flash data), rewritten when the app starts in Development and committed so the
  build type-checks without running the app.

## Managed Node SSR (shared contract)

Enabled with the environment variable `INERTIA_SSR=1`:
- the `build` script (run with any package manager above) also builds the SSR bundle (`ssr/ssr.js`);
- the backend starts and supervises its Node SSR child on `127.0.0.1:13714`, and falls back to client rendering while it is unavailable;
- set `INERTIA_SSR_PORT` to the same free port during both the frontend build and backend run to avoid collisions; managed mode rejects an occupied endpoint and does not shut down another server;
- the Vite configuration explicitly binds SSR to `127.0.0.1`; the backend stops a managed SSR server that also answers on another address. For intentional remote SSR, configure the listener host explicitly and use `o.Ssr.Urls` without `UseNodeProcess()` in .NET;
- the server-rendered HTML contains `data-server-rendered="true"`.

The React users page demonstrates typed QUERY filtering, a tagged prefetch and invalidation on a successful deletion. The other samples share the held-prop recovery tests. Run `SAMPLE=react npx playwright test specs/props.spec.ts` in `tests/e2e` after the client build.

## Recovery checks in 1.15.4

The React, Vue and Svelte feed pages show a direction-specific retry button when a cursor fetch fails. The shared Field Notes editor and worker request authorized snapshots after a write. The browser suite covers retries, lost receipts, legacy responses and invalid projections. Run `npx playwright test specs/pagination.spec.ts specs/pwa.spec.ts` from `tests/e2e` for each built sample.
