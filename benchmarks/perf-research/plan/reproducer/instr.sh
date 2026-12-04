#!/bin/bash
# usage: [N=blocks] instr.sh <variant> <measured calls> <probe args before blocks...> -> delta instructions:u per call, blocks=0 vs N
S=/tmp/claude-0/-root-work-OpenSource-Inertia-Net/42b862d4-19e2-491b-9858-432821e30c88/scratchpad
v=$1; calls=$2; shift 2
run() { perf stat -x, -e instructions:u -o $S/perf.$$ dotnet $S/bin-$v/Inertia.Net.Benchmarks.dll --perf-review "$@" >/dev/null 2>&1; awk -F, '/instructions/{print $1}' $S/perf.$$; }
a=$(run "$@" 0); b=$(run "$@" ${N:-3})
python3 -c "print(f'$v $*: {($b-$a)/$calls:.0f} instr/call')"
