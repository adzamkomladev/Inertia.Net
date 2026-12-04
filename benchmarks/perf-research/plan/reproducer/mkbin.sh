#!/bin/bash
# usage: mkbin.sh <name> [src patches...]  (tree src must be clean main)
S=/tmp/claude-0/-root-work-OpenSource-Inertia-Net/42b862d4-19e2-491b-9858-432821e30c88/scratchpad; cd $S/wt-plan
name=$1; shift
for p in "$@"; do git apply $p || exit 1; done
dotnet build tests/Inertia.Net.Benchmarks -c Release 2>&1 | grep -E "Error\(s\)| error " | sort -u
rm -rf $S/bin-$name; cp -r tests/Inertia.Net.Benchmarks/bin/Release/net10.0 $S/bin-$name
for p in $(printf '%s\n' "$@" | tac); do git apply -R $p; done
git diff --stat -- src
