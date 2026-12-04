#!/usr/bin/env bash
# Regenerates pages/*.json: the exact Inertia page objects the hosting probe (tests/Inertia.Net.HostingProbe, PROBE_MODE=ssr)
# sends to its SSR renderer for / and /todos?perPage=N. Builds the probe into a scratch dir; the repo's tracked files are not touched.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; repo="$(cd "$here/../.." && pwd)"
out="$here/.build/probe"; port="${PROBE_PORT:-5179}"
dotnet build "$repo/tests/Inertia.Net.HostingProbe" -c Release -o "$out" -v q -nologo >/dev/null
PROBE_MODE=ssr PROBE_SSR=off dotnet "$out/Inertia.Net.HostingProbe.dll" --urls "http://127.0.0.1:$port" & pid=$!
trap 'kill $pid 2>/dev/null' EXIT
for _ in $(seq 100); do curl -fsS "http://127.0.0.1:$port/healthz" >/dev/null 2>&1 && break; sleep 0.1; done
get() { curl -fsS -H 'X-Inertia: true' -H 'X-Inertia-Version: 1' "http://127.0.0.1:$port$1" > "$here/pages/$2.json"; echo "$2: $(wc -c < "$here/pages/$2.json") bytes"; }
get / home
for n in 10 25 100; do get "/todos?perPage=$n" "todos-$n"; done
