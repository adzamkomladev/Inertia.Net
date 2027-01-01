# Security policy

## Reporting a vulnerability

Report vulnerabilities privately through GitHub:
[Report a vulnerability](https://github.com/adzamkomladev/Inertia.Net/security/advisories/new). Do not open a public issue.

Include the affected package and version, the access and configuration an attacker needs, and steps or a test that reproduces the
vulnerability. You will get an answer within a week. Fixes are released in a patch version and announced in a GitHub security
advisory and the changelog.

## Supported versions

Only the latest minor release receives security fixes.

| Version | Supported |
|---|---|
| 1.15.x | Yes |
| 1.14.x and earlier | No |

## Scope

This policy covers the packages published from `src/` (`Inertia.Net` and its `.Pwa`, `.Pwa.Redis`, `.Mvc`, `.FastEndpoints`, `.Live.SignalR`, `.Live.Sse`,
`.Redis`, `.Postgres`, `.EntityFrameworkCore`, `.MongoDB`, `.Ssr.QuickJs`, `.Ssr.V8`, `.Aspire.Hosting`, `.Testing` and `.Templates`
packages), the analyzers and generator shipped inside `Inertia.Net`, the first-party npm package `@inertia-dotnet/client`, the native QuickJS and V8 libraries inside the two SSR packages, and the apps that `dotnet new inertia` creates.

This policy does not cover the samples, the docs site, or the upstream Inertia client packages (`@inertiajs/*`). Report vulnerabilities in
those client packages to [inertiajs/inertia](https://github.com/inertiajs/inertia/security).

Update the NuGet packages together and the shared client separately. Installing templates only affects new projects. For an
existing app, generate a fresh starter with matching options, compare copied helpers, worker sources and the device store,
then apply the relevant changes and rebuild the bundles. See [the upgrade instructions](CHANGELOG.md) for each patch.

The app trusts its own SSR bundle and cache store (Redis or PostgreSQL) by design. It writes their output into pages without escaping it.
The app also trusts senders and readers on its configured Redis or PostgreSQL live backplane. On PostgreSQL, any role that can connect to the
database can `NOTIFY` on the live channel, so restrict database access.

The managed Node SSR sidecar's `/render` and `/shutdown` are unauthenticated on loopback. The app trusts the sidecar only after its own
process prints the ready line (`SsrNodeProcessOptions.ReadyOutput`), so a process another local user started on the port is not used.
Use an absolute `Executable` path and disable environment inheritance in production. Pass only the settings the renderer needs.

## Deployment checks

- Protect private routes with authorization and `WithInertiaSensitive()` or `[InertiaSensitive]`. Audit shared props, error responses, logs, offline stores and renderer access. Disconnect live users and clear history across tabs on logout.
- When deploying new privacy policies, purge old output and render caches and retire previous worker revisions. Compare generated auth and live handlers with copied code. Check external Node installations and shared-store permissions on every replica. Keep offline receipts and spent push allowances during rollback.
- Reauthorize each private record and command at the store, including retries. Isolate logins and tenants. Revoke server
  sessions and device bindings on logout, retire local workspaces and define a retention policy for drafts on disconnected devices.
- Use the built-in PWA endpoints and sender. Register [one shared store](docs/Inertia.Net.Docs/content/docs/pwa.mdx#share-limits-across-workers)
  on every worker for limits across replicas and restarts. Use a common scope, cap and persistent database. For Redis, disable
  eviction and plan for failover. For SQLite, keep all processes and the file on one host. Without shared storage, counters
  reset on restart. Enforce stored device count, queue capacity and account limits in shared transactions.
- Bound prop cache memory with `Props.CacheMaxBytes`. Set separate budgets for remote stores, live connections and SSR workers.
  Set `MaxConnectionLifetime` or `MaxStreamLifetime` to bound the time to reauthorization if the backplane is unavailable.

## Verifying release provenance

The [release workflow](.github/workflows/release.yml) attests every `.nupkg` it builds with GitHub artifact attestations and attaches
the same files to the [GitHub Release](https://github.com/adzamkomladev/Inertia.Net/releases). Verify a package downloaded from the
release with the GitHub CLI:

```sh
gh release download v1.15.7 -R adzamkomladev/Inertia.Net -p 'Inertia.Net.1.15.7.nupkg'
gh attestation verify Inertia.Net.1.15.7.nupkg -R adzamkomladev/Inertia.Net \
  --signer-workflow adzamkomladev/Inertia.Net/.github/workflows/release.yml --source-ref refs/tags/v1.15.7
```

The copy on nuget.org does not match the attestation byte for byte: nuget.org adds its repository signature as a `.signature.p7s`
entry. To check a nuget.org package, verify the release asset as above, then compare the contents of both packages. Only
`.signature.p7s` may differ:

```sh
curl -fsSLo nuget.nupkg https://api.nuget.org/v3-flatcontainer/inertia.net/1.15.7/inertia.net.1.15.7.nupkg
mkdir release nuget && unzip -q Inertia.Net.1.15.7.nupkg -d release && unzip -q nuget.nupkg -d nuget
diff -r -x .signature.p7s release nuget
```

## Maintainer checks

Review .NET, QuickJS, V8 and Node.js advisories monthly and before publishing a release. The scheduled [servicing check](.github/workflows/dotnet-security.yml) compares the pinned .NET SDK and benchmark images with Microsoft's security release metadata. The monthly [engine check](.github/workflows/engine-check.yml) fails when a newer Rusty V8, QuickJS or QuickJS-NG release than the pinned one exists. Solution builds audit direct and transitive NuGet dependencies. The client test script checks its npm lockfile for high and critical advisories. The weekly servicing workflow also audits the Laravel benchmark's production lockfile.

- Compare the QuickJS pins in [the native build script](eng/quickjs/build-native.sh) with [Bellard's releases](https://bellard.org/quickjs/) and [QuickJS-NG advisories](https://github.com/quickjs-ng/quickjs/security) when using the optional NG build.
- Compare the bundled V8 version against [Chrome security release notes](https://chromereleases.googleblog.com/) and [Rusty V8 releases](https://github.com/denoland/rusty_v8/releases). Use the [native update and smoke checks](eng/v8/README.md) when changing the version.
- Check [Node.js security releases](https://nodejs.org/en/security/) for the branches used in CI and deployments. Update pinned benchmark images and patch managed Node SSR hosts separately.
