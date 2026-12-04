#!/bin/bash
# scale-ab.sh <dirA> <dirB> : interleaved A B B A per config; prints rounds 1..3 (round 0 = warm-up)
A=$1; B=$2; shift 2
for cfg in "$@"; do
  set -- $cfg
  for v in $A $B $B $A; do
    out=$(dotnet $v/Inertia.Net.Benchmarks.dll --perf-cache scale1 $1 $2 $3 $4 0.5 4 | tail -3 | sed 's/.*: \([0-9.]*\) Mops.*lockContention=\([0-9]*\).*/\1:\2/' | tr '\n' ' ')
    echo "$(basename $v) dist=$1 thr=$2 w=$3 tagged=$4 Mops:contention $out"
  done
done
