#!/usr/bin/env bash
# Full measurement matrix (≈29 min on 8 logical CPUs with the defaults: 315 runs ≈ 25 min, cold starts ≈ 1.5 min, leak check ≈ 2 min).
# Writes results/matrix-<UTC time>.jsonl (+ .log for
# stderr) and results/matrix-<UTC time>.md (summarize.py). Every cell runs REPEATS times in interleaved order: forward, reverse,
# forward... (A-B-C…C-B-A-A-B-C…). A failed cell is logged and skipped; the script exits non-zero at the end if any failed.
#
#   ENGINE_CPUS   CPUs for in-process runs (embedded engines, direct.mjs)       default 0-7
#   SIDECAR_CPUS  CPUs for the node/bun sidecar processes                        default 0-5
#   DRIVER_CPUS   CPUs for the .NET harness when it drives a sidecar over HTTP   default 6-7
#   WARMUP / MEASURE   seconds per cell                                          default 1 / 3
#   REPEATS       default 3;  COLD_SAMPLES  cold-start samples per repeat, default 3
#   PAGES         default "home todos-25 todos-100";  FRAMEWORKS  default "react" (also: vue svelte, see RUNBOOK.md)
#   NODE_ARGS     extra node arguments for the sidecar, e.g. "--max-semi-space-size=64" (default none)
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; cd "$here"
ENGINE_CPUS="${ENGINE_CPUS:-0-7}"; SIDECAR_CPUS="${SIDECAR_CPUS:-0-5}"; DRIVER_CPUS="${DRIVER_CPUS:-6-7}"
WARMUP="${WARMUP:-1}"; MEASURE="${MEASURE:-3}"; REPEATS="${REPEATS:-3}"; COLD_SAMPLES="${COLD_SAMPLES:-3}"
PAGES="${PAGES:-home todos-25 todos-100}"; FRAMEWORKS="${FRAMEWORKS:-react}"; NODE_ARGS="${NODE_ARGS:-}"
dll="$here/harness/bin/Release/net10.0/linux-x64/SsrEngines.dll"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"; mkdir -p results
out="results/matrix-$stamp.jsonl"; log="results/matrix-$stamp.log"

# One cell per entry: "<framework> <page> <kind> <args...>". kind: emb (in-process harness), side (sidecar), direct (direct.mjs).
cells=()
for f in $FRAMEWORKS; do for p in $PAGES; do
  for t in 1 8; do
    for ev in "quickjs reuse" "quickjs fresh-bytecode" "quickjs-ng reuse" "quickjs-ng fresh-bytecode" \
              "jint reuse" "jint fresh" "v8 reuse" "v8 fresh"; do
      set -- $ev; cells+=("$f $p emb --engine $1 --variant $2 --threads $t")
    done
    cells+=("$f $p side --engine sidecar --variant node --instances 1 --threads $t")
    cells+=("$f $p side --engine sidecar --variant node --instances 1 --threads $t --tag A/A")
    cells+=("$f $p side-spin0 --engine sidecar --variant node --instances 1 --threads $t --tag spin0")
    cells+=("$f $p side --engine sidecar --variant bun --instances 1 --threads $t")
    cells+=("$f $p direct node --threads $t")
    cells+=("$f $p direct bun --threads $t")
  done
  for t in 2 4; do cells+=("$f $p emb --engine quickjs --variant reuse --threads $t" "$f $p emb --engine quickjs-ng --variant reuse --threads $t"); done
  cells+=("$f $p emb --engine quickjs --variant fresh-source --threads 1" "$f $p emb --engine quickjs-ng --variant fresh-source --threads 1")
  cells+=("$f $p side --engine sidecar --variant node --instances 4 --threads 8")
done; done
colds=("quickjs reuse" "quickjs-ng reuse" "jint reuse" "v8 reuse" "sidecar node" "sidecar bun")

failed=0
run_cell() { # framework page kind args...
  local fw=$1 page=$2 kind=$3; shift 3
  case $kind in
    emb) taskset -c "$ENGINE_CPUS" dotnet "$dll" run --framework "$fw" --page "$page" --warmup "$WARMUP" --measure "$MEASURE" "$@" ;;
    side|side-spin0)
      # side-spin0: the same driver without thread-pool semaphore spinning (RUNBOOK.md, "Sidecar driver CPU").
      local env=(); [ "$kind" = side-spin0 ] && env=(DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0)
      local exe; exe=$(printf '%s\n' "$@" | sed -n '/--variant/{n;p}')
      local extra=""; [ "$exe" = node ] && extra="$NODE_ARGS"
      env "${env[@]}" taskset -c "$DRIVER_CPUS" dotnet "$dll" run --framework "$fw" --page "$page" --warmup "$WARMUP" --measure "$MEASURE" \
        --exe taskset --exe-args "-c $SIDECAR_CPUS $exe $extra" "$@" ;;
    direct) local rt=$1; shift
      taskset -c "$ENGINE_CPUS" "$rt" direct.mjs --framework "$fw" --page "$page" --warmup "$WARMUP" --measure "$MEASURE" "$@" ;;
  esac
}

start=$(date +%s); total=$(( ${#cells[@]} * REPEATS )); n=0
echo "matrix: ${#cells[@]} cells × $REPEATS repeats, warmup ${WARMUP}s measure ${MEASURE}s → $out" | tee -a "$log"
for ((r = 1; r <= REPEATS; r++)); do
  if (( r % 2 == 1 )); then order=$(seq 0 $(( ${#cells[@]} - 1 ))); else order=$(seq $(( ${#cells[@]} - 1 )) -1 0); fi
  for i in $order; do
    n=$((n + 1)); cell="${cells[$i]}"
    printf '[%d/%d %ds] r%d %s\n' "$n" "$total" $(( $(date +%s) - start )) "$r" "$cell" | tee -a "$log" >&2
    # shellcheck disable=SC2086
    if ! run_cell $cell 2>>"$log" | grep '^{' >> "$out"; then failed=$((failed + 1)); echo "FAILED: r$r $cell" | tee -a "$log" >&2; fi
  done
  for f in $FRAMEWORKS; do for ((c = 0; c < ${#colds[@]}; c++)); do
    (( r % 2 == 1 )) && ev="${colds[$c]}" || ev="${colds[$(( ${#colds[@]} - 1 - c ))]}"
    set -- $ev
    echo "cold r$r $f $ev" | tee -a "$log" >&2
    if ! taskset -c "$ENGINE_CPUS" dotnet "$dll" cold --framework "$f" --engine "$1" --variant "$2" --page todos-25 \
        --samples "$COLD_SAMPLES" 2>>"$log" | grep '^{' >> "$out"; then failed=$((failed + 1)); echo "FAILED: cold r$r $f $ev" | tee -a "$log" >&2; fi
  done; done
done
# Leak check, once: engine heap after 1k and 5k renders of todos-25 in reuse mode, for every built framework (not only
# $FRAMEWORKS), on Bellard QuickJS and quickjs-ng. A failure (e.g. the memory limit) is still a row with "status":"error".
for f in ${LEAK_FRAMEWORKS:-$(for f in react vue svelte; do [ -f "dist/$f/embedded.js" ] && [ -d "pages/golden/$f" ] && printf "%s " $f; done; true)}; do
  for e in quickjs quickjs-ng; do
    echo "leak $f $e" | tee -a "$log" >&2
    if ! taskset -c "$ENGINE_CPUS" dotnet "$dll" leak --framework "$f" --engine "$e" --variant reuse --page todos-25 \
        --checkpoints 1000,5000 2>>"$log" | grep '^{' >> "$out"; then failed=$((failed + 1)); echo "FAILED: leak $f $e" | tee -a "$log" >&2; fi
  done
done
python3 summarize.py "$out" > "results/matrix-$stamp.md"
echo "done in $(( $(date +%s) - start ))s, $failed failed; tables in results/matrix-$stamp.md" | tee -a "$log" >&2
exit $(( failed > 0 ))
