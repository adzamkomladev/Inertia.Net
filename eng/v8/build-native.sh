#!/usr/bin/env bash
set -euo pipefail

# Usage: build-native.sh [linux-x64|win-x64|win-arm64]. Windows builds run in Git Bash with LLVM 22 (clang-cl, lld-link) and
# the Visual Studio C++ tools and Windows SDK, which clang-cl and lld-link find on their own.
rid=${1:-linux-x64}
case "$rid-$(uname -s)" in
  linux-x64-Linux) [[ $(uname -m) == x86_64 ]] || { echo "The linux-x64 build requires Linux x64 and glibc." >&2; exit 1; } ;;
  win-x64-MINGW* | win-x64-MSYS*) triple=x86_64-pc-windows-msvc ;;
  win-arm64-MINGW* | win-arm64-MSYS*) triple=aarch64-pc-windows-msvc ;;
  *) echo "Unsupported V8 build $rid on $(uname -s): build linux-x64 on Linux, win-x64 or win-arm64 on Windows." >&2; exit 1 ;;
esac

repo=$(cd "$(dirname "$0")/../.." && pwd)
out="$repo/artifacts/native/$rid"
cache="$(realpath -m "${INERTIA_V8_CACHE:-$repo/artifacts/v8-build-cache}")"
cd "$repo"
mkdir -p "$out" "$cache"
work=$(mktemp -d "$cache/build.XXXXXX")
trap 'rm -rf -- "$work"' EXIT
export CARGO_HOME="$cache/cargo"
exports=(iv8_abi_version iv8_code_cache iv8_console_enable iv8_console_read iv8_create iv8_free iv8_interrupt iv8_load iv8_render iv8_version)

fetch() {
  local name=$1 sha=$2 url=$3
  if [[ ! -f "$cache/$name" ]]; then
    curl -fsSL --retry 3 --connect-timeout 20 --max-time 180 "$url" -o "$work/$name"
    echo "$sha  $work/$name" | sha256sum -c -
    mv "$work/$name" "$cache/$name"
  fi
  echo "$sha  $cache/$name" | sha256sum -c -
}

version=158.1.0
case "$rid" in
  linux-x64) archive=librusty_v8_release_x86_64-unknown-linux-gnu.a.gz
             archive_sha=c5182b69b5530da17d086a99deb595509af439cc26cc3612713087ebd75b7894 ;;
  win-x64) archive=rusty_v8_release_x86_64-pc-windows-msvc.lib.gz
           archive_sha=6eda664328789d105601de0388a136ab603c291a1ae2b77e6be99faae0b71745 ;;
  win-arm64) archive=rusty_v8_release_aarch64-pc-windows-msvc.lib.gz
             archive_sha=3a16e7a71e5dc109ed8717370cb75b5d4867664892fae5ed04dfd09da76c98eb ;;
esac
cached_archive="v$version-$archive"
archive_url="https://github.com/denoland/rusty_v8/releases/download/v$version/$archive"
source_url="https://static.crates.io/crates/v8/v8-$version.crate"
icu_version=0.78.0
icu_url="https://static.crates.io/crates/deno_core_icudata/deno_core_icudata-$icu_version.crate"
fetch "$cached_archive" "$archive_sha" "$archive_url"
fetch "v8-$version.crate" 9d75077d9df3edb43e4826380649c15c228af8f3d4b4fa1f9565341e8bff6d0f "$source_url"
fetch "deno_core_icudata-$icu_version.crate" b963d2d79672b4c379e4511acccd27bb35b4c1b32a93f596d52ff14a064293bc "$icu_url"

cd "$work"
tar xf "$cache/v8-$version.crate"
tar xf "$cache/deno_core_icudata-$icu_version.crate"
v8="$work/v8-$version"
icu="$work/deno_core_icudata-$icu_version"
cp "$icu/src/icudtl.dat" icudtl.dat

flags=()
if [[ "${INERTIA_V8_PUMP_FOREGROUND:-0}" == 1 ]]; then
  flags+=(-DINERTIA_V8_PUMP_FOREGROUND)
fi

build_linux() {
  local compiler
  compiler=$(command -v "${CXX:-clang++-22}")
  gzip -dc "$cache/$cached_archive" > librusty_v8.a

  # The data is part of the shared object, so Intl does not depend on the process
  # working directory or a separately copied system ICU file.
  cat > icu.S <<'EOF'
.section .rodata
.p2align 4
.globl iv8_icu_data
.hidden iv8_icu_data
.type iv8_icu_data,@object
iv8_icu_data:
.incbin "icudtl.dat"
.size iv8_icu_data, . - iv8_icu_data
.section .note.GNU-stack,"",@progbits
EOF

  # Rusty V8 leaves the Temporal C symbols in its pinned Cargo dependency.
  cargo +1.91.0 build --release --locked --manifest-path "$repo/eng/v8/temporal/Cargo.toml" \
    --target-dir "$work/temporal"

  "$compiler" --version
  "$compiler" -O2 -fPIC -shared -std=c++20 -fno-rtti -nostdinc++ -nostdlib++ \
    -D_LIBCPP_HARDENING_MODE=_LIBCPP_HARDENING_MODE_EXTENSIVE \
    -isystem "$v8/v8/include" -isystem "$v8/buildtools/third_party/libc++" \
    -isystem "$v8/third_party/libc++/src/include" -isystem "$v8/third_party/libc++abi/src/include" \
    -isystem "$v8/third_party/icu/source/common" \
    "${flags[@]}" "$repo/eng/v8/bridge.cc" icu.S librusty_v8.a \
    "$work/temporal/release/libinertia_v8_temporal.a" \
    -Wl,-soname,libinertia_v8.so,-z,defs,-z,relro,-z,now,--version-script="$repo/eng/v8/exports.map" \
    -pthread -ldl -o libinertia_v8.so

  readelf -d libinertia_v8.so
  readelf --dynamic libinertia_v8.so | grep -F '(SONAME)' | grep -F '[libinertia_v8.so]'
  strip --strip-unneeded libinertia_v8.so
  diff -u <(printf '%s\n' "${exports[@]}") \
    <(nm -D --defined-only libinertia_v8.so | awk '{print $NF}' | LC_ALL=C sort)
}

build_windows() {
  # MSYS would rewrite dash options and POSIX paths for native tools: pass them Windows paths instead.
  export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' CARGO_HOME
  CARGO_HOME=$(cygpath -m "$CARGO_HOME")
  local llvm="${LLVM_BIN:-C:/Program Files/LLVM/bin}" src temporal
  src=$(cygpath -m "$v8")
  temporal=$(cygpath -m "$work/temporal")
  gzip -dc "$cache/$cached_archive" > rusty_v8.lib

  # COFF has no hidden visibility: the .def file decides what the DLL exports.
  cat > icu.S <<'EOF'
.section .rdata,"dr"
.p2align 4
.globl iv8_icu_data
iv8_icu_data:
.incbin "icudtl.dat"
EOF
  { echo "LIBRARY inertia_v8"; echo "EXPORTS"; printf '  %s\n' "${exports[@]}"; } > exports.def

  rustup target add --toolchain 1.91.0 "$triple"
  cargo +1.91.0 build --release --locked --manifest-path "$(cygpath -m "$repo/eng/v8/temporal/Cargo.toml")" \
    --target "$triple" --target-dir "$temporal"

  "$llvm/clang-cl.exe" --version
  "$llvm/clang.exe" --target="$triple" -c icu.S -o icu.obj
  # The archive carries Chromium's libc++ (Windows uses the MSVC C++ ABI, so no libc++abi) built for the dynamic CRT.
  "$llvm/clang-cl.exe" --target="$triple" -c -O2 -std:c++20 -GR- -EHsc -MD -DNOMINMAX \
    -D_LIBCPP_HARDENING_MODE=_LIBCPP_HARDENING_MODE_EXTENSIVE -D_LIBCPP_DISABLE_VISIBILITY_ANNOTATIONS \
    -I"$src/v8/include" -I"$src/buildtools/third_party/libc++" -I"$src/third_party/libc++/src/include" \
    -I"$src/third_party/icu/source/common" \
    "${flags[@]}" "$(cygpath -m "$repo/eng/v8/bridge.cc")" -Fobridge.obj
  "$llvm/lld-link.exe" -dll -out:inertia_v8.dll -def:exports.def -opt:ref -opt:icf -release \
    bridge.obj icu.obj rusty_v8.lib "$temporal/$triple/release/inertia_v8_temporal.lib" \
    winmm.lib dbghelp.lib msvcprt.lib advapi32.lib bcrypt.lib kernel32.lib ntdll.lib userenv.lib ws2_32.lib

  "$llvm/llvm-readobj.exe" --coff-imports inertia_v8.dll | sed -n 's/^ *Name: \(.*\.dll\)$/imports \1/Ip'
  # Chromium's V8 objects also dllexport its crash-report hook for unwinding through generated code.
  diff -u <(printf '%s\n' CrashForExceptionInNonABICompliantCodeRange "${exports[@]}") \
    <("$llvm/llvm-readobj.exe" --coff-exports inertia_v8.dll | sed -n 's/^ *Name: //p' | LC_ALL=C sort)
  unset MSYS_NO_PATHCONV MSYS2_ARG_CONV_EXCL
}

if [[ $rid == linux-x64 ]]; then
  library=libinertia_v8.so python=python3
  build_linux
else
  # python3 can be the Microsoft Store stub on Windows.
  library=inertia_v8.dll python=python
  build_windows
fi
"$python" "$repo/eng/v8/verify-native.py" "$library"

# Preserve notices from the pinned source distribution. Include a source
# manifest so a package consumer can trace the binary back to its inputs.
{
  printf '%s\n' "Inertia.Net V8 native dependency notices" "" \
    "Rusty V8 release $version ($archive_url)" \
    "Sources and build configuration $source_url" "ICU data $icu_url"
  cat "$repo/eng/v8/THIRD-PARTY-NOTICES.txt"
  for root in "$v8" "$icu"; do
    (
      cd "$root"
      while IFS= read -r -d '' license; do
        printf '\n--- %s/%s ---\n' "${root##*/}" "${license#./}"
        cat "$license"
        printf '\n'
      done < <(find . -type f \( -iname 'license' -o -iname 'license.*' -o \
               -iname 'licence*' -o -iname 'copying*' -o -iname 'notice' -o -iname 'notice.*' \) -print0 | LC_ALL=C sort -z)
    )
  done
  while IFS= read -r -d '' license; do
    printf '\n--- %s ---\n' "${license#"$CARGO_HOME"/registry/src/*/}"
    cat "$license"
    printf '\n'
  done < <(find "$CARGO_HOME/registry/src" -type f \( -iname 'license' -o -iname 'license.*' -o -iname 'license-*' -o -iname 'copying*' \) -print0 | LC_ALL=C sort -z)
} > inertia_v8_notices.txt

install -m 0755 "$library" "$out/$library"
install -m 0644 inertia_v8_notices.txt "$out/inertia_v8_notices.txt"
du -b "$out/$library"
sha256sum "$out/$library"
