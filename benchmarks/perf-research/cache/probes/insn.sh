#!/bin/bash
# usage: insn.sh <dll> <case> <n1> <n2>  -> instructions per op = (I(n2)-I(n1))/(n2-n1), median of 3 pairs
dll=$1; c=$2; n1=$3; n2=$4
export DOTNET_TieredPGO=1 DOTNET_TC_CallCountingDelayMs=0
vals=()
for r in 1 2 3; do
  a=$(perf stat -x, -e instructions:u dotnet $dll --perf-cache hit $c $n1 2>&1 >/dev/null | grep instructions | cut -d, -f1)
  b=$(perf stat -x, -e instructions:u dotnet $dll --perf-cache hit $c $n2 2>&1 >/dev/null | grep instructions | cut -d, -f1)
  vals+=($(( (b-a)/(n2-n1) )))
done
alloc=$(dotnet $dll --perf-cache hit $c $n1 | sed 's/.*; //')
sorted=($(printf '%s\n' "${vals[@]}" | sort -n))
echo "$c insn/op median=${sorted[1]} range=${sorted[0]}..${sorted[2]} alloc=$alloc"
