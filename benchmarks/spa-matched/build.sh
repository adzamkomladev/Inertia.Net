#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p obj/probe
probe=5e87522d4a7b45e493ab1f2c1ab04d6fd407eb9d:tests/Inertia.Net.HostingProbe
for f in Bench.cs TodoStore.cs app.html; do
    git show "$probe/$f" > "obj/probe/$f"
done
# Keep the probe's records, source-generated context, counters and data factories;
# replace its top-level host with the matched routes.
git show "$probe/Program.cs" | sed -n '/^using /p; /^namespace Inertia.Net.HostingProbe$/,$p' > obj/probe/Fixtures.cs
grep -q 'class Data' obj/probe/Fixtures.cs
for v in 1.13.8 1.14.0; do
    dotnet build Matched.csproj -c Release -p:Adapter="$v" \
        -p:BaseIntermediateOutputPath="obj/$v/" -p:BaseOutputPath="bin/$v/"
done
