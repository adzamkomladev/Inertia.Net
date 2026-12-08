# V8 SSR smoke test

This executable exercises the optional V8 package through an ordinary ASP.NET Core entry point. It verifies the JIT and Native AOT hosts separately on Linux x64.

Build the pinned native library using [the V8 build instructions](../../eng/v8/README.md). Run from the repository root with the SDK in global.json, the .NET 10 runtime, Python 3, Clang and zlib development headers.

```sh
dotnet publish tests/Inertia.Net.V8Smoke -c Release -o artifacts/v8-smoke/jit
python3 tests/Inertia.Net.V8Smoke/smoke.py jit dotnet artifacts/v8-smoke/jit/Inertia.Net.V8Smoke.dll

dotnet publish tests/Inertia.Net.V8Smoke -c Release -r linux-x64 \
  -p:PublishAot=true -o artifacts/v8-smoke/aot
python3 tests/Inertia.Net.V8Smoke/smoke.py aot artifacts/v8-smoke/aot/Inertia.Net.V8Smoke
```

The runner starts a new process on a loopback port assigned by the OS. It compares the rendered markup with the React, Vue and Svelte goldens, then checks component and prop data separately from generated page URLs. It checks timeouts, pending and rejected promises, malformed and oversized responses, heap pressure, and a good render following each failure. It also tests concurrent requests with different props, missing native assets, Preferred and Required mode, and graceful shutdown. All fixtures are controlled test inputs.

To run the same app against a packed preview, add `-p:V8PreviewPackageVersion=<version>` and `-p:RestoreAdditionalProjectSources=<local-feed>` to each publish. The feed must contain the V8 package and its matching Inertia.Net dependency.

For a longer run, add `--soak-seconds 1800 --rate 100` before the positional arguments. The soak sends Vue requests with changing props at a target rate, validates each rendered response, and samples RSS every ten seconds. Run the app and load generator in a constrained Linux runner or container when testing a deployment budget.
