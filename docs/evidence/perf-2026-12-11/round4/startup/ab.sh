#!/usr/bin/env bash
# Interleaved A/B over builds: for each run, each build in turn runs startup.sh once (MODE, AT as in startup.sh).
# Prints min and median instructions:u and median wall ms per build.   usage: ab.sh RUNS MODE BUILD...   (builds are out/<name>)
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
RUNS=$1; MODE=$2; shift 2
SCR=$(mktemp -d)
for r in $(seq "$RUNS"); do
  for b in "$@"; do
    "$HERE/startup.sh" "$HERE/out/$b" 1 "$MODE" | awk -v b="$b" '/ run1 /{print b, $5, $7}' >> "$SCR/all"
  done
done
for b in "$@"; do
  awk -v b="$b" '$1 == b { print $2, $3 }' "$SCR/all" | sort -n > "$SCR/b"
  n=$(wc -l < "$SCR/b")
  min=$(head -1 "$SCR/b" | cut -d' ' -f1); med=$(sed -n "$(( (n + 1) / 2 ))p" "$SCR/b" | cut -d' ' -f1)
  wall=$(cut -d' ' -f2 "$SCR/b" | sort -n | sed -n "$(( (n + 1) / 2 ))p")
  printf '%-6s %-8s %s instr:u min %6.1fM median %6.1fM | wall median %s ms (n=%s)\n' "$b" "$MODE" "${AT:-first}" "$(echo "$min / 1000000" | bc -l)" "$(echo "$med / 1000000" | bc -l)" "$wall" "$n"
done
rm -rf "$SCR"
