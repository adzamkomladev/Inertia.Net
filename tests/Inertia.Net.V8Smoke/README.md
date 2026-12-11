# V8 SSR smoke test

This executable exercises the optional V8 package through an ordinary ASP.NET Core entry point. It verifies the JIT and Native AOT hosts separately on Linux x64, Windows x64 and Windows arm64.

Build the pinned native library using [the V8 build instructions](../../eng/v8/README.md). Run from the repository root with the SDK in global.json, the .NET 10 runtime, Python 3, Clang and zlib development headers.

```sh
dotnet publish tests/Inertia.Net.V8Smoke -c Release -o artifacts/v8-smoke/jit
python3 tests/Inertia.Net.V8Smoke/smoke.py jit dotnet artifacts/v8-smoke/jit/Inertia.Net.V8Smoke.dll

dotnet publish tests/Inertia.Net.V8Smoke -c Release -r linux-x64 \
  -p:PublishAot=true -o artifacts/v8-smoke/aot
python3 tests/Inertia.Net.V8Smoke/smoke.py aot artifacts/v8-smoke/aot/Inertia.Net.V8Smoke
```

On Windows, build `artifacts/native/win-x64/inertia_v8.dll` (or `win-arm64`) first, publish with `-r win-x64` (or `win-arm64`), and run the runner with `python` against `Inertia.Net.V8Smoke.dll` or `Inertia.Net.V8Smoke.exe`. The runner stops the app with CTRL_BREAK, which the host treats as a graceful shutdown. The soak needs Linux.

The runner starts a new process on a loopback port assigned by the OS. It records launch to listener readiness with 50 ms polling and records the first verified React Home render after the health check. It compares the rendered markup with the React, Vue and Svelte goldens, then checks component and prop data separately from generated page URLs. It checks timeouts, pending and rejected promises, malformed and oversized responses, heap pressure, and a good render following each failure. It also tests concurrent requests with different props, missing native assets, Preferred and Required mode, and graceful shutdown. All fixtures are controlled test inputs.

To run the same app against packed packages, add `-p:V8PreviewPackageVersion=<version>` and `-p:RestoreAdditionalProjectSources=<local-feed>` to each publish. The feed must contain the V8 package and its matching Inertia.Net dependency.

For a longer run, add `--soak-seconds 1800 --rate 100 --idle-seconds 300` before the positional arguments. The soak sends Vue requests with changing props, validates responses, and samples RSS. The other mounts remain loaded, so ready and loaded RSS include their isolates. The run reports p99, achieved request rate and RSS for the final two windows of up to five minutes each. Shorter runs use up to a third of the duration per window. The idle interval measures how much RSS the process retains without traffic. On cgroup v2 the report includes the group peak and limit when available.

Run the soak in a constrained Linux service or container. After the smoke suite passes, use `--soak-only` for the constrained run so startup and fault injection in other smoke processes cannot influence the group's peak.

## Assess memory stability

Choose the deployment's maximum memory, burst reserve, target throughput and latency objective before the run. Compare the cgroup peak with the deployment limit minus its desired reserve. Compare the two final loaded RSS medians and their sampled ranges across repeats at the same achieved request rate. Investigate a consistent increase larger than the observed run-to-run variation before promotion. Idle RSS helps distinguish a retained heap from memory that is released as traffic subsides. These measurements are reported for review.
