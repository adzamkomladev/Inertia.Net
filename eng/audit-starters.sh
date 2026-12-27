#!/usr/bin/env bash
# Run in an empty scratch directory with the packed starter installed.
set -euo pipefail
logs=${1:?audit output directory}
mkdir -p "$logs"
node --version > "$logs/versions.txt"
npm --version >> "$logs/versions.txt"

audit() {
  local name=$1
  for attempt in 1 2 3; do
    if timeout 90s npm install --package-lock-only --ignore-scripts --no-audit --no-fund; then
      cp package-lock.json "$logs/$name.lock.json"
      if timeout 90s npm audit --audit-level=high --json > "$logs/$name.json"; then
        return
      fi
      if jq -e '.metadata.vulnerabilities | (.critical + .high) > 0' "$logs/$name.json" >/dev/null; then
        echo "$name has high or critical npm advisories" >&2
        cat "$logs/$name.json" >&2
        return 1
      fi
    fi
    echo "$name registry or audit failure ($attempt/3)" >&2
    if [[ $attempt != 3 ]]; then sleep 5; fi
  done
  return 1
}

for framework in react vue svelte; do
  for engine in default embedded; do
    name="$framework-$engine"
    args=()
    if [[ $engine == embedded ]]; then args+=(--ssr-engine quickjs); fi
    if [[ $name == react-default ]]; then name=FieldNotes; args+=(--pwa offline --push); fi
    dotnet new inertia -n "$name" --framework "$framework" "${args[@]}"
    (cd "$name" && audit "$name")
  done
done
