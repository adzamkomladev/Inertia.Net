#!/usr/bin/env bash
# Publishes tests/Inertia.Net.AotSmoke as a Native AOT binary and runs the protocol smoke checks against it.
# Any trim/AOT warning (IL2xxx/IL3xxx) fails the publish. Needs the SDK from global.json (with the .NET 10 runtime for net10.0) plus clang and zlib (Linux: apt install clang zlib1g-dev).
# Usage: eng/aot-smoke.sh            Env: TFM (default net10.0), RID (default linux-x64), PORT (default 5199).
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
RID=${RID:-linux-x64}
TFM=${TFM:-net10.0}
OUT="$ROOT/artifacts/aot-smoke"

# The QuickJS check renders through the bridge library for this RID (CI downloads it; locally it is built once, with gcc and curl).
case "$RID" in win-*) NATIVE=inertia_quickjs.dll ;; osx-*) NATIVE=libinertia_quickjs.dylib ;; *) NATIVE=libinertia_quickjs.so ;; esac
[ -f "$ROOT/artifacts/native/$RID/$NATIVE" ] || bash "$ROOT/eng/quickjs/build-native.sh" "$RID"
rm -rf "$OUT"
mkdir -p "$OUT"

dotnet publish "$ROOT/tests/Inertia.Net.AotSmoke/Inertia.Net.AotSmoke.csproj" -c Release -r "$RID" \
  -p:AotSmokeTargetFramework="$TFM" -p:PublishAot=true -p:TreatWarningsAsErrors=true -o "$OUT/bin" 2>&1 | tee "$OUT/publish.log"

# Belt and braces: TreatWarningsAsErrors already fails the publish, but make sure no trim/AOT warning slipped through.
if grep -E "(warning|error) IL[23][0-9]{3}" "$OUT/publish.log"; then
  echo "Trim/AOT warnings found (see above)."
  exit 1
fi

bash "$ROOT/tests/Inertia.Net.AotSmoke/smoke.sh" "$OUT/bin/Inertia.Net.AotSmoke"
