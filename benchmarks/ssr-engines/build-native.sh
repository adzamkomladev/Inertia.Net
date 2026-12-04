#!/usr/bin/env bash
# Builds the QuickJS bridge libraries into native/out/ from pinned, checksummed sources (downloaded into .build/).
#
#   ./build-native.sh          the baseline builds plus the compiler variants (in parallel, ~2 min on 8 CPUs)
#   ./build-native.sh pgo      profile-guided builds (needs the harness and dist/react built: trains on React todos-25 + todos-100)
#
# Outputs (pick one with `--lib <file name>`; the JSON line records it as extra.lib):
#   libqjs-bellard.so, libqjs-ng.so              gcc -O2 (the baseline; the defaults for --engine quickjs / quickjs-ng)
#   libqjs-<f>-gcc-O3.so                         gcc -O3
#   libqjs-bellard-clang-O3.so                   clang -O3
#   libqjs-bellard-gcc-O3-flto.so                gcc -O3 -flto
#   libqjs-bellard-gcc-O3-native.so              gcc -O3 -march=native: NOT PORTABLE, only valid on this CPU model
#   libqjs-<f>-gcc-O3-pgo.so                     gcc -O3, -fprofile-generate -> training run -> -fprofile-use  (pgo step)
# where <f> is bellard (QuickJS 2026-06-04) or ng (quickjs-ng v0.18.0).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; src="$here/.build/src"; out="$here/native/out"
mkdir -p "$src" "$out"
fetch() { # url file sha256
  [ -f "$src/$2" ] || curl -fsSL "$1" -o "$src/$2"
  echo "$3  $src/$2" | sha256sum -c --quiet
}
fetch https://bellard.org/quickjs/quickjs-2026-06-04.tar.xz quickjs-2026-06-04.tar.xz b376e839b322978313d929fd20663b11ba58b75df5a46c126dd19ea2fa70ad2a
fetch https://github.com/quickjs-ng/quickjs/archive/refs/tags/v0.18.0.tar.gz quickjs-ng-0.18.0.tar.gz 28bcd89aa3683fd2a946537e5ce3f11cc46b5cbf3383c7561aaef3df5ff9f1dd
[ -d "$src/quickjs-2026-06-04" ] || tar -xJf "$src/quickjs-2026-06-04.tar.xz" -C "$src"
[ -d "$src/quickjs-0.18.0" ] || tar -xzf "$src/quickjs-ng-0.18.0.tar.gz" -C "$src"

# Per-flavor sources and the defines its own Makefile/CMake uses.
sources() { # flavor
  if [ "$1" = bellard ]; then local q="$src/quickjs-2026-06-04"; echo "$q/quickjs.c $q/dtoa.c $q/libregexp.c $q/libunicode.c $q/cutils.c"
  else local q="$src/quickjs-0.18.0"; echo "$q/quickjs.c $q/dtoa.c $q/libregexp.c $q/libunicode.c"; fi
}
defines() { # flavor
  if [ "$1" = bellard ]; then echo "-fwrapv -D_GNU_SOURCE -DCONFIG_VERSION=\"2026-06-04\" -I $src/quickjs-2026-06-04"
  else echo "-funsigned-char -D_GNU_SOURCE -DQUICKJS_NG_BUILD -I $src/quickjs-0.18.0"; fi
}
build() { # flavor compiler output flags...
  local f=$1 cc=$2 lib=$3; shift 3
  # shellcheck disable=SC2046
  "$cc" "$@" -fPIC -shared $(defines "$f") "$here/native/bridge.c" $(sources "$f") -lm -lpthread -o "$out/$lib"
  echo "built $lib ($cc $*)"
}

# PGO: compile each file to a fixed object path (so the .gcda files land next to it and -fprofile-use finds them), train, rebuild.
pgo() { # flavor
  local f=$1 dir="$here/.build/pgo/$1" dll="$here/harness/bin/Release/net10.0/linux-x64/SsrEngines.dll" engine
  [ "$f" = bellard ] && engine=quickjs || engine=quickjs-ng
  [ -f "$dll" ] && [ -f "$here/dist/react/embedded.js" ] || { echo "pgo needs the harness and dist/react built first" >&2; exit 1; }
  rm -rf "$dir"; mkdir -p "$dir"
  compile() { # phase-flags...
    local objs=() file
    for file in "$here/native/bridge.c" $(sources "$f"); do
      # shellcheck disable=SC2046
      gcc -O3 "$@" -fPIC $(defines "$f") -c "$file" -o "$dir/$(basename "$file" .c).o"; objs+=("$dir/$(basename "$file" .c).o")
    done
    gcc -O3 "$@" -shared "${objs[@]}" -lm -lpthread -o "$dir/lib.so"
  }
  compile -fprofile-generate -fprofile-update=single
  for page in todos-25 todos-100; do
    dotnet "$dll" run --engine "$engine" --variant reuse --lib "$dir/lib.so" --page "$page" --warmup 0 --measure 10 --tag pgo-train >/dev/null
  done
  ls "$dir"/*.gcda >/dev/null || { echo "pgo: training wrote no .gcda profile" >&2; exit 1; }
  compile -fprofile-use -fprofile-correction -Wno-missing-profile
  cp "$dir/lib.so" "$out/libqjs-$f-gcc-O3-pgo.so"
  echo "built libqjs-$f-gcc-O3-pgo.so (gcc -O3 -fprofile-use, trained on React todos-25 + todos-100 for 20 s)"
}

if [ "${1:-}" = pgo ]; then
  pgo bellard
  pgo ng
else
  build bellard gcc libqjs-bellard.so -O2 &
  build ng gcc libqjs-ng.so -O2 &
  build bellard gcc libqjs-bellard-gcc-O3.so -O3 &
  build ng gcc libqjs-ng-gcc-O3.so -O3 &
  build bellard clang libqjs-bellard-clang-O3.so -O3 -Wno-everything &
  build bellard gcc libqjs-bellard-gcc-O3-flto.so -O3 -flto=auto &
  build bellard gcc libqjs-bellard-gcc-O3-native.so -O3 -march=native &
  failed=0; for job in $(jobs -p); do wait "$job" || failed=1; done
  [ "$failed" = 0 ] || { echo "a native build failed" >&2; exit 1; }
fi
ls -la "$out"
