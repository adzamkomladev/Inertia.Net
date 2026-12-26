# Inertia.Net 1.15.0 release candidate

26 December 2026 · Linux x64 · Based on v1.14.6 at `cd61ae9d4c6dfa6242b7f1edfd95656e671e6ffd`

**Hold publication until the checks below are complete.** The local candidate includes the optional [server package](../../../src/Inertia.Net.Pwa/README.md), [shared JavaScript client](../../../packages/client/README.md), opt-in starter variants and [three Field Notes samples](../../../samples/README.md#field-notes). The [PWA guide](../../Inertia.Net.Docs/content/docs/pwa.mdx) covers setup, recovery and browser fallbacks. No changes were made under `src/Inertia.Net/`. The npm staging step created a public [0.0.0-stage placeholder](https://registry.npmjs.org/@inertia-dotnet/client/0.0.0-stage). The prerelease remains pending. No release tag, stable package publication or production service worker deployment is part of these results.

The [publishing and device checklist](validation.md) includes the npm commands, temporary test host and a results sheet. The QuickJS process crash is fixed in the candidate. Existing deployments need the new native library and a process restart.

## What was verified

| Area | Local result |
|---|---|
| Solution | .NET SDK 11.0.101, Release build with warnings as errors, zero warnings. 5,942 tests passed across .NET 10 and 11 with no skips, including protocol conformance and real Redis, Redis Cluster, PostgreSQL and MongoDB services. Line coverage 94.80% (14,648 of 15,451) against a 93.8% minimum |
| Native and distribution | Linux x64 Native AOT smoke including the manifest. Packed 15 NuGets including opt-in V8. Clean scratch consumers built on both target frameworks. The core package has no PWA or sender dependency |
| JavaScript | Node 26.15.1, npm 11.21.3, Bun 1.5.0. Six unit tests. Installed the actual tarball in clean npm and Bun consumers. Tested import boundaries, DOM and worker declarations, one Inertia core 3.12.0 and optional SignalR. Verified npm scope ownership and 2FA. Staged `@inertia-dotnet/client@1.15.0-rc.0` for the next tag and compared the downloaded copy byte for byte with the local archive. Verified the stable tarball digest and ran the publish command in dry-run mode. Verified the GitHub npm environment requires review and only accepts client-v* tags |
| Templates | Built plain, install-only, offline, push and combined apps. Regenerated types, built the client and SSR, linted and format-checked the four opt-in variants. Inspected emitted worker contents. Three browser checks covering sign-in, sign-out and production demo restrictions passed on the combined starter |
| Frameworks | Chromium with Node SSR and SignalR passed 60 React, 58 Vue and 58 Svelte checks with 16 configuration-specific skips. After the npm scope change, the additional SSE live and props tests passed 53 checks with four configuration-specific skips. Live and PWA specs with SSE and SSR disabled passed 76 checks across the three hosts. The cold restart case was added after the React and Vue SSE runs and passed on all three SSR hosts. Separate two-instance Vue checks with Redis and PostgreSQL passed. Embedded QuickJS React passed two Node and two browser tests |
| Offline and push | React PWA matrix passed 44 checks across Chromium 161.0.8219.4, Firefox 162.0.1 and WebKit 27.2. Four skips cover Chromium-only restart and update tests. Simulated provider responses and Chromium push with the app closed and the worker stopped. Verified visible notifications and safe click routing separately. Rechecked 16 PWA cases each on Vue and Svelte in Chromium. A first installation no longer offers to apply an update before there is an active worker to replace |
| Docs | 58 pages generated, type-checked and built. The embedded SSR host rendered the new guide. Generated navigation, search and plain-text documentation exports updated |

The [browser tests](../../../tests/e2e/specs/pwa.spec.ts) disconnect a loopback proxy, including the worker's network path. A queued inspection survived two full Chromium restarts offline. A lost acknowledgement reused the same operation ID. A separate [multi-process test](../../../tests/e2e/pwa-receipts.mjs) sent that ID concurrently to two hosts against one SQLite file, stopped both, restarted and verified one revision advance, a successful duplicate and a conflict for a changed body.

A separate run with only loopback networking enabled verified the device demo's 30-second delay. One enabled subscription yielded HTTP 202 and one SQLite job. Revoking it before dispatch prevented further scheduling (HTTP 204). The worker removed the outstanding job when due without a retry. Live provider delivery still requires a consenting device.

Other checks cover changed login, stale tabs, CSRF, expired push jobs, consent denial, wrong-owner subscription changes, manual download failure, editor fallback without a worker, eviction, storage failure, a temporary session API outage, revision conflicts, worker upgrade and rollback. Preserve unsent edits and the previous deploy's assets during rollout.

### QuickJS failure and recovery

On Linux x64 and .NET 11 the original memory-limit test crashed with exit 139 in 10 of 36 isolated runs. A native dump showed JS_DefineProperty called from build_backtrace. When stack formatting exhausted memory again, QuickJS could release the exception it was still formatting. The [native build](../../../eng/quickjs/build-native.sh) now verifies the original Bellard 2026-06-04 archive, applies the [upstream fix](https://github.com/bellard/quickjs/commit/cd97c2b4a85a0cbd3bf3a56681c2d2c92f4bda68) and verifies the patched source digest. The alternative QuickJS-NG build is unchanged.

The [regression test](../../../tests/Inertia.Net.Ssr.QuickJs.Tests/QuickJsEngineTests.cs) triggers eight failures per process. Each must return a memory-limit error, recycle one runtime and render the expected HTML on the replacement. With the old library, 4 of 16 processes crashed. The patched standard and profile-optimized builds each passed 100 of 100 isolated runs, for 1,600 recovery cycles. The complete native-required QuickJS suite passed 130 tests across both frameworks, including the long leak check. The x64 libraries built using the pinned AlmaLinux 8 and Alpine 3.22 images each passed another 65 tests, on glibc (.NET 11) and musl (.NET 10) respectively.

The local CPU probe measured 6.137 ms per React render (10 ms ceiling), 1.759 ms for Vue (no ceiling) and 0.857 ms for Svelte (1.5 ms ceiling). Repeat on hosted runners before publishing.

### Local cost

- A framework-dependent .NET 10 publish of a minimal app with the adapter grew from 1,012,224 to 1,155,584 bytes of top-level DLLs when adding the manifest-only companion. The 143,360-byte difference includes the companion and two sender-related assemblies. No sender runs in manifest-only mode.
- The npm tarball was 20,444 bytes. The sample worker was 9,673 bytes and the editor script was 19,094 bytes. Their gzip sizes were 4,175 and 7,482 bytes. On first installation the worker requests three public resources totaling 25,100 uncompressed bytes for the shell, editor and icon. The 417,323-byte manual requires a separate save.
- In one local run per framework the time from choosing Sync now to displaying the refreshed record was 135 ms for React, 177 ms for Vue and 155 ms for Svelte. These loopback observations include Playwright interaction time. They are unsuitable as production latency targets.

## Remaining checks before publishing

| Check | Required evidence |
|---|---|
| Real delivery and installation | Use test credentials and consenting devices. Record OS, browser version, scope, install mode and permission state. Test an iPhone or iPad in a tab and installed, installed Android Chrome and a desktop provider. Exercise enrollment, denial, rotation, revoke, closed-app push, focus, unread clearing, no duplicate notification, offline cold launch, reconnect and OS file/share handoff. Confirm a tap never discards a dirty form |
| Private data lifecycle | Verify real tenant membership, expiry, logout during an in-flight write, revocation during fan-out, key overlap, quiet hours, retention and recovery of pending edits. The sample uses a consented eight-hour demo login, one SQLite delivery worker and the existing shared live counter. Use an authorized private inbox in production |
| Deployment | Stage under the real proxy and CSP with sibling mounts, CDN assets and any existing worker. Verify the exact manifest scope, anonymous asset policy and unsupported API paths. Exercise deployment A to B with pending work, rollback and emergency worker retirement. Retain the old queue reader and signing keys until migrations complete |
| Distribution | Merge the reviewed workflow into main, complete [trusted publishing setup](validation.md#trusted-publishing) and verify tag ancestry. The templates carry local helper sources pending registry availability. Run the full CI matrix, including Windows and all six QuickJS and three V8 runtime assets, provenance and digest checks. Local QuickJS contains Linux x64 glibc and musl. Local V8 contains Linux x64 only |

Advanced manifest targets, native background downloads, declarative push, window controls and Windows widgets require platform-specific validation. The guide provides integration examples and fallbacks. The portable notification implementation uses classic worker push, and the sender has one active key per configuration.

## Reproduce

From the repository root, prepare the pinned native assets and the data services described in the CI workflow. Use separate package feeds for local and published artifacts.

```sh
git diff --exit-code cd61ae9d4c6dfa6242b7f1edfd95656e671e6ffd -- src/Inertia.Net/
dotnet build Inertia.Net.slnx -c Release -warnaserror
INERTIA_QUICKJS_TEST_REQUIRE_NATIVE=1 dotnet test --solution Inertia.Net.slnx -c Release --no-build
MIN=93.8 bash eng/coverage.sh
dotnet run --project tests/Inertia.Net.Benchmarks -c Release --no-build -- --quickjs-probe tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures
dotnet pack Inertia.Net.slnx -c Release --no-build -warnaserror -o artifacts
bash eng/aot-smoke.sh
bash eng/test-client.sh
bash eng/test-packages.sh artifacts 1.15.0
(cd docs/Inertia.Net.Docs && bun install --frozen-lockfile && bun run build)
(cd samples/MinimalApi.React && npm ci && INERTIA_SSR=1 npm run build)
(cd tests/e2e && npm ci && npx playwright install chromium firefox webkit)
(cd tests/e2e && PWA_BROWSERS=1 SAMPLE=react npx playwright test)
(cd tests/e2e && node push-worker.mjs && node pwa-receipts.mjs)
```

See the [sample commands](../../../samples/README.md) for all frameworks and transport variants. The normal pack command omits V8 unless opted in. Use the [release workflow](../../../.github/workflows/release.yml) to assemble all native assets. The [npm workflow](../../../.github/workflows/client-release.yml) uses separate client-v tags.
