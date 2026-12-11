#!/usr/bin/env bash
# perf record (instructions:u, one sample per 50k, frame-pointer stacks, perf map) from exec to the end of the first /users response,
# then SIGKILL. usage: record.sh OUT_DIR MODE DATA_FILE      env: EXTRA_ENV
set -u
OUT=$1; MODE=$2; DATA=$3
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet} DOTNET_PerfMapEnabled=1
SCR=$(mktemp -d)
env ${EXTRA_ENV:-} perf record -q -e instructions:u -c ${PERIOD:-1000000} -g -o "$DATA" -- "$OUT/Inertia.Net.Benchmarks" "$MODE" > "$SCR/out" 2>"$SCR/err" &
PS=$!
for _ in $(seq 3000); do grep -q PORT "$SCR/out" && break; kill -0 $PS 2>/dev/null || break; sleep 0.01; done
curl -s -o /dev/null "http://127.0.0.1:$(awk '/PORT/{print $2}' "$SCR/out")/users"
P=$(pgrep -P $PS | head -1); KIDS=$(pgrep -P "$P")
kill -KILL "$P" $KIDS 2>/dev/null; wait $PS
rm -rf "$SCR"
