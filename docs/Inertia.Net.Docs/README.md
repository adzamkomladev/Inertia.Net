# [Inertia.Net documentation](https://inertia-dotnet.temtem.dev/)

The documentation site is an Inertia.Net app: an ASP.NET Core Minimal API renders `Home`, `Docs/Show` and `NotFound`; the client is React 19 with the Inertia v3 client, Tailwind CSS and MDX content. Bun 1.4+ installs packages and builds the client and SSR bundles. Pages are server-rendered inside the ASP.NET Core process with QuickJS (`Inertia.Net.Ssr.QuickJs`), so the production container needs neither Bun nor Node.

## Run it

This checkout targets Inertia.Net and Inertia.Net.Ssr.QuickJs **1.15.6** with Inertia.js **3.12.0**. Local builds use project references by default. To check the published packages after building the client, run `dotnet run -c Release -p:InertiaDocsPackage=true`.

```sh
bun install
bun run dev          # terminal 1: Vite on http://localhost:5170
dotnet run           # terminal 2: ASP.NET Core on http://localhost:5100
```

Open http://localhost:5100. In Development the app writes `wwwroot/hot` from Vite and renders the dev-server tags.

Without the Vite dev server, build both bundles first:

```sh
bun run build
dotnet run -c Release
```

`bun run build` type-checks first (`bun run typecheck`); `bun run bundle` builds without the check. The production build writes `wwwroot/build` with a Vite manifest and `ssr/embedded.js`, the bundle QuickJS runs. `app.html`, `content/docs`, the built assets and the SSR bundle are copied to the output on publish.

For a production navigation check, install the browser dependencies in `tests/e2e`, start the built site on port 5186 and run `node tests/e2e/docs.mjs` from the repository root. Set `DOCS_URL` for a different address. The check covers server-rendered anchors, hydration, section downloads and back navigation in Chromium, Firefox and WebKit.

## Content

Pages live in [`content/docs`](content/docs) as MDX with frontmatter:

```mdx
---
title: Props
description: Lazy, optional, deferred, merged and cached page data.
section: Essentials
order: 2
---
```

`section` must be one of the sections in `scripts/generate-docs.mjs` (`Get started`, `Essentials`, `Security`, `Loading data`, `Type safety`, `Server-side rendering (SSR)`, `Production`, `Reference`, `Tutorial`); `order` controls the position inside the section. The prebuild script writes the navigation manifest, the lazy search index, and `wwwroot/llms.txt` and `wwwroot/llms-full.txt` for coding agents, so adding a page only requires the MDX file. Commit the regenerated files with the content change.

The SSR comparison reads `ClientApp/lib/generated-ssr-benchmarks.json`. The normal docs build uses the checked-in measurements. Each vCPU split has its own measured route, worker and build choices. To refresh them, follow the [benchmark instructions](../../benchmarks/ssr-memory-results/README.md#refresh-the-site-from-github-actions). Regenerate the chart JSON **before** building the site so the CSV in `llms-full.txt` matches the chart.

MDX components available in content:

| Component | Purpose |
|---|---|
| `<Callout type="info" title="...">` | Note, tip, warning, danger or success callout |
| `<Cards>` / `<Card title icon href>` | Link cards (`book`, `blocks`, `code`, `rocket`, `server`, `shield`, `sparkles`, `gauge`, `terminal`) |
| `<Tabs>` / `<Tab label="...">` | Tabbed examples, usually framework variants |
| `<Steps>` / `<Step title="...">` | Numbered setup steps |
| `<Accordion>` / `<AccordionItem title="...">` | Collapsible FAQ entries |
| `<Badge>`, `<Kbd>` | Inline labels and key hints |

Internal links use normal Markdown and are rendered with the Inertia `Link` component automatically.

## Section bundles

The browser loads the first article before hydration and fetches other sections on demand. The production renderer keeps its eager MDX modules. The client groups articles by frontmatter section in Vite. Prefetch only the article shell so visiting the home page does not download the full site. Check a direct article URL, a link across sections and the back button after changing the page loader.

## Layout

- Sidebar: `ClientApp/components/DocsSidebar.tsx`, generated from frontmatter.
- Search: `ClientApp/components/SearchDialog.tsx`, `Cmd/Ctrl+K`.
- Theme: `ClientApp/components/ThemeToggle.tsx`, light/dark/system with no flash on load.
- TOC: `ClientApp/components/TableOfContents.tsx`, active heading tracking.
- MDX mapping: `ClientApp/components/Mdx.tsx`.

## SSR

The [SSR section](content/docs/server-side-rendering.mdx) covers each deployment option. This site is a working example of [embedded QuickJS](content/docs/embedded-ssr.mdx) with [cache prewarming](content/docs/ssr-cache.mdx). To check sidebar changes, scroll down, click another visible article and confirm that the sidebar stays put while the article starts at the top.

SSR is enabled by default. `bun run build` writes the client assets and `ssr/embedded.js` (`vite build --mode embedded-ssr`), and ASP.NET Core renders pages with one QuickJS worker in its own process. Every page is the same for every visitor, so each render is cached for 10 days and served stale for 2 more while it is rendered again; `/` and every docs page are prewarmed at startup. The page that renders a component must not use browser-only or `Intl` APIs outside effects: QuickJS has neither. While `bun run dev` runs, Vite renders pages with `ClientApp/ssr.tsx` instead. With a project reference, build the QuickJS library for your machine first (`eng/quickjs/build-native.sh <rid>`).

```sh
bun run build
dotnet run -c Release
```

Set `INERTIA_SSR=0` to disable SSR at build time and runtime; the build then removes any stale `ssr/` output and the app uses client rendering.

## Deploy on Coolify

The docs app includes a production [`Dockerfile`](Dockerfile) that builds the client and SSR bundle with Bun, compiles the app with Native AOT, and runs that one binary on a chiseled image (no shell, package manager, .NET runtime, Bun or Node). The health check is the app itself (`/app/Inertia.Net.Docs --healthcheck`). The image build skips the type check; `bun run build` runs it locally and in CI.

The image restores Inertia.Net from NuGet, so it only needs this directory as its build context. **After a release, deploy once the new version is on NuGet.** A deploy started earlier fails with `NU1102: Unable to find package Inertia.Net`; run it again when the release workflow has finished.

1. Create a new resource in Coolify and connect this repository.
2. Choose **Dockerfile** as the build pack.
3. Set **Base Directory** to `/docs/Inertia.Net.Docs` and **Dockerfile Location** to `/Dockerfile`.
4. Set the exposed port to `8080`.
5. Set the health check path to `/health`.
6. Add the domain and enable HTTPS in Coolify.
7. Deploy. No database, volumes or build-time environment variables are required.

Environment variables:

| Variable | Default | Purpose |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` | Set in the image |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Set in the image |
| `INERTIA_SSR` | `1` | Set to `0` to disable embedded SSR |
| `SiteUrl` | `https://inertia-dotnet.temtem.dev` | Public origin for canonical and Open Graph URLs. Fixed rather than taken from the request, so prewarmed SSR renders match what visitors get |

The image exposes `/health` and runs as the non-root `app` user. The site has no persistent data; docs content and built assets are baked into the image, so a redeploy is enough to publish content changes.

> **Keep the container port private.**
> The app trusts forwarded headers from its proxy so HTTPS cookies and Inertia redirects use the public scheme. Do not expose port `8080` directly to the internet; let Coolify's Traefik proxy be the only route to it.

If you run more than one replica, share the ASP.NET Core Data Protection key ring. The docs app has no user forms today, but antiforgery and Inertia state cookies are protected with it.

To build and run the same image locally:

```sh
cd docs/Inertia.Net.Docs
docker build -t inertia-net-docs .
docker run --rm -p 8080:8080 inertia-net-docs
# client-only
docker run --rm -p 8080:8080 -e INERTIA_SSR=0 inertia-net-docs
```
