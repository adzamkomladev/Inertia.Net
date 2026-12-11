#!/usr/bin/env bash
# Instructions (server process, user mode) and allocated bytes per request on a real Kestrel server.
# usage: core-measure.sh BENCH_BIN MODE [scenario...]   (scenarios below; default all)
# instr/req = (instr(N2 run) - instr(N1 run)) / (N2 - N1): the client's warmup and state setup cancel out.
set -u
BIN=$1; MODE=$2; shift 2
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
N1=${N1:-2000}; N2=${N2:-12000}
declare -A S=(
  [healthz]='GET /healthz'
  [api]='GET /api'
  [html-small]='GET /small|Accept: text/html'
  [html-users]='GET /users|Accept: text/html'
  [json-small]='GET /small|X-Inertia: true|X-Inertia-Version: v1'
  [json-users]='GET /users|X-Inertia: true|X-Inertia-Version: v1'
  [version-409]='GET /small|X-Inertia: true|X-Inertia-Version: old'
  [put-303]='PUT /users|X-Inertia: true|X-Inertia-Version: v1'
  [flash-post]='POST /flash|X-Inertia: true|X-Inertia-Version: v1'
  [consume-state]='GET /small|X-Inertia: true|X-Inertia-Version: v1|Cookie: @state'
  [consume-flash]='GET /small|X-Inertia: true|X-Inertia-Version: v1|Cookie: @flashonly'
  [consume-errors]='GET /small|X-Inertia: true|X-Inertia-Version: v1|Cookie: @errors'
  [consume-html]='GET /small|Accept: text/html|Cookie: @state'
  [invalid-post]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Referer: http://127.0.0.1/small|Content-Type: application/json|@body {"name":""}'
  [valid-post]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Content-Type: application/json|@body {"name":"a"}'
  [precog-422]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Precognition: true|Content-Type: application/json|@body {"name":""}'
  [precog-204]='POST /form|X-Inertia: true|X-Inertia-Version: v1|Precognition: true|Content-Type: application/json|@body {"name":"a"}'
  [mvc-small]='GET /mvc/small|X-Inertia: true|X-Inertia-Version: v1'
  [af-html]='GET /small|Accept: text/html|Cookie: @xsrf'
  [rt-flash]='ROUNDTRIP /flash'
  [rt-flashonly]='ROUNDTRIP /flashonly'
  [rt-errors]='ROUNDTRIP /form'
)
ORDER=(healthz api html-small html-users json-small json-users version-409 put-303 flash-post consume-state consume-flash consume-errors consume-html invalid-post valid-post precog-422 precog-204 mvc-small af-html rt-flash rt-errors)
[ $# -gt 0 ] && ORDER=("$@")
OUT=$(mktemp); DOTNET_TieredCompilation=${TC:-0} DOTNET_ReadyToRun=${R2R:-0} DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_gcConcurrent=0 DOTNET_SYSTEM_NET_SOCKETS_INLINE_COMPLETIONS=${INLINE:-1} "$BIN" --core-server "$MODE" > "$OUT" & SPID=$!
trap 'kill $SPID 2>/dev/null' EXIT
for _ in $(seq 100); do grep -q READY "$OUT" && break; sleep 0.1; done
PORT=$(awk '/READY/{print $2}' "$OUT")
client() { local n=$1; shift; IFS='|' read -r -a parts <<< "$1"; local mp=(${parts[0]}); "$BIN" --core-client "$PORT" "$n" "${mp[0]}" "${mp[1]}" "${parts[@]:1}"; }
count() { perf stat -x, -e instructions:u -p $SPID -- "$@" 2>&1 >/dev/null | awk -F, '/instructions/{print $1}'; }
for name in "${ORDER[@]}"; do
  spec=${S[$name]}
  [[ $name == mvc-* && $MODE != *mvc* ]] && continue
  [[ $name == af-* && $MODE != *af* ]] && continue
  client 3000 "$spec" > /dev/null
  export -f client; export PORT BIN
  i1=$(count bash -c "client $N1 '$spec' > /dev/null")
  i2=$(count bash -c "client $N2 '$spec' > $OUT.c")
  line=$(cat "$OUT.c")
  printf '%-15s instr/req %8.0f  %s\n' "$name" "$(echo "($i2 - $i1) / ($N2 - $N1)" | bc -l)" "$(echo "$line" | grep -o 'status=.*')"
done
