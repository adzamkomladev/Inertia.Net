# Native V8 SSR experiment

Linux x64 benchmark only. This project sits outside the solution and ships no packages.
It uses the same friend assembly name as the existing benchmarks to access the internal
SSR gateway. Keep the two executables in separate output directories.

See the [Linux comparison](../native-v8-results/README.md) for the hosted results.
The [initial React experiment](RESULTS.md) and the three adjacent framework CSVs
are separate local .NET JIT runs on WSL with the original three engines.

## How it works

For JIT, the C++ launcher statically links V8 and loads .NET through hostfxr. This avoids the
executable-local TLS relocations that prevent this particular V8 archive from linking
into a shared object. The .NET engine resolves four C functions from the main executable.
Each worker owns one isolate, one context and a persistent render function. A render
drains microtasks, then passes UTF-8 JSON directly to the existing gateway parser.
The direct V8 path uses no Go runtime, Node runtime or ClearScript.
For Native AOT the same launcher loads the compiled .NET shared library and
passes four native function pointers to its unmanaged entry point. Separate publishes
keep the static V8 object out of the other engines. ClearScript uses a V8ScriptEngine
per thread and a second call to collect the result after promise callbacks run.
Its AOT build roots the three ClearScript assemblies and permits analysis warnings.
The harness checks RuntimeFeature.IsDynamicCodeCompiled in every process.

QuickJS uses the repository's engine and normal recycling defaults. Node and Bun use the
repository's managed process supervisor and HTTP gateway, with one loopback server
per worker. After startup both use a 30-second liveness interval to keep the
connection-closing health request outside the timed window. Bun's idle timeout
is 60 seconds. Node uses node:http and Bun uses Bun.serve. Each entry serves the same checked-in production fixture
bundle as the embedded engines. This controls the JavaScript workload, but does not
measure a separately optimized Node bundle or the stock Inertia HTTP server.

## Run

Use Linux x64 with .NET SDK 11.0.100, .NET 10 runtime and targeting packs, Clang 22,
GNU ld, zlib development headers, curl, unzip, Python 3.10+, Node and Bun on PATH. Run from the repository root.
Build the normal Linux x64 QuickJS native artifact using the repository instructions,
or copy libinertia_quickjs.so from the matching Inertia.Net.Ssr.QuickJs package into
artifacts/native/linux-x64 first.

```sh
cd benchmarks/native-v8
CXX=clang++-22 bash build-native.sh
dotnet publish Probe.csproj -c Release -o bin/jit
for flavor in BASIC DIRECT CLEAR_ONLY; do
  dotnet publish Probe.csproj -c Release -r linux-x64 -p:Flavor=$flavor -o bin/$flavor \
    -p:TreatWarningsAsErrors=false -p:ILLinkTreatWarningsAsErrors=false
done
dotnet build-server shutdown
python3 run.py --frameworks react --workers 1 4 10 --rounds 3 --seconds 5 > linux.csv
```

## HTTP comparisons

Install the pinned oha version listed in the [benchmark workflow](../../.github/workflows/native-v8-benchmark.yml).
Run these commands from this directory after publishing the probe:

```sh
python3 http_memory.py vue 1 --rounds 1 --seconds 3 > http-smoke.csv
python3 http_memory.py vue 1 4 10 --page home > http.csv
python3 http_memory.py vue 1 4 10 --page home --rate 100 > matched.csv
```

The HTTP runner tests React, Vue and Svelte on Home, Todos with 25 rows and Todos with 100 rows.
It includes bare Kestrel, Inertia with SSR off, a precomputed HTML response through the SSR
gateway, QuickJS, ClearScript, V8 defaults, V8 with the Laravel PR's 128 MiB heap setting,
V8 with the smaller young generation, Node and Bun. JIT and Native AOT are measured separately.
Bare Kestrel and SSR off serve the same client-rendered HTML, while precomputed and the real
engines serve the same server-rendered HTML. The probe verifies that body and checks a 404
before warm-up. Successful responses must have the expected total bytes, and each SSR render
must match the golden output.

Each case starts fresh. The default HTTP settings match Laravel Rust PR #838's load shape.
There are 64 concurrent clients, three seconds of warm-up, ten seconds of measured load,
100 ms RSS sampling and three rounds. One workflow job runs all worker counts for the selected
framework and page on the same VM. Results include per-round throughput, latency percentiles,
CPU ms/request, managed allocation bytes/request, heap size at the last managed collection, collection counts
and GC pause time. RSS includes the .NET host and renderer children. The per-process peaks
can occur at different times. Use the simultaneous total for comparisons.

In the matched-rate test, every renderer and control must sustain the selected request rate
within 10%. Select a rate below the slowest renderer's measured capacity. Keep the page,
worker count, .NET mode and rate fixed when comparing memory deltas. The fixed-rate test
uses oha latency correction to include time waiting for a request slot.

For a longer instance check, set `--seconds 1800 --rounds 1 --rate 100 --normal-health`
and select the applicable cases with `--engines`. Record failures and restarts independently
of throughput. A short run with the benchmark's 30-second liveness interval primarily measures rendering.
The `sidecars` suite exercises Vue Home for one minute in each .NET mode with Node and Bun,
one worker each and normal five-second liveness checks. It compares Bun's default
idle timeout to the 60-second timeout used in the other suites. The suite runs the
remaining cases after a failure, preserves verified rows and exits nonzero.
The `sidecar-pool` suite keeps the same checks and default Bun idle timeout. It moves
only the health probes onto a dedicated connection pool in one test case. The fixture
serves and verifies all renders in the ordinary way.

The `tuning` suite compares the V8 128 reference to `v8-pump`, which also runs at most
one nonblocking V8 foreground task before each render. Both profiles run on the same
VM for every Vue Home worker count. Reproduce this comparison locally with
`python3 http_memory.py vue 1 4 10 --engines v8-rust v8-pump`.

The `preview` workflow builds the native package asset and an additional JIT and Native AOT
probe with `BenchmarkV8Preview=true`. It compares SSR off, the 128 MiB prototype and the
preview package's 128 MiB engine on the same VM for each framework's Home fixture. The
preview runs under the ordinary .NET host and loads its native library as an application
dependency. The preview uses the Rusty V8 archives and the prototype uses v8go's archives,
so those results include differences in native builds as well as the managed integration.
Runner files record hashes for both native builds.

The GitHub Actions workflow has `smoke`, `http`, `matched`, `gateway`, `tuning`, `preview` and `sidecars` suites. Each job
uploads per-round CSVs, logs, CPU and memory metadata, fixture hashes and V8 heap samples
when applicable. Use the framework and page filters to rerun a single failed case. The
HTTP runner discards the known intermittent ClearScript Native AOT teardown SIGSEGV
and allows up to two fresh retries for that exact failure. CSVs record retries, and an
exhausted retry or another failure fails the job. Existing [HTTP results](../ssr-memory-results/README.md) used a prior
runner with fewer controls and independent VMs per worker count. Retain them with their
original method when publishing updated figures.

The build script verifies the two pinned V8 archives by SHA-256. It uses the standalone
headers and static libraries distributed by [v8go](https://github.com/tommie/v8go/tree/v0.45.0).
The inputs stay under obj/v8 unless V8_CACHE is set. Do not distribute the resulting
binary without reviewing upstream licensing and including the required notices.

The default matrix includes React, Vue and Svelte with 1, 4 and 10 workers.
Use `--modes jit aot` and `--engines v8 quickjs clearscript node bun` to select
hosts and renderers. Use `--pages home todos-25 todos-100`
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
pages for the .NET host and all direct Node or Bun children at each sample, then reports
median and maximum sampled RSS. Shared pages can count more than once across
processes. These values are neither private memory nor heap limits. CPU is the
change in combined user and kernel ticks divided by completed renders. The output
includes the actual elapsed time, sample count and per-render wall latency. Small
samples and short runs make p99 noisy. A failed process is logged and retried once
from scratch. Only complete runs with matching output and clean exit are counted.

## Limits

Use only the repository's trusted fixtures. This prototype lacks per-render native
interruption, heap and output caps, automatic isolate recovery, and a general-purpose
module loader or browser runtime. The Python runner has an outer process-group timeout.
The benchmark does not establish production safety, long-term memory stability,
Native AOT support or cross-platform packaging. A release would need a PIC build for
a normal shared library, or another supported hosting model.
