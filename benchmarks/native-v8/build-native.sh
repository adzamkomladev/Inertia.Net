#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
cache=${V8_CACHE:-"$PWD/obj/v8"}
mkdir -p "$cache"
fetch() {
    local file="$cache/$1.zip"
    if [[ ! -f "$file" ]]; then
        curl -fsSL --retry 2 "https://proxy.golang.org/github.com/tommie/v8go$2.zip" -o "$file"
    fi
    echo "$3  $file" | sha256sum -c -
    unzip -oq "$file" -d "$cache"
}
fetch hdr /@v/v0.45.0 baf9dd8738667b45e2458108b1426c7afc6d51289ab452e53b0f64c594430fb5
fetch lib /deps/linux_amd64/@v/v0.0.0-20261205083016-084f8940f4f2 3275adc9e8dc761593628c7af7481bd2f59914b3dfae81fe0a5b8f613f2d6d15
d="$cache/github.com/tommie/v8go@v0.45.0/deps"
lib="$cache/github.com/tommie/v8go/deps/linux_amd64@v0.0.0-20261205083016-084f8940f4f2"
compile() {
  "${CXX:-clang++}" -O3 -std=c++20 -fno-rtti -nostdinc++ -nostdlib++ \
    -I"$d/include" -I"$d/include_libcxx" -I"$d/include_libcxxabi" \
    -D_LIBCPP_HARDENING_MODE=_LIBCPP_HARDENING_MODE_EXTENSIVE -DV8_COMPRESS_POINTERS \
    -DV8_31BIT_SMIS_ON_64BIT_ARCH -DV8_ENABLE_SANDBOX -DV8_CPPGC_MICROTASK_QUEUE \
    bridge.cc "$@"
}
compile -no-pie -Wl,--export-dynamic-symbol=bench_* -L"$lib" -Wl,--start-group -lv8-0 -lv8-1 -lv8-2 -lv8-3 -lc++-cr -lc++abi-cr \
    -lclang_rt.builtins-cr -Wl,--end-group -Wl,-z,defs -pthread -ldl -o bench-v8
mkdir -p obj
compile -DNATIVE_AOT -c -o obj/bridge.o
ld -r -o obj/embedded-v8.o obj/bridge.o -L"$lib" --start-group -lv8-0 -lv8-1 -lv8-2 -lv8-3 -lc++-cr -lc++abi-cr -lclang_rt.builtins-cr --end-group
