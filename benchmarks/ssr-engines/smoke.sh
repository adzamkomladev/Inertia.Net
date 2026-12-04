#!/usr/bin/env bash
# ~1-2 minutes: every engine/variant renders every page (init + one render + parity vs the Node golden output), then a short
# multi-thread / multi-instance / direct / cold run each. Exits non-zero on the first failure. Output: .build/smoke.jsonl.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; cd "$here"
H=(dotnet "$here/harness/bin/Release/net10.0/linux-x64/SsrEngines.dll")
out="$here/.build/smoke.jsonl"; : > "$out"; : > "$here/.build/smoke.log"
frameworks="${FRAMEWORKS:-$(for f in react vue svelte; do [ -f "dist/$f/embedded.js" ] && [ -d "pages/golden/$f" ] && printf "%s " $f; done; true)}"
pages="home todos-10 todos-25 todos-100"
step() {
  local args="$*"; printf '%-100s' "${args#*SsrEngines.dll }" >&2
  "$@" 2>>"$here/.build/smoke.log" | grep '^{' | tee -a "$out" | python3 -c "import json,sys; r=json.loads(sys.stdin.read()); print(' ok  first render', r.get('first_render_ms', r.get('first_render_ms_median')), 'ms', r.get('out_bytes', ''), r.get('sha256', '')[:12], r.get('growth_bytes_per_render', ''), file=sys.stderr)"
}
for f in $frameworks; do
  for p in $pages; do
    for ev in "quickjs reuse" "quickjs fresh-bytecode" "quickjs fresh-source" "quickjs-ng reuse" "quickjs-ng fresh-bytecode" \
              "quickjs-ng fresh-source" "jint reuse" "jint fresh" "v8 reuse" "v8 fresh" "sidecar node" "sidecar bun"; do
      set -- $ev
      step "${H[@]}" first --framework "$f" --engine "$1" --variant "$2" --page "$p" --tag smoke
    done
    step node direct.mjs --framework "$f" --page "$p" --warmup 0 --measure 0.2 --tag smoke
    step bun direct.mjs --framework "$f" --page "$p" --warmup 0 --measure 0.2 --tag smoke
  done
  step "${H[@]}" run --framework "$f" --engine quickjs --variant reuse --page todos-25 --threads 2 --warmup 0.2 --measure 0.5 --tag smoke
  step "${H[@]}" run --framework "$f" --engine sidecar --variant node --instances 2 --page todos-25 --threads 2 --warmup 0.2 --measure 0.5 --tag smoke
  step node direct.mjs --framework "$f" --page todos-25 --threads 2 --warmup 0.2 --measure 0.5 --tag smoke
  step "${H[@]}" cold --framework "$f" --engine quickjs-ng --variant reuse --page home --samples 1 --tag smoke
  step "${H[@]}" leak --framework "$f" --engine quickjs --variant reuse --page home --checkpoints 100,200 --tag smoke
done
# Tuning knobs (run-tuning.sh): every native build, the GC settings and --raw-output, one render each.
for lib in native/out/libqjs-*.so; do
  case "$lib" in *-ng*) e=quickjs-ng ;; *) e=quickjs ;; esac
  step "${H[@]}" first --engine "$e" --variant reuse --page todos-25 --lib "$(basename "$lib")" --tag smoke
done
step "${H[@]}" run --engine quickjs --variant reuse --page todos-25 --gc-threshold -1 --gc-every 5 --warmup 0.2 --measure 0.5 --tag smoke
step "${H[@]}" run --engine quickjs --variant reuse --page todos-25 --gc-threshold 8388608 --raw-output 1 --warmup 0.2 --measure 0.5 --tag smoke
step "${H[@]}" first --engine v8 --variant reuse --page todos-25 --raw-output 1 --tag smoke
step "${H[@]}" first --engine jint --variant reuse --page home --raw-output 1 --tag smoke
python3 summarize.py "$out" > "$here/.build/smoke.md"
echo "smoke ok: $(grep -c . "$out") lines in $out, tables in .build/smoke.md" >&2
