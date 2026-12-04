#!/bin/bash
# cpo.sh <dir> <dist> <threads> <tagged> : cycles & instructions per op for hits (delta of two op counts)
export DOTNET_TieredCompilation=0
d=$1; dist=$2; t=$3; tag=$4; n1=200000; n2=1200000
r() { perf stat -x, -e cycles:u,instructions:u dotnet $d/Inertia.Net.Benchmarks.dll --perf-cache fixed $dist $t $tag $1 2>&1 >/dev/null | awk -F, '/cycles/{c=$1} /instructions/{i=$1} END{print c, i}'; }
read c1 i1 < <(r $n1); read c2 i2 < <(r $n2)
ops=$(( (n2-n1)*t ))
echo "$(basename $d) dist=$dist threads=$t tagged=$tag cycles/op=$(( (c2-c1)/ops )) insn/op=$(( (i2-i1)/ops ))"
