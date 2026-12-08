# Native V8 SSR experiment

Linux x64 benchmark only. This project sits outside the solution and ships no packages.
It uses the same friend assembly name as the existing benchmarks to access the internal
SSR gateway. Keep the two executables in separate output directories.

## How it works

The C++ launcher statically links V8 and loads .NET through hostfxr. This avoids the
executable-local TLS relocations that prevent this particular V8 archive from linking
into a shared object. The .NET engine resolves four C functions from the main executable.
Each worker owns one isolate, one context and a persistent render function. A render
drains microtasks, then passes UTF-8 JSON directly to the existing gateway parser.
No Go runtime, Node runtime or ClearScript is used by the V8 process.

QuickJS uses the repository's engine and normal recycling defaults. Node uses the
repository's managed process supervisor and HTTP gateway, with one loopback server
per worker. A small Node HTTP entry serves the same checked-in production fixture
bundle as the embedded engines. This controls the JavaScript workload, but does not
measure a separately optimized Node bundle or the stock Inertia HTTP server.

## Run

Use Linux x64 with .NET SDK 11.0.100, .NET 10 runtime and targeting packs, Clang 22,
GNU ld, curl, unzip, Python 3.10+ and Node on PATH. Run from the repository root.
Build the normal Linux x64 QuickJS native artifact using the repository instructions,
or copy libinertia_quickjs.so from the matching Inertia.Net.Ssr.QuickJs package into
artifacts/native/linux-x64 first.

```sh
cd benchmarks/native-v8
CXX=clang++-22 bash build-native.sh
dotnet build Probe.csproj -c Release -warnaserror
python3 run.py --frameworks react --workers 1 4 --rounds 3 --seconds 5 > react.csv
```

The build script verifies the two pinned V8 archives by SHA-256. It uses the standalone
headers and static libraries distributed by [v8go](https://github.com/tommie/v8go/tree/v0.45.0).
The inputs stay under obj/v8 unless V8_CACHE is set. Do not distribute the resulting
binary without reviewing upstream licensing and including the required notices.

The default matrix includes React, Vue and Svelte. Use `--pages home todos-25 todos-100`
to vary the page. Run one matrix at a time with loopback ports 27283 onward available.
Use a real Node executable on PATH. A launcher that spawns additional processes can
invalidate process accounting.

## What is measured

Each cell starts a fresh process. The first render must match the checked-in head and
body, then every warmup and measured result must match the same bytes. SSR is required,
with no render cache. After two seconds of warmup (or less for shorter runs), each
worker has one outstanding request in a closed loop. The engine order rotates each
round. The timed interval includes the gateway, transport, JSON parsing and output
comparison. It excludes app startup, bundle loading, ASP.NET routing, page serialization
and browser hydration. This is renderer throughput, not web requests per second.

The Python parent polls Linux /proc at a nominal 50 ms interval. It sums resident
pages for the .NET host and all direct Node children at each sample, then reports
median and maximum sampled RSS. Shared pages can count more than once across
processes. These values are neither private memory nor heap limits. CPU is the
change in combined user and kernel ticks divided by completed renders. The output
includes the actual elapsed time, sample count and per-render wall latency. Small
samples and short runs make p99 noisy.

## Limits

Use only the repository's trusted fixtures. This prototype lacks per-render native
interruption, heap and output caps, automatic isolate recovery, and a general-purpose
module loader or browser runtime. The Python runner has an outer process-group timeout.
The benchmark does not establish production safety, long-term memory stability,
Native AOT support or cross-platform packaging. A release would need a PIC build for
a normal shared library, or another supported hosting model.
