#!/usr/bin/env bash
# perf record (instructions:u, call graphs) of the Kestrel probe server while the client sends N requests of one scenario.
# usage: core-record.sh BENCH_BIN MODE OUTFILE N METHOD PATH [headers...]
set -u
BIN=$1; MODE=$2; DATA=$3; N=$4; shift 4
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
OUT=$(mktemp)
DOTNET_PerfMapEnabled=1 DOTNET_EnableWriteXorExecute=0 DOTNET_TieredCompilation=${TC:-0} DOTNET_ReadyToRun=${R2R:-0} DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_gcConcurrent=0 DOTNET_SYSTEM_NET_SOCKETS_INLINE_COMPLETIONS=${INLINE:-1} "$BIN" --core-server "$MODE" > "$OUT" & SPID=$!
trap 'kill $SPID 2>/dev/null' EXIT
for _ in $(seq 100); do grep -q READY "$OUT" && break; sleep 0.1; done
PORT=$(awk '/READY/{print $2}' "$OUT")
"$BIN" --core-client "$PORT" 3000 "$@" > /dev/null
perf record -q -e instructions:u -c ${PERIOD:-200000} -g -p $SPID -o "$DATA" -- "$BIN" --core-client "$PORT" "$N" "$@"
