#!/usr/bin/env bash
# Response identity check: the first response of each scenario from two builds, Date and random cookie/token values masked.
# usage: core-bytes.sh BIN_A BIN_B MODE scenario...   (scenario specs as in core-measure.sh)
set -u
A=$1; B=$2; MODE=$3; shift 3
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
declare -A S=(
  [healthz]='GET /healthz' [html-small]='GET /small|Accept: text/html' [json-users]='GET /users|X-Inertia: true|X-Inertia-Version: v1'
  [version-409]='GET /small|X-Inertia: true|X-Inertia-Version: old' [put-303]='PUT /users|X-Inertia: true|X-Inertia-Version: v1'
  [flash-post]='POST /flash|X-Inertia: true|X-Inertia-Version: v1' [consume-state]='GET /small|X-Inertia: true|X-Inertia-Version: v1|Cookie: @state'
  [consume-errors]='GET /small|X-Inertia: true|X-Inertia-Version: v1|Cookie: @errors' [consume-html]='GET /small|Accept: text/html|Cookie: @state'
  [invalid-post]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Referer: http://127.0.0.1/small|Content-Type: application/json|@body {"name":""}'
  [precog-422]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Precognition: true|Content-Type: application/json|@body {"name":""}'
  [af-html]='GET /small|Accept: text/html|Cookie: @xsrf' [af-fresh]='GET /small|Accept: text/html'
  [rt-flash]='ROUNDTRIP /flash' [rt-errors]='ROUNDTRIP /form'
)
dump() {
  local bin=$1 spec=$2 out; out=$(mktemp)
  DOTNET_TieredCompilation=0 "$bin" --core-server "$MODE" > "$out" & local pid=$!
  for _ in $(seq 100); do grep -q READY "$out" && break; sleep 0.1; done
  local port; port=$(awk '/READY/{print $2}' "$out")
  IFS='|' read -r -a parts <<< "$spec"; local mp=(${parts[0]})
  CORE_VERBOSE=1 "$bin" --core-client "$port" 1 "${mp[0]}" "${mp[1]}" "${parts[@]:1}" 2>&1 >/dev/null | head -c 20000 \
    | sed -E 's/^Date: .*/Date: X/; s/(Set-Cookie: [^=]+=)[^;]*/\1X/; s/(Antiforgery[^=]*)=[^;]*/\1=X/g; s/\.AspNetCore\.Antiforgery\.[A-Za-z0-9_-]+/.AspNetCore.Antiforgery.N/g'
  kill $pid; wait $pid 2>/dev/null; rm -f "$out"
}
for name in "$@"; do
  if diff <(dump "$A" "${S[$name]}") <(dump "$B" "${S[$name]}") > /dev/null; then echo "$name identical"; else echo "$name DIFFERS"; diff <(dump "$A" "${S[$name]}") <(dump "$B" "${S[$name]}") | head -10; fi
done
