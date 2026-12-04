#!/usr/bin/env bash
# QuickJS tuning sweep (≈7 min): React todos-25 and todos-100, `reuse`, 1 thread, REPEATS interleaved (forward, reverse,
# forward). Covers each native build (build-native.sh, plus `build-native.sh pgo` if built), the GC knobs on the -O2 baseline,
# the JSON-envelope cost (--raw-output), then the best build combined with the best GC setting.
# Writes results/tuning-<UTC>.jsonl/.log/.md. Each config's name is its --tag.
#   TUNING_CPUS (default 2-3), WARMUP / MEASURE (1 / 3), REPEATS (3), PAGES ("todos-25 todos-100")
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; cd "$here"
TUNING_CPUS="${TUNING_CPUS:-2-3}"; WARMUP="${WARMUP:-1}"; MEASURE="${MEASURE:-3}"; REPEATS="${REPEATS:-3}"; PAGES="${PAGES:-todos-25 todos-100}"
dll="$here/harness/bin/Release/net10.0/linux-x64/SsrEngines.dll"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p results
out="results/tuning-$stamp.jsonl"; log="results/tuning-$stamp.log"

# "<tag>|<engine>|<extra args>"; builds that were not built are skipped.
configs=()
for lib in libqjs-bellard.so libqjs-bellard-gcc-O3.so libqjs-bellard-clang-O3.so libqjs-bellard-gcc-O3-flto.so \
           libqjs-bellard-gcc-O3-native.so libqjs-bellard-gcc-O3-pgo.so; do
  [ -f "native/out/$lib" ] && configs+=("build:${lib#libqjs-}|quickjs|--lib $lib") || echo "skip $lib (not built)" >&2
done
for lib in libqjs-ng.so libqjs-ng-gcc-O3.so libqjs-ng-gcc-O3-pgo.so; do
  [ -f "native/out/$lib" ] && configs+=("build:${lib#libqjs-}|quickjs-ng|--lib $lib") || echo "skip $lib (not built)" >&2
done
gcs=("gc:8MiB|--gc-threshold 8388608" "gc:64MiB|--gc-threshold 67108864" "gc:off+every1|--gc-threshold -1 --gc-every 1"
     "gc:off+every50|--gc-threshold -1 --gc-every 50")
for g in "${gcs[@]}"; do configs+=("${g%%|*}|quickjs|${g#*|}"); done
configs+=("raw-output|quickjs|--raw-output 1")

failed=0
run() { # tag engine page args...
  local tag=$1 engine=$2 page=$3; shift 3
  # shellcheck disable=SC2068
  if ! taskset -c "$TUNING_CPUS" dotnet "$dll" run --engine "$engine" --variant reuse --page "$page" --threads 1 \
      --warmup "$WARMUP" --measure "$MEASURE" --tag "$tag" $@ 2>>"$log" | grep '^{' >> "$out"; then
    failed=$((failed + 1)); echo "FAILED: $tag $page" | tee -a "$log" >&2
  fi
}

cells=()
for p in $PAGES; do for c in "${configs[@]}"; do cells+=("$p|$c"); done; done
start=$(date +%s); n=0; total=$(( ${#cells[@]} * REPEATS ))
echo "tuning: ${#cells[@]} cells × $REPEATS repeats → $out" | tee -a "$log" >&2
for ((r = 1; r <= REPEATS; r++)); do
  if (( r % 2 == 1 )); then order=$(seq 0 $(( ${#cells[@]} - 1 ))); else order=$(seq $(( ${#cells[@]} - 1 )) -1 0); fi
  for i in $order; do
    n=$((n + 1)); IFS='|' read -r page tag engine args <<< "${cells[$i]}"
    printf '[%d/%d %ds] %s %s\n' "$n" "$total" $(( $(date +%s) - start )) "$page" "$tag" | tee -a "$log" >&2
    run "$tag" "$engine" "$page" $args
  done
done

# Best Bellard build and best GC setting: lowest geometric mean over pages of the median CPU µs per render.
read -r best_lib best_gc < <(python3 - "$out" <<'EOF'
import json, math, statistics, sys
from collections import defaultdict
cpu = defaultdict(lambda: defaultdict(list))
for line in open(sys.argv[1]):
    r = json.loads(line)
    if r.get("status") == "ok" and r["engine"] == "quickjs":
        cpu[r["tag"]][r["page"]].append(r["cpu_us_per_render"])
score = {t: math.exp(statistics.mean(math.log(statistics.median(v)) for v in pages.values())) for t, pages in cpu.items()}
builds = {t: s for t, s in score.items() if t.startswith("build:")}
gcs = {t: s for t, s in score.items() if t.startswith("gc:")}
base = score.get("build:bellard.so", float("inf"))
best_build = min(builds, key=builds.get)
best_gc = min(gcs, key=gcs.get) if gcs and min(gcs.values()) < base else "gc:default"
print("libqjs-" + best_build[len("build:"):], best_gc)
EOF
)
gc_args=""
for g in "${gcs[@]}"; do [ "${g%%|*}" = "$best_gc" ] && gc_args="${g#*|}"; done
echo "best build $best_lib, best GC $best_gc" | tee -a "$log" >&2
for ((r = 1; r <= REPEATS; r++)); do
  for p in $PAGES; do run "best:${best_lib#libqjs-}+$best_gc" quickjs "$p" --lib "$best_lib" $gc_args; done
done
python3 summarize.py "$out" > "results/tuning-$stamp.md"
echo "done in $(( $(date +%s) - start ))s, $failed failed; tables in results/tuning-$stamp.md" | tee -a "$log" >&2
exit $(( failed > 0 ))
