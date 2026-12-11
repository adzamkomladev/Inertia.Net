#!/usr/bin/env bash
# Build the benchmark project (Release, net10.0) and snapshot its output: snap.sh NAME [patch...]
# Applies each patch to the worktree, builds, copies bin to $SCR/bins/NAME, then reverts the patches.
set -eu
SCR=${SCR:-$PWD/scratch}
WT=${WT:-$(git rev-parse --show-toplevel)}
mkdir -p "$SCR"
NAME=$1; shift
cd "$WT"
for p in "$@"; do git apply "$p"; done
export DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
ok=1; dotnet build tests/Inertia.Net.Benchmarks -c Release -f net10.0 > "$SCR/build.log" 2>&1 || ok=0
if [ $ok = 0 ]; then grep " error " "$SCR/build.log" | head -3; for p in "$@"; do git apply -R "$p"; done; exit 1; fi
rm -rf "$SCR/bins/$NAME"; mkdir -p "$SCR/bins"; cp -r tests/Inertia.Net.Benchmarks/bin/Release/net10.0 "$SCR/bins/$NAME"
for p in "$@"; do git apply -R "$p"; done
echo "built $SCR/bins/$NAME"
