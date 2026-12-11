# Embedded V8

`Inertia.Net.Ssr.V8` is an optional renderer for Linux x64 with glibc 2.39 or newer and for Windows x64 and arm64. Ubuntu 24.04, Windows Server 2025 (x64) and Windows 11 (arm64) are the verified baselines. On Windows the native library needs the Microsoft Visual C++ 2015–2022 runtime (`vcruntime140.dll`); install the [Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) on minimal images and Windows containers. It runs a trusted classic-script bundle inside the app process. The package targets .NET 10 and .NET 11 with JIT and Native AOT host builds.

## Configure the renderer

Start with the template or add the package to an existing Inertia.Net 1.13.4 project.

```sh
dotnet new install Inertia.Net.Templates@1.13.4
dotnet new inertia --framework vue --ssr-engine v8
```

For an existing app, run `dotnet add package Inertia.Net.Ssr.V8 --version 1.13.4`. To build from source, run the native build for each platform (`eng/v8/build-native.sh linux-x64` on Linux, `win-x64` or `win-arm64` in Git Bash on Windows) and pack the project with `-p:PackV8=true`. The package carries `runtimes/linux-x64/native/libinertia_v8.so` and `runtimes/win-x64/native/inertia_v8.dll` and `runtimes/win-arm64/native/inertia_v8.dll`, and .NET picks the one for the host. [Native build instructions](../eng/v8/README.md)

Add the renderer to your Inertia registration.

```csharp
builder.Services.AddInertia(options =>
{
    options.Ssr.UseV8(v8 =>
    {
        v8.BundlePath = "ssr/embedded.js";
        v8.Workers = 1;
        v8.HeapLimitBytes = 128L * 1024 * 1024;
        v8.StartupTimeout = TimeSpan.FromSeconds(10);
    });
});
```

Relative bundle paths resolve from the app's content root. Include the bundle in published output. The bundle assigns `globalThis.renderInertiaPage` to a function accepting the page JSON string and returning or resolving to an object with `head` and `body` fields, or its JSON text. Promises need to settle while V8 drains its microtask queue. Use Node for bundles that need Node's built-in modules or host APIs. [Build an embedded SSR bundle](Inertia.Net.Docs/content/docs/embedded-ssr.mdx)

Both embedded engines share the generated JavaScript helpers and the Vite `embedded-ssr` build mode. To debug embedded rendering in Development, stop the Vite dev server, turn on `ReloadBundleOnChange`, and rebuild the bundle in watch mode. Turn on `LogJavaScriptConsole` to capture bounded JavaScript console output with component context. [Embedded development and same-bundle Node setup](Inertia.Net.Docs/content/docs/embedded-ssr.mdx)

At startup, Preferred mode allows the app to serve the client shell if the renderer cannot load. Required mode makes renderer startup failure fatal. During requests, the existing SSR policy controls queue limits, the circuit breaker, render deadlines and fallback. A renderer interruption or heap-limit failure discards the affected isolate before that worker handles another request.

## Size and operate the worker pool

Start with the default of one isolate per mount. Measure worker count against p99 latency, CPU availability and container memory under expected traffic. Each isolate has its own JavaScript heap. The configured budget governs V8's heap and permits temporary recovery headroom. ArrayBuffer backing stores have a separate limit of the same size. Resident memory includes both, along with compiled code, other native allocations and the .NET host. Use the RSS and container memory from a representative soak to size deployments.

Native AOT typically reduces host memory while V8 continues to compile JavaScript. Check your deployment's executable-memory support. Use only trusted application bundles. Each worker can reuse its JavaScript context across requests. Keep request state local to the render function. Select the managed Node sidecar when SSR needs its own process boundary.

Monitor SSR errors, queue time, fallback rate, p99 and process RSS during a gradual rollout. The `Inertia.Net.Ssr.V8` meter records successful worker replacements in `inertia.ssr.v8.worker.replacements`. If rollout conditions fail, redeploy with QuickJS, Node or client rendering using the same Inertia options. Shared SSR caching can reduce repeated work for byte-identical pages. Keep cache-hit and uncached performance separate when measuring worker capacity.

[Benchmark results and memory guidance](../benchmarks/ssr-memory-results/README.md) · [Roadmap and release criteria](plan-ssr-engines-2026-12.md) · [Smoke test](../tests/Inertia.Net.V8Smoke/README.md)
