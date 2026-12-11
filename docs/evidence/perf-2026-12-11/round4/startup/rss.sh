#!/usr/bin/env bash
# At-rest memory: start the app, send 100 /users requests, wait 2 s, read VmRSS (app only; Node children reported apart) and the
# loaded assemblies (/__stats). Interleaved over builds; prints median RSS and the assembly count per build.
# usage: rss.sh RUNS MODE BUILD...      env: EXTRA_ENV, LIST=1 prints the assembly names of the last run
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
RUNS=$1; MODE=$2; shift 2
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
SCR=$(mktemp -d)
for r in $(seq "$RUNS"); do
  for b in "$@"; do
    env ${EXTRA_ENV:-} "$HERE/out/$b/${APPNAME:-Inertia.Net.Benchmarks}" "$MODE" > "$SCR/out" 2>/dev/null &
    P=$!
    for _ in $(seq 3000); do grep -q PORT "$SCR/out" && break; kill -0 $P 2>/dev/null || break; sleep 0.01; done
    PORT=$(awk '/PORT/{print $2}' "$SCR/out")
    for _ in $(seq 100); do curl -s -o /dev/null "http://127.0.0.1:$PORT/users"; done
    sleep 2
    rss=$(awk '/VmRSS/{print $2}' /proc/$P/status)
    kids=0; for k in $(pgrep -P $P); do kids=$((kids + $(awk '/VmRSS/{print $2}' /proc/$k/status))); done
    curl -s "http://127.0.0.1:$PORT/__stats" > "$SCR/asm.$b"
    echo "$b $rss $kids $(tr ',' '\n' < "$SCR/asm.$b" | wc -l)" >> "$SCR/all"
    kill -KILL $P $(pgrep -P $P) 2>/dev/null; wait $P 2>/dev/null
  done
done
for b in "$@"; do
  awk -v b="$b" '$1 == b' "$SCR/all" | sort -k2 -n > "$SCR/b"; n=$(wc -l < "$SCR/b")
  awk -v n="$n" -v b="$b" -v m="$MODE" 'NR == int((n + 1) / 2) { printf "%-6s %-8s RSS median %.1f MB (children %.1f MB), %d assemblies\n", b, m, $2 / 1024, $3 / 1024, $4 }' "$SCR/b"
  awk -v b="$b" '$1 == b {print $2}' "$SCR/all" | sort -n | tr '\n' ' ' | sed 's/^/       RSS kB: /'; echo
  [ "${LIST:-}" = 1 ] && tr ',' ' ' < "$SCR/asm.$b" && echo
done
rm -rf "$SCR"
