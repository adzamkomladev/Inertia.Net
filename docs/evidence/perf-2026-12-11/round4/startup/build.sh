#!/usr/bin/env bash
# Publishes the probe app against the worktree's current src into out/NAME (framework-dependent, Release). Extra args go to dotnet publish.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
NAME=$1; shift
rm -rf "$HERE/out/$NAME"
cd "${APP_DIR:-$HERE/app}" # the probe project (r4-startup-probe.patch adds it as tests/Inertia.Net.StartupProbe4)
dotnet publish -c Release -o "$HERE/out/$NAME" "$@" 2>&1 | grep -E ' (error|warning) |->' | grep -v 'Analyzers\|QuickJs.dll' | tail -3
