#!/usr/bin/env bash
# One at-rest memory breakdown per build and mode: 100 /users requests, 2 s idle, then /__mem (GC heap, committed, RssAnon/RssFile).
# usage: mem.sh MODE BUILD...      env: EXTRA_ENV
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
MODE=$1; shift
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
SCR=$(mktemp -d)
for b in "$@"; do
  env ${EXTRA_ENV:-} "$HERE/out/$b/${APPNAME:-Inertia.Net.Benchmarks}" "$MODE" > "$SCR/out" 2>/dev/null &
  P=$!
  for _ in $(seq 3000); do grep -q PORT "$SCR/out" && break; kill -0 $P 2>/dev/null || break; sleep 0.01; done
  PORT=$(awk '/PORT/{print $2}' "$SCR/out")
  for _ in $(seq 100); do curl -s -o /dev/null "http://127.0.0.1:$PORT/users"; done
  sleep 2
  echo "$b $MODE: $(curl -s "http://127.0.0.1:$PORT/__mem")"
  kill -KILL $P $(pgrep -P $P) 2>/dev/null; wait $P 2>/dev/null
done
rm -rf "$SCR"
