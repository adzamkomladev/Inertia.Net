#!/usr/bin/env bash
# Startup cost of the round-4 startup app. For each run and mode (interleaved): user instructions of the whole process tree
# (perf stat inherits into threads and children, Node included) from exec to
#   AT=ready  the "PORT" line (host started), or
#   AT=first  the end of the first /users response (default),
# then SIGKILL of the app and its children (no shutdown work counted). Prints per run and min/median per mode, plus wall ms to that point.
# usage: startup.sh OUT_DIR RUNS MODE...      env: AT, EXTRA_ENV="K=V ..." (passed to the app), APP (default OUT_DIR/StartupApp)
set -u
OUT=$1; RUNS=$2; shift 2
APP=${APP:-$OUT/Inertia.Net.Benchmarks}
AT=${AT:-first}
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
SCR=$(mktemp -d)
declare -A ALL WALL
for r in $(seq "$RUNS"); do
  for mode in "$@"; do
    t0=$(date +%s%N)
    env ${EXTRA_ENV:-} perf stat -x, -e ${EVENT:-instructions:u} -o "$SCR/stat" -- "$APP" "$mode" > "$SCR/out" 2>"$SCR/err" &
    PS=$!
    for _ in $(seq 2000); do grep -q PORT "$SCR/out" && break; kill -0 $PS 2>/dev/null || break; sleep 0.01; done
    PORT=$(awk '/PORT/{print $2}' "$SCR/out")
    if [ "$AT" = first ]; then curl -s -o "$SCR/body" "http://127.0.0.1:$PORT/users"; fi
    t1=$(date +%s%N)
    P=$(pgrep -P $PS | head -1)
    KIDS=$(pgrep -P "$P")
    kill -KILL "$P" $KIDS 2>/dev/null; wait $PS
    n=$(awk -F, 'NF > 2 && $1 ~ /^[0-9.]+$/ {print $1; exit}' "$SCR/stat")
    ms=$(( (t1 - t0) / 1000000 ))
    echo "$mode run$r $AT instr:u $n wall_ms $ms"
    ALL[$mode]+="$n "; WALL[$mode]+="$ms "
  done
done
for mode in "$@"; do
  s=$(tr ' ' '\n' <<< "${ALL[$mode]}" | grep . | sort -n)
  w=$(tr ' ' '\n' <<< "${WALL[$mode]}" | grep . | sort -n)
  c=$(wc -l <<< "$s")
  echo "SUMMARY $mode $AT instr:u min $(head -1 <<< "$s") median $(sed -n "$(( (c + 1) / 2 ))p" <<< "$s") max $(tail -1 <<< "$s") | wall ms median $(sed -n "$(( (c + 1) / 2 ))p" <<< "$w")"
done
rm -rf "$SCR"
