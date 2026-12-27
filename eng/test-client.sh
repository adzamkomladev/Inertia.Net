#!/usr/bin/env bash
# Install the actual tarball in a fresh consumer without SignalR.
set -euo pipefail
root=$PWD
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd packages/client
npm ci
npm audit --audit-level=high
npm test
mkdir -p "$root/artifacts"
tarball=$(npm pack --silent --pack-destination "$root/artifacts" | tail -1)
cd "$work"
echo '{"name":"pwa-test","type":"module","private":true}' >package.json
npm install --ignore-scripts --no-fund --no-audit "$root/artifacts/$tarball" @inertiajs/core@3.12.0 vite@8.4.4 typescript@7.1.2
test ! -d node_modules/@microsoft/signalr
test "$(find node_modules -path '*/@inertiajs/core/package.json' | wc -l)" -eq 1
node --input-type=module <<'JS'
import assert from 'node:assert/strict'
import { writeFileSync } from 'node:fs'
import { buildWorker } from '@inertia-dotnet/client/vite'
import { readFileSync } from 'node:fs'
for (const name of ['props', 'live-reload', 'sse', 'signalr', 'pwa', 'push']) await import('@inertia-dotnet/client/' + name)
for (const name of ['offline', 'worker', 'sync', 'badge', 'share']) await assert.rejects(import('@inertia-dotnet/client/' + name))
for (const mode of ['pwa', 'push', 'both']) {
  writeFileSync('worker.ts', [
    'declare const self: ServiceWorkerGlobalScope',
    mode !== 'push' ? "import { installWorker } from '@inertia-dotnet/client/pwa'; installWorker(self, { assets: [], shell: 'offline', entries: [], revision: 'v1' })" : '',
    mode !== 'pwa' ? "import { installPush } from '@inertia-dotnet/client/push'; installPush(self)" : '',
  ].join('\n'))
  await buildWorker('worker.ts')
  const bundle = readFileSync('wwwroot/sw.js', 'utf8')
  assert.equal(bundle.includes('showNotification'), mode !== 'pwa')
  assert.equal(bundle.includes('inertia-activate'), mode !== 'push')
  assert.ok(!bundle.includes('indexedDB') && !bundle.includes('document.'))
}
JS
./node_modules/.bin/tsc --noEmit --strict --lib ES2022,WebWorker --target ES2022 --module ESNext --moduleResolution bundler worker.ts
echo "import { capabilities } from '@inertia-dotnet/client/pwa'; import { pushPermission } from '@inertia-dotnet/client/push'; capabilities(); pushPermission()" > browser.ts
./node_modules/.bin/tsc --noEmit --strict --lib ES2022,DOM --target ES2022 --module ESNext --moduleResolution bundler browser.ts
