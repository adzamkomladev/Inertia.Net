#!/usr/bin/env bash
H=$(dirname $0); OUT=$1; shift
for sc in r-html r-json pw-inertia-html p-inertia-json p-inertia-html p-409 p-redirect p-health p-health-noinertia p-empty; do
  n=100000; [[ $sc == r-* ]] && n=30000
  for b in "$@" $(printf '%s\n' "$@" | tac); do echo "$(basename $b) $(dotnet $b/Inertia.Net.Benchmarks.dll --hot-instr $sc $n)" >> $OUT; done
done
echo DONE >> $OUT
