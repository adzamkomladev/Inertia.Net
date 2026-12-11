#!/usr/bin/env bash
# Runtime knobs, interleaved: min/median instructions:u to the first response per knob set, for one build and mode.
# usage: knobs.sh RUNS BUILD MODE
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
RUNS=$1; B=$2; MODE=$3
KNOBS=("none=" "TieredPGO=0:DOTNET_TieredPGO=0" "QJFL=0:DOTNET_TC_QuickJitForLoops=0" "OSR-off:DOTNET_TC_OnStackReplacement=0"
       "TC=0:DOTNET_TieredCompilation=0" "R2R=0:DOTNET_ReadyToRun=0" "WXE=0:DOTNET_EnableWriteXorExecute=0" "TPGO0+WXE0:DOTNET_TieredPGO=0 DOTNET_EnableWriteXorExecute=0"
       "gcServer=0:DOTNET_gcServer=0")
SCR=$(mktemp -d)
for r in $(seq "$RUNS"); do
  for k in "${KNOBS[@]}"; do
    name=${k%%:*}; name=${name%%=}; envs=${k#*:}; [ "$envs" = "$k" ] && envs=""
    EXTRA_ENV="$envs" "$HERE/startup.sh" "$HERE/out/$B" 1 "$MODE" | awk -v n="$name" '/ run1 /{print n, $5, $7}' >> "$SCR/all"
  done
done
for k in "${KNOBS[@]}"; do
  name=${k%%:*}; name=${name%%=}
  awk -v n="$name" '$1 == n {print $2, $3}' "$SCR/all" | sort -n > "$SCR/b"; c=$(wc -l < "$SCR/b")
  printf '%-12s %-9s %-8s min %7.1fM median %7.1fM wall median %s ms\n' "$name" "$B" "$MODE" \
    "$(head -1 "$SCR/b" | awk '{print $1/1e6}')" "$(sed -n "$(( (c + 1) / 2 ))p" "$SCR/b" | awk '{print $1/1e6}')" "$(cut -d' ' -f2 "$SCR/b" | sort -n | sed -n "$(( (c + 1) / 2 ))p")"
done
rm -rf "$SCR"
