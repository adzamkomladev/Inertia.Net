# Inertia.Net.Ssr.V8

Embedded V8 renders [Inertia.Net](https://inertia-dotnet.temtem.dev/) pages inside an ASP.NET Core app. It targets .NET 10 and .NET 11 on Linux x64 with glibc 2.39 or newer and on Windows x64 and arm64, with JIT and Native AOT host builds. Ubuntu 24.04 and Windows Server 2025 (x64) and Windows 11 (arm64) are the verified baselines. On Windows the library needs the Microsoft Visual C++ 2015–2022 runtime (`vcruntime140.dll`), which most machines already have; install the [Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) on a minimal image or Windows container.

`dotnet new inertia --ssr-engine v8` prepares the registration and the shared Vite build for React, Vue or Svelte. Run `npm run build` to produce the browser assets and `ssr/embedded.js` before publishing.

The example sets one worker explicitly. The default is half the available processors, bounded to 1–8 workers. Check [worker sizing](https://inertia-dotnet.temtem.dev/docs/embedded-ssr#workers-and-failures), [page modes](https://inertia-dotnet.temtem.dev/docs/ssr-modes) and [render metrics](https://inertia-dotnet.temtem.dev/docs/ssr-diagnostics#observability) before tuning.

```csharp
builder.Services.AddInertia(options =>
{
    options.Ssr.UseV8(v8 =>
    {
        v8.BundlePath = "ssr/embedded.js";
        v8.Workers = 1;
        v8.HeapLimitBytes = 128L * 1024 * 1024;
    });
});
```

Publish a trusted Vite classic-script SSR bundle with the app. The script must assign `globalThis.renderInertiaPage`. The function accepts a page JSON string and returns or resolves to an object with a `head` array of strings and a `body` string (JSON text of that object also works). Use the same embedded bundle contract as QuickJS. The V8 host does not provide Node.js APIs.

The scaffold's shared render helper revives BigInt markers for pages that opt in to `PreserveBigIntegers`. It includes the shared Web API shims and an optional Node HTTP entry for the same built bundle. `ReloadBundleOnChange` enables opt-in bundle reload in Development. `LogJavaScriptConsole` enables bounded component-aware JavaScript console logging.

The gateway applies the existing SSR timeout, queue, cache, circuit breaker and fallback policy. A native interruption or heap-limit error retires the isolate and attempts to replace it before the worker accepts more renders. The heap budget is per isolate. Provision additional memory for native allocations, backing stores, recovery headroom and .NET.

Start with one worker per mount. Monitor process memory, p99, SSR outcomes, queue wait and the `inertia.ssr.v8.worker.replacements` counter on the `Inertia.Net.Ssr.V8` meter. Keep a tested QuickJS or Node configuration for rollback.

See the [V8 guide](https://github.com/adzamkomladev/Inertia.Net/blob/main/docs/embedded-v8-preview.md) for bundle and deployment guidance.

## Set up an existing app

The embedded bundle contains your framework’s server renderer and page components. The engine loads it to turn Inertia page JSON into HTML for the first visit. Keep the separate browser build for hydration and later Inertia visits. Build both assets from the same source, publish `ssr/embedded.js` with the app, and verify a full page load with Vite stopped. The [manual setup guide](https://inertia-dotnet.temtem.dev/docs/embedded-ssr#add-an-engine-to-an-existing-app) walks through the render entry, Vite configuration and publish steps.

## JIT and Native AOT benchmarks

Explore Home (`/`), `/todos` (25 rows), `/todos?perPage=100` (100 rows), and `/todos?perPage=1000` (1,000 rows). Each route has animated charts for 1, 4, and 10 workers on JIT and Native AOT that show uncached latency, uncached and cached throughput, cached and prewarmed first visits, and peak memory. [Interactive SSR benchmarks](https://inertia-dotnet.temtem.dev/docs/ssr-benchmarks)
