# Final checks for the 1.15.0 candidate

## First npm publication

**Staging is complete.** The registry lists `@inertia-dotnet/client@1.15.0-rc.0` as staged. Only the [placeholder](https://registry.npmjs.org/@inertia-dotnet/client/0.0.0-stage) is public. Leave the prerelease pending and continue with [trusted publishing](#trusted-publishing). For local testing, install `./artifacts/inertia-dotnet-client-1.15.0.tgz` by path until the stable release is available.

To verify staging with a maintainer account, run `npm whoami`, `npm org ls inertia-dotnet "$(npm whoami)"` and `npm stage list @inertia-dotnet/client`. Run `npm stage download <stage-id>` in an empty directory and compare the downloaded archive with the prerelease tarball. Keep credentials and [two-factor authentication](https://docs.npmjs.com/configuring-two-factor-authentication/) codes local. No npm token is needed in GitHub.

### Reproduce the bootstrap tarball

The [npm trust command](https://docs.npmjs.com/cli/v11/commands/npm-trust/) requires an existing package. If the package is new, use [staged publishing](https://docs.npmjs.com/staged-publishing/) to establish it. **This publishes a public placeholder named 0.0.0-stage.** The prerelease contents stay pending until approved. Only run this step when ready to make the name public. Use the reviewed prerelease tarball with Node 24 and npm 11.15 or later. To reproduce it from a fresh checkout, run the following local commands from the repository root. They leave the source version unchanged.

```sh
bash eng/test-client.sh
(
  set -eu
  root="$PWD/artifacts"
  temp=$(mktemp -d)
  trap 'rm -rf "$temp"' EXIT
  mkdir -p "$root/bootstrap"
  tar -xzf "$root/inertia-dotnet-client-1.15.0.tgz" -C "$temp"
  cd "$temp/package"
  npm pkg set version=1.15.0-rc.0
  npm pack --ignore-scripts --pack-destination "$root/bootstrap"
)
```

To check the package without creating another stage, use a dry run.

```sh
npm stage publish --dry-run --ignore-scripts --access public --tag next ./artifacts/bootstrap/inertia-dotnet-client-1.15.0-rc.0.tgz
```

## Trusted publishing

Once the release workflow is merged into main and the tag can be run within two days, an npm maintainer can bind the GitHub workflow with 2FA.

```sh
npm trust github @inertia-dotnet/client --repo adzamkomladev/Inertia.Net --file client-release.yml --env npm --allow-publish
npm trust list @inertia-dotnet/client
```

The [trusted publishing settings](https://docs.npmjs.com/trusted-publishers/) must match the case of the owner, repository, environment and workflow filename. Enable direct publish for this workflow. The initial workflow publish must validate the binding within two days. The [GitHub environment](https://github.com/adzamkomladev/Inertia.Net/settings/environments) requires review by adzamkomladev and accepts only `client-v*` tags. The workflow verifies main ancestry, checks the tag against package.json, exercises a clean consumer and checks the tarball digest before publishing with provenance.

After CI passes and the release is approved, use `client-v1.15.0` for npm. Verify provenance and install the registry version in a clean app. After the stable release succeeds, run `npm stage list @inertia-dotnet/client` and use `npm stage reject <stage-id>` for 1.15.0-rc.0 if it is still pending. The separate `v1.15.0` tag starts the NuGet workflow. Never publish local native packages as the multi-platform release.

## Test on devices

Use an isolated origin reachable by the testers, without other workers or production data. The local demo deliberately lets a tester create a temporary identity. Restrict a staging proxy to the test team and use a certificate trusted on the devices. Forward the whole origin to the local listener, including /sw.js, /manifest.webmanifest and /pwa/. Keep the same server and origin during the run.

```sh
PWA_CONTACT=mailto:your-team@example.com bash eng/pwa-device.sh
```

Replace the contact with a real VAPID contact. The script builds the React sample, binds to 127.0.0.1:5187, generates temporary VAPID keys and uses a disposable database directory. Use a fresh browser profile or clear only the dedicated test origin between sessions. The script never creates a public tunnel. For a local Android USB test on the computer running the server, `adb reverse tcp:5187 tcp:5187` lets Chrome reach http://localhost:5187/pwa/field.html. Use the trusted HTTPS URL for the final installed-device checks.

1. Visit /pwa/field.html in the ordinary browser. Record install guidance. Test denial and the inbox fallback in a separate profile or reset the permission before the positive test. Install on Android Chrome and use Share → Add to Home Screen on [iOS or iPadOS 16.4+](https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/). Reopen the installed app online, follow Field Notes and start an inspection. Confirm permission is requested only after choosing Enable alerts.
2. Save the manual, wait for offline readiness, disconnect and queue sample text. Close the app and reopen it offline. Verify the draft and manual. Reconnect and confirm the draft syncs once. Try manual sync if background execution was unavailable.
3. Enable alerts and confirm the page reports enabled. Choose Send test alert with the app open. Then choose Send in 30 seconds, wait for the queue confirmation and close the app normally. Leave connectivity on. Verify one visible notification. Tap it to open the inbox. Repeat with an unsaved draft in another window and verify its text survives.
4. Check the unread count, available badge and clearing. Mute, send another test alert and verify no enabled device is reported for the single installation. Unmute, schedule an alert, disable before dispatch and verify no delivery. Revoke permission in OS settings, return to the app and verify no repeat prompt. Re-enroll if needed, disable alerts and end the session before shutting down the host.
5. Check native share and supported file handoffs. Preview a small text file, cancel sharing and try an unsupported file. Verify paste and manual download remain usable. Stop the test server with Ctrl+C and remove any temporary forwarding.

Record a row for each browser and install mode. Use only sample text. Return sanitized errors and timestamps, never subscription URLs, cookies, VAPID private keys, tokens or codes.

| Device, OS and browser versions | Tab or installed, origin and scope | Offline reopen and replay | Permission, open and closed delivery | Tap, badge, revoke and handoff | Failure time and fallback |
|---|---|---|---|---|---|
| Android Chrome | | | | | |
| iPhone or iPad Safari | | | | | |
| iPhone or iPad Home Screen | | | | | |
| Desktop browser | | | | | |
