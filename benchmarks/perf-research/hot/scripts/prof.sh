#!/usr/bin/env bash
# prof.sh BIN SCENARIO N -> perf report by symbol (main thread only)
H=$(dirname $0); BIN=$1; SC=$2; N=$3
DOTNET_PerfMapEnabled=1 DOTNET_EnableWriteXorExecute=0 perf record -F 1999 -g -o $H/perf-$SC.data -- dotnet $BIN/Inertia.Net.Benchmarks.dll --hot-loop $SC $N >/dev/null 2>&1
perf report -i $H/perf-$SC.data --comm dotnet --no-children --sort dso,symbol --percent-limit ${4:-0.8} --stdio -g none 2>/dev/null | grep -v "^#" | grep -v "^$" | sed 's/\[\.\] //' | cut -c1-190
