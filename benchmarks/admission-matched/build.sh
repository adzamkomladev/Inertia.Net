#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
for version in 1.13.8 1.14.0; do
    dotnet build -c Release -warnaserror -p:AdapterVersion="$version" \
        -p:BaseIntermediateOutputPath="obj/$version/" -o "out/$version"
done
