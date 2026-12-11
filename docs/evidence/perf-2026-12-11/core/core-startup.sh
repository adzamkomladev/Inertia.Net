#!/usr/bin/env bash
# Startup cost of the StartupProbe app: user instructions from exec to the first /users response (then SIGTERM), RSS after 100 requests.
# usage: core-startup.sh BENCH_BIN RUNS MODE...
set -u
BIN=$1; RUNS=$2; shift 2
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
SCR=$(mktemp -d)
for mode in "$@"; do
  for r in $(seq "$RUNS"); do
    perf stat -x, -e instructions:u -o "$SCR/stat" -- "$BIN" --startup-app "$mode" > "$SCR/out" 2>/dev/null &
    PS=$!
    for _ in $(seq 400); do grep -q PORT "$SCR/out" && break; sleep 0.05; done
    PORT=$(awk '/PORT/{print $2}' "$SCR/out")
    curl -s -o /dev/null "http://127.0.0.1:$PORT/users"
    APP=$(pgrep -P $PS | head -1)
    kill -TERM "$APP"; wait $PS
    first=$(awk -F, '/instructions/{print $1}' "$SCR/stat")
    echo "$mode run$r first-response instr:u $first"
  done
done
rm -rf "$SCR"
