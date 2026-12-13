# Inertia.Net 1.13.7 performance and security review

Reviewed on 13 December 2026 against [main at 554e4c5](https://github.com/adzamkomladev/Inertia.Net/commit/554e4c5bd6a94012d50f8c5b9f0a32332239aa3b). Only two documentation site files changed after [1.13.6](https://github.com/adzamkomladev/Inertia.Net/releases/tag/v1.13.6). The library baseline is identical.

**Recommendation** — include the SSE reconnect change and the Node servicing updates in the next patch. Keep the current wire format, replay budget, public API and .NET dependency floors. Existing Node SSR deployments need a separate host update.

## Runtime and dependency servicing

| Component | Evidence and action |
|---|---|
| Node.js | The [9 December security release](https://nodejs.org/en/blog/vulnerability/december-2026-security-releases) lists 22.24.0, 24.24.0 and 26.15.0. Move the framework benchmarks from 24.22.3 to 24.24.0 and the native V8, SSR benchmark and V8 preview jobs from 26.14.0 to 26.15.0. The [official Node images](https://hub.docker.com/_/node) list both required tags. Registry checks resolved both, and the [Alpine 3.24 index](https://dl-cdn.alpinelinux.org/alpine/v3.24/main/x86_64/) listed `nodejs-24.24.0-r0` on x86_64 and [aarch64](https://dl-cdn.alpinelinux.org/alpine/v3.24/main/aarch64/). |
| Managed Node SSR | Update the runtime at `NodeProcess.Executable`, restart the renderer and verify its version as the service account. Use a current supported patch for the selected major. A NuGet upgrade cannot update the host binary. The Node benchmark changes do not change the runtime in a deployed app. |
| .NET | SDK 11.0.101, .NET and ASP.NET Core 10.0.16 and 11.0.1 match [Microsoft's December servicing table](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). `python eng/check-dotnet-security.py` passed for all six SDK and image entries. The solution restore enables NuGet auditing for direct and transitive packages at low severity and above. |
| Embedded SSR | Keep [QuickJS 2026-06-04](https://bellard.org/quickjs/), [optional QuickJS-NG 0.18.0](https://github.com/quickjs-ng/quickjs/releases) and [Rusty V8 158.1.0](https://github.com/denoland/rusty_v8/releases) at the reviewed upstream release versions. [Chrome release notes](https://chromereleases.googleblog.com/) alone do not establish patch coverage for an embedded V8 build. Recheck upstream before publishing and run the native release jobs. |
| Inertia client | The starters already target [Inertia 3.11.0](https://github.com/inertiajs/inertia/releases/tag/v3.11.0). No client upgrade or protocol change is needed for this server-side optimization. |

This review covers published servicing information and the project’s normal restore checks. It makes no claim about the security of every deployment or third-party binary.

## SSE reconnects

In [SseLiveConnections](../src/Inertia.Net.Live.Sse/SseLiveConnections.cs), a current cursor already bypassed replay. A valid older cursor walked every retained event under the same lock that serializes delivery, even for a gap of one. The candidate stores the contiguous sequence in a circular array. It checks the oldest resumable position before using a sequence as an index. The lookup visits only missed events, including any on other channels. Disconnects also use one channel lookup and avoid a LINQ iterator.

Single-channel streams compare the type and name directly. For multiple subscriptions the candidate looks up channel keys up to 128 characters long using a stack buffer and the existing set comparer. Longer keys and unsupported comparers use the original string lookup. No extra key is held for each published message.

With 2,800 events retained, the median for a one-event gap fell **from 18.32 to 0.71 µs** on .NET 10 and **from 23.43 to 0.60 µs** on .NET 11. These medians measure registration, replay selection and removal in process. They exclude HTTP, authentication, client rendering and network latency.

| History | Missed | Delivered | .NET 10 µs, main → candidate | .NET 11 µs, main → candidate | .NET 10 bytes, main → candidate | .NET 11 bytes, main → candidate |
|---:|---:|---:|---:|---:|---:|---:|
| 32 | 0 | 0 | 3.24 → 1.56 | 2.28 → 1.23 | 544 → 264 | 536 → 264 |
| 32 | 1 | 1 | 4.17 → 2.57 | 4.57 → 1.39 | 912 → 416 | 888 → 416 |
| 32 | 8 | 6 | 1.73 → 1.36 | 7.33 → 4.43 | 1,288 → 456 | 1,264 → 456 |
| 32 | 32 | 22 | 3.36 → 1.50 | 3.42 → 4.28 | 2,568 → 544 | 2,544 → 544 |
| 2,800 | 0 | 0 | 0.59 → 0.35 | 0.58 → 0.39 | 544 → 264 | 536 → 264 |
| 2,800 | 1 | 1 | 18.32 → 0.71 | 23.43 → 0.59 | 912 → 376 | 888 → 376 |
| 2,800 | 8 | 5 | 21.13 → 0.73 | 19.39 → 0.59 | 1,280 → 408 | 1,256 → 408 |
| 2,800 | 2,800 | 1,867 | 181.71 → 69.12 | 174.23 → 78.85 | 150,192 → 15,304 | 150,168 → 15,304 |

The [initial candidate](evidence/perf-1.13.7/steady.txt) had a 12% slowdown for full replay on .NET 10. Direct comparison for one channel and simpler membership dictionaries under the existing lock reversed this in the 2,800-event fixture. With 32 retained events the full .NET 11 replay still took about 0.85 µs longer. Each measurement includes adding and removing the subscriber.

Publishing with no listeners dropped from 96 to 48 bytes on both runtimes. Full replay still walks all missed events. Timing varies across processes, especially for short operations. Treat allocation counts and scaling with history depth as the strongest evidence. Concurrent publisher tail latency and end-to-end throughput remain unmeasured.

[Regression tests](../tests/Inertia.Net.IntegrationTests/LiveSseTests.cs) cover growth after wraparound, channel filtering, order, expired cursors, lazy frame eviction and resync. A resync clears all references and advances the epoch. Eviction clears the slot immediately, while a stream keeps its selected frames. The array retains its peak capacity, as the queue did.

### Alternatives tested

The first ring-only trial improved small gaps [with tiering off](evidence/perf-1.13.7/results.txt), but the [short default-tiering run](evidence/perf-1.13.7/default.txt) showed slower full replays. That trial formatted a string for every missed event and allocated 149,784 bytes for the longest case. The table above uses the final implementation with a longer warm-up and normal tiering.

An [additional experiment](evidence/perf-1.13.7/reuse-results.txt) stored the already formatted channel key and the JSON payload in each entry in place of the message. Full replay dropped from 149,784 to 15,384 bytes on both runtimes. Each publish with no subscribers went from 96 to 112 bytes. A saved 48 bytes per missed event in this fixture only offsets that expense if clients collectively revisit more than one event per three publishes. Long channel names also change retained memory. The selected approach avoids retaining an extra channel key. The [intermediate measurements](evidence/perf-1.13.7/release.txt) precede the change that skips key formatting on an idle instance.

## Reproducing the measurements

Use [Replay.csproj](evidence/perf-1.13.7/Replay.csproj) and [Program.cs](evidence/perf-1.13.7/Program.cs). The standalone project uses the integration test assembly name to access existing internals. It is outside the solution. Run from the candidate root with `$baseline` pointing to a separate checkout of commit `554e4c5`.

```powershell
$probe = "docs/evidence/perf-1.13.7/Replay.csproj"
dotnet build $probe -c Release -p:InertiaSource="$baseline" -o artifacts/probe-base -f net10.0
dotnet build $probe -c Release -o artifacts/probe-trial -f net10.0
$env:DOTNET_TieredCompilation = $null
$env:DOTNET_PROCESSOR_COUNT = "4"
foreach ($variant in "base","trial","trial","base") {
    dotnet "artifacts/probe-$variant/Inertia.Net.IntegrationTests.dll" $variant --steady
}
```

Repeat for `net11.0` with fresh output directories. [Raw measurements](evidence/perf-1.13.7/final.txt) were collected on Windows x64 using Release builds with the same probe compiled separately against each version. Each process warms the case, checks frame IDs and order, then records three blocks. The table takes the median of six block means per case. Every third event belongs to another channel. The probe reuses a disconnected stream and measures already encoded frames. It runs 8,000 reconnects per block, 800 for the longest replay and 50,000 publishes for the control.

## Release checks

The Windows x64 build used SDK 11.0.101, four logical processors for the .NET tooling and copy-local hard links. `dotnet build Inertia.Net.slnx -c Release -warnaserror` finished with zero warnings or errors. Managed SSR tests used a local Node 22.24.0 binary verified against the [official SHA-256 list](https://nodejs.org/dist/v22.24.0/SHASUMS256.txt).

The initial candidate passed with **4,842 succeeded, 277 skipped and zero failed** across .NET 10 and 11. It used `dotnet test --solution Inertia.Net.slnx -c Release --no-build --max-parallel-test-modules 2`. The release adds another test per framework covering multi-channel subscriptions and replacement connections.

The preceding run at normal parallelism passed both integration projects. One .NET 10 test, `Health_and_render_requests_keep_the_named_client_customizations`, failed to find the server-rendered marker. It passed in isolation with the same binary and in the final solution run. The cause is unconfirmed.

The 277 skipped cases require QuickJS native assets (102), Redis including cluster tests (66), PostgreSQL (59), MongoDB (48) or Linux resident-memory measurements (2). No Docker application images were built. No native engine binary changed.

The [CI workflow](../.github/workflows/ci.yml) covers services and native builds. The [release workflow](../.github/workflows/release.yml) checks native assets before NuGet publication. Follow-up measurements should include publisher latency during simultaneous reconnects and SSR image smoke tests.
