#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
for v in 1.13.8 1.14.0; do
    dotnet build CursorMatched.csproj -c Release -p:Adapter="$v" \
        -p:BaseIntermediateOutputPath="obj/$v/" -p:BaseOutputPath="bin/$v/"
done
