#!/usr/bin/env bash
# Run a disposable device test host behind a trusted HTTPS proxy or a localhost port forward.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
app="$root/samples/MinimalApi.React"
cd "$root"
: "${PWA_CONTACT:?Set PWA_CONTACT to a mailto or HTTPS contact for the test sender}"
unset Push__PrivateKey Push__PublicKey Push__Subject
npm ci --prefix packages/client
npm run build --prefix packages/client
npm ci --prefix "$app"
npm run build --prefix "$app"
dotnet build "$app" -c Release -warnaserror

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
# The temporary server is the only consumer of these keys. Do not write them to a file or the console.
read -r Push__PublicKey Push__PrivateKey < <(node --input-type=module <<'JS'
import { createECDH } from 'node:crypto'
const key = createECDH('prime256v1')
key.generateKeys()
console.log(key.getPublicKey().toString('base64url'), Buffer.from(key.getPrivateKey('hex').padStart(64, '0'), 'hex').toString('base64url'))
JS
)
export Push__PrivateKey Push__PublicKey Push__Subject="$PWA_CONTACT"
export DOTNET_ENVIRONMENT=Production ASPNETCORE_ENVIRONMENT=Production INERTIA_SSR=0 E2E=0 LIVE_BACKPLANE='' LIVE_TRANSPORT=''
echo "Field Notes is starting at http://127.0.0.1:5187/pwa/field.html"
echo "Use sample data. Disable alerts and end the session before stopping the host with Ctrl+C."
dotnet "$app/bin/Release/net10.0/MinimalApi.React.dll" --contentRoot "$app" --urls http://127.0.0.1:5187
