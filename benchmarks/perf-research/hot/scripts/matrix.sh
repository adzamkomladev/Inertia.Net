#!/usr/bin/env bash
# matrix.sh OUT BIN... : thread-local instructions/op and B/op per scenario, bins interleaved forward then reverse
H=$(dirname $0); OUT=$1; shift
for sc in r-json r-poco r-partial r-html r-stj pw-inertia-json p-plain-json p-inertia-json p-inertia-html pw-inertia-html p-partial p-409 p-redirect p-health p-health-noinertia p-health-cookies p-health-cookies-noinertia p-empty p-empty-noinertia; do
  n=100000; [[ $sc == r-* ]] && n=30000
  for b in "$@" $(printf '%s\n' "$@" | tac); do echo "$(basename $b) $(dotnet $b/Inertia.Net.Benchmarks.dll --hot-instr $sc $n)" >> $OUT; done
done
echo DONE >> $OUT
