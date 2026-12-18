#!/usr/bin/env bash
set -euo pipefail
for v in 1.13.8 1.14.0; do
  dotnet publish Retention.csproj -c Release -warnaserror -p:AdapterVersion="$v" \
    --artifacts-path "$PWD/out/build-$v" -o "$PWD/out/$v"
done
