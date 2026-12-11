#!/usr/bin/env bash
# Allocated bytes per request (server side) for one scenario: core-alloc.sh BENCH_BIN MODE N METHOD PATH [headers...]
set -u
BIN=$1; MODE=$2; N=$3; shift 3
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
OUT=$(mktemp)
DOTNET_TieredCompilation=0 "$BIN" --core-server "$MODE" > "$OUT" & SPID=$!
for _ in $(seq 100); do grep -q READY "$OUT" && break; sleep 0.1; done
PORT=$(awk '/READY/{print $2}' "$OUT")
"$BIN" --core-client "$PORT" "$N" "$@"
kill $SPID; wait $SPID 2>/dev/null
rm -f "$OUT"
