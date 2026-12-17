#!/usr/bin/env bash
# Builds the QuickJS bridge library for Inertia.Net.Ssr.QuickJs from pinned, checksummed sources.
#
#   eng/quickjs/build-native.sh <rid> [--pgo] [--flavor bellard|ng]
#
# <rid>: linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64 (built on a machine of that RID), osx-arm64 (on macOS) or win-x64
# (cross-compiled on Linux with MinGW-w64). --pgo (Linux only) trains a profiled build on the test fixtures and rebuilds with the
# profile. --flavor ng builds quickjs-ng v0.18.0 instead of Bellard's QuickJS 2026-06-04.
# Output: artifacts/native/<rid>/ (libinertia_quickjs.so, libinertia_quickjs.dylib or inertia_quickjs.dll). Except for win-x64, the
# library is then smoke-tested: the fixture bundles render each fixture page and must match its golden HTML. The engine's license is
# copied next to it. Build glibc libraries on the oldest glibc to support (CI: AlmaLinux 8, glibc 2.28): they need its version or later.
# Only the downloaded tarballs are kept (artifacts/quickjs-src); every build checks the tarball's SHA-256 and extracts it afresh, so a
# stale or tampered source tree is never compiled.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
here="$root/eng/quickjs"
fixtures="$root/tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures"

rid="${1:-}"; shift || true
pgo=0; flavor=bellard
while [ $# -gt 0 ]; do
  case "$1" in
    --pgo) pgo=1 ;;
    --flavor) flavor="$2"; shift ;;
    *) echo "unknown option $1" >&2; exit 2 ;;
  esac
  shift
done

case "$rid" in
  linux-x64|linux-arm64|linux-musl-x64|linux-musl-arm64) cc="${CC:-gcc}"; lib=libinertia_quickjs.so; os=linux ;;
  osx-arm64) cc="${CC:-clang}"; lib=libinertia_quickjs.dylib; os=osx ;;
  win-x64) cc="${CC:-x86_64-w64-mingw32-gcc}"; lib=inertia_quickjs.dll; os=win ;;
  *) echo "usage: $0 <linux-x64|linux-arm64|linux-musl-x64|linux-musl-arm64|osx-arm64|win-x64> [--pgo] [--flavor bellard|ng]" >&2; exit 2 ;;
esac
[ "$pgo" = 0 ] || [ "$os" = linux ] || { echo "--pgo is only supported on Linux" >&2; exit 2; }

src="$root/artifacts/quickjs-src"; work="$root/artifacts/quickjs-build/$rid"; out="$root/artifacts/native/$rid"
mkdir -p "$src" "$out"
rm -rf "$work"; mkdir -p "$work"

sha256() { if command -v sha256sum >/dev/null; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi; }
fetch() { # url file sha256
  if [ ! -f "$src/$2" ]; then curl -fsSL --retry 3 "$1" -o "$src/$2.part"; mv "$src/$2.part" "$src/$2"; fi
  [ "$(sha256 "$src/$2")" = "$3" ] || { echo "checksum mismatch for $2" >&2; rm -f "$src/$2"; exit 1; }
}
if [ "$flavor" = bellard ]; then
  version=2026-06-04; q="$work/quickjs-$version"
  fetch "https://bellard.org/quickjs/quickjs-$version.tar.xz" "quickjs-$version.tar.xz" b376e839b322978313d929fd20663b11ba58b75df5a46c126dd19ea2fa70ad2a
  tar -xJf "$src/quickjs-$version.tar.xz" -C "$work"
  sources=("$q/quickjs.c" "$q/dtoa.c" "$q/libregexp.c" "$q/libunicode.c" "$q/cutils.c")
  defines=(-fwrapv -D_GNU_SOURCE "-DCONFIG_VERSION=\"$version\"" -I "$q")
elif [ "$flavor" = ng ]; then
  version=0.18.0; q="$work/quickjs-$version"
  fetch "https://github.com/quickjs-ng/quickjs/archive/refs/tags/v$version.tar.gz" "quickjs-ng-$version.tar.gz" 28bcd89aa3683fd2a946537e5ce3f11cc46b5cbf3383c7561aaef3df5ff9f1dd
  tar -xzf "$src/quickjs-ng-$version.tar.gz" -C "$work"
  sources=("$q/quickjs.c" "$q/dtoa.c" "$q/libregexp.c" "$q/libunicode.c")
  defines=(-funsigned-char -D_GNU_SOURCE -DQUICKJS_NG_BUILD -I "$q")
else
  echo "unknown flavor $flavor" >&2; exit 2
fi

cflags=(-O3 -fvisibility=hidden "${defines[@]}")
# Hardening: stack protector and fortified libc calls where the C library provides them, full RELRO on ELF, and ASLR and DEP on Windows.
hardening=(-fstack-protector-strong -U_FORTIFY_SOURCE -D_FORTIFY_SOURCE=2)
case "$os" in
  linux) cflags+=(-fPIC "${hardening[@]}"); ldflags=(-shared -Wl,-z,noexecstack -Wl,-z,relro,-z,now -Wl,--no-undefined -s -lm -lpthread) ;;
  osx) cflags+=(-fPIC "${hardening[@]}"); ldflags=(-dynamiclib -install_name "@rpath/$lib" -Wl,-dead_strip) ;;
  win) ldflags=(-shared -static -static-libgcc -s -Wl,--dynamicbase,--nxcompat,--high-entropy-va -Wl,-Bstatic -lpthread) ;;
esac

# Each source to its own object in $work, so a profiled build's .gcda files land next to its objects.
compile() { # extra flags...
  local file objs=()
  for file in "$here/bridge.c" "${sources[@]}"; do
    "$cc" "${cflags[@]}" "$@" -c "$file" -o "$work/$(basename "$file" .c).o"
    objs+=("$work/$(basename "$file" .c).o")
  done
  "$cc" "$@" "${objs[@]}" "${ldflags[@]}" -o "$out/$lib"
}

# Renders every fixture page with every fixture bundle through the built library; $1 renders per page.
train() {
  local exe="$work/train" fw pages=()
  "$cc" -O2 "$here/train.c" -L "$out" -linertia_quickjs -Wl,-rpath,"$out" -o "$exe"
  for fw in react vue svelte; do
    pages=()
    for page in home todos-25 todos-100; do pages+=("$fixtures/pages/$page.json" "$fixtures/$fw/$page.html"); done
    "$exe" "$fixtures/$fw/embedded.js" renderInertiaPageRaw "$1" "${pages[@]}"
  done
}

if [ "$pgo" = 1 ]; then
  compile -fprofile-generate -fprofile-update=single
  train 200
  ls "$work"/*.gcda >/dev/null 2>&1 || { echo "pgo: the training run wrote no profile" >&2; exit 1; }
  compile -fprofile-use -fprofile-correction -Wno-missing-profile
else
  compile
fi

[ "$os" = win ] || train 3 # repeated renders on one context must match too
cp "$q/LICENSE" "$out/QUICKJS-LICENSE.txt"
echo "built $out/$lib ($flavor $version, $cc, pgo=$pgo)"
