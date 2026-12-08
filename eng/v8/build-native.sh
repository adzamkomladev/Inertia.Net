#!/usr/bin/env bash
set -euo pipefail

if [[ $(uname -s)-$(uname -m) != Linux-x86_64 ]]; then
  echo "The V8 preview build requires Linux x64 and glibc." >&2
  exit 1
fi

repo=$(cd "$(dirname "$0")/../.." && pwd)
out="$repo/artifacts/native/linux-x64"
cache="$(realpath -m "${INERTIA_V8_CACHE:-$repo/artifacts/v8-build-cache}")"
compiler="${CXX:-clang++-22}"
cd "$repo"
compiler=$(command -v "$compiler")
mkdir -p "$out" "$cache"
work=$(mktemp -d "$cache/build.XXXXXX")
trap 'rm -rf -- "$work"' EXIT
export CARGO_HOME="$cache/cargo"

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
archive="librusty_v8_release_x86_64-unknown-linux-gnu.a.gz"
cached_archive="v$version-$archive"
archive_url="https://github.com/denoland/rusty_v8/releases/download/v$version/$archive"
source_url="https://static.crates.io/crates/v8/v8-$version.crate"
icu_version=0.78.0
icu_url="https://static.crates.io/crates/deno_core_icudata/deno_core_icudata-$icu_version.crate"
fetch "$cached_archive" c5182b69b5530da17d086a99deb595509af439cc26cc3612713087ebd75b7894 "$archive_url"
fetch "v8-$version.crate" 9d75077d9df3edb43e4826380649c15c228af8f3d4b4fa1f9565341e8bff6d0f "$source_url"
fetch "deno_core_icudata-$icu_version.crate" b963d2d79672b4c379e4511acccd27bb35b4c1b32a93f596d52ff14a064293bc "$icu_url"

cd "$work"
tar xf "$cache/v8-$version.crate"
tar xf "$cache/deno_core_icudata-$icu_version.crate"
gzip -dc "$cache/$cached_archive" > librusty_v8.a
v8="$work/v8-$version"
icu="$work/deno_core_icudata-$icu_version"
cp "$icu/src/icudtl.dat" icudtl.dat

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

flags=()
if [[ "${INERTIA_V8_PUMP_FOREGROUND:-0}" == 1 ]]; then
  flags+=(-DINERTIA_V8_PUMP_FOREGROUND)
fi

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
diff -u <(printf '%s\n' iv8_abi_version iv8_console_enable iv8_console_read iv8_create iv8_free iv8_interrupt iv8_load iv8_render iv8_version) \
  <(nm -D --defined-only libinertia_v8.so | awk '{print $NF}' | LC_ALL=C sort)
python3 "$repo/eng/v8/verify-native.py" libinertia_v8.so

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

install -m 0755 libinertia_v8.so "$out/libinertia_v8.so"
install -m 0644 inertia_v8_notices.txt "$out/inertia_v8_notices.txt"
du -b "$out/libinertia_v8.so"
sha256sum "$out/libinertia_v8.so"
