# Security policy

## Reporting a vulnerability

Report vulnerabilities privately through GitHub:
[Report a vulnerability](https://github.com/adzamkomladev/Inertia.Net/security/advisories/new). Do not open a public issue.

Include the affected package and version, the access and configuration an attacker needs, and steps or a test that reproduces the
vulnerability. You will get an answer within a week. Fixes are released in a patch version and announced in a GitHub security
advisory and the changelog.

## Supported versions

Only the latest minor release receives security fixes.

## Scope

This policy covers the packages published from `src/` (`Inertia.Net` and its `.Mvc`, `.FastEndpoints`, `.Live.SignalR`, `.Live.Sse`,
`.Redis`, `.Postgres`, `.EntityFrameworkCore`, `.MongoDB`, `.Testing` and `.Templates` packages) and the apps that `dotnet new inertia` creates.

This policy does not cover the samples, the docs site, or the Inertia client packages (`@inertiajs/*`). Report vulnerabilities in
those client packages to [inertiajs/inertia](https://github.com/inertiajs/inertia/security).
The app trusts its own SSR bundle and cache store (Redis or PostgreSQL) by design. It writes their output into pages without escaping it.
The app also trusts senders and readers on its configured Redis or PostgreSQL live backplane. On PostgreSQL, any role that can connect to the
database can `NOTIFY` on the live channel, so restrict database access.

The managed Node SSR sidecar's `/render` and `/shutdown` are unauthenticated on loopback. The app trusts the sidecar only after its own
process prints the ready line (`SsrNodeProcessOptions.ReadyOutput`), so a process another local user started on the port is not used.
Use an absolute `Executable` path in production.

## Maintainer checks

Review .NET, QuickJS, V8 and Node.js advisories monthly and before publishing a release. The scheduled [servicing check](.github/workflows/dotnet-security.yml) compares the pinned .NET SDK and benchmark images with Microsoft's security release metadata. Solution builds audit direct and transitive NuGet dependencies.

- Compare the QuickJS pins in [the native build script](eng/quickjs/build-native.sh) with [Bellard's releases](https://bellard.org/quickjs/) and [QuickJS-NG advisories](https://github.com/quickjs-ng/quickjs/security) when using the optional NG build.
- Compare the bundled V8 version against [Chrome security release notes](https://chromereleases.googleblog.com/) and [Rusty V8 releases](https://github.com/denoland/rusty_v8/releases). Use the [native update and smoke checks](eng/v8/README.md) when changing the version.
- Check [Node.js security releases](https://nodejs.org/en/security/) for the branches used in CI and deployments. Update pinned benchmark images and patch managed Node SSR hosts separately.
