#!/usr/bin/env bash
# Main-thread user instructions per phase (PHASES=1), min over RUNS fresh processes, for one mode and PROBE step list.
# usage: phases.sh OUT_DIR RUNS MODE [PROBE_STEPS]
set -u
OUT=$1; RUNS=$2; MODE=$3; PROBE=${4:-}
export DOTNET_ROOT=${DOTNET_ROOT:-/root/.dotnet}
SCR=$(mktemp -d)
for r in $(seq "$RUNS"); do
  PHASES=1 PROBE=$PROBE env ${EXTRA_ENV:-} "$OUT/Inertia.Net.Benchmarks" "$MODE" > "$SCR/out" 2>"$SCR/err" &
  P=$!
  for _ in $(seq 3000); do grep -q PORT "$SCR/out" && break; kill -0 $P 2>/dev/null || break; sleep 0.01; done
  KIDS=$(pgrep -P $P); kill -KILL $P $KIDS 2>/dev/null; wait $P 2>/dev/null
  grep PHASE "$SCR/err" >> "$SCR/all"
done
awk '{ if (!($2 in min) || $3 < min[$2]) min[$2] = $3; if (!($2 in order)) { order[$2] = n++; names[n-1] = $2 } }
     END { for (i = 0; i < n; i++) { printf "%-14s %8.1fM\n", names[i], min[names[i]] / 1e6; t += min[names[i]] } printf "%-14s %8.1fM\n", "sum", t / 1e6 }' "$SCR/all"
rm -rf "$SCR"
