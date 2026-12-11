# Native V8 build

The bridge builds on Linux x64 with glibc, Clang 22, GNU binutils, Python 3, curl, tar and the Rust 1.91.0 toolchain. The preview uses Ubuntu 24.04 for build and package verification.

```sh
rustup toolchain install 1.91.0 --profile minimal
CXX=clang++-22 bash eng/v8/build-native.sh
```

The build writes `artifacts/native/linux-x64/libinertia_v8.so` and `inertia_v8_notices.txt`.

On Windows, run the same script in Git Bash with the RID, LLVM 22 (clang-cl and lld-link), the Visual Studio C++ tools and Windows SDK, Python 3 and Rust 1.91.0. Set `LLVM_BIN` when LLVM is not in `C:/Program Files/LLVM/bin`.

```sh
LLVM_BIN=C:/llvm22/bin bash eng/v8/build-native.sh win-x64   # or win-arm64
```

It links the bridge against the pinned Rusty V8 Windows archive for that architecture, which carries Chromium's libc++ built for the dynamic CRT, and writes `artifacts/native/<rid>/inertia_v8.dll` and its notices. A `.def` file sets the DLL's exports, and the build compares them with the expected symbols before running the same native verification. The DLL also exports `CrashForExceptionInNonABICompliantCodeRange`, which the prebuilt V8 objects mark for export themselves. It imports only Windows system DLLs, the Universal CRT and `vcruntime140.dll` (plus `vcruntime140_1.dll` on arm64). The [v8-native workflow](../../.github/workflows/v8-native.yml) builds win-x64 on `windows-latest` and win-arm64 on `windows-11-arm`. Set `INERTIA_V8_CACHE` to reuse downloads across builds. The build checks the ELF SONAME and exported symbols. The native verification creates an isolate and exercises both Intl and Temporal before staging the library. The [preview workflow](../../.github/workflows/v8-preview.yml) packages it and exercises the regular .NET entry points in JIT and Native AOT.

The shared object uses the position-independent Linux x64 archive and matching source headers from [Rusty V8 158.1.0](https://github.com/denoland/rusty_v8/releases/tag/v158.1.0), which report V8 15.8.62.23. The earlier benchmark used a different V8 build with executable-local TLS. This preview has the upstream release's default pointer and sandbox settings. It needs no Node.js, Go or ClearScript runtime.

The hashes in the build script identify the archive, headers and ICU 78 data. The Rust archive build uses `temporal_capi` 0.2.3 with `zoneinfo64` and the versions from the upstream release's Cargo lockfile. Rust resolves the Temporal symbols at link time. The ICU data is embedded in the shared object to keep the library independent of the application directory. The notices file contains the pinned upstream texts and notices from the Cargo sources.

For a native dependency update, select the new upstream release, pin its V8 headers and archive, verify the bundled ICU data and Temporal dependency against the upstream build, and refresh the license notices and version assertion. Run the preview workflow and compare package size, RSS, throughput and failure recovery against the previous release.

## Packaging measurements

An [Ubuntu 24.04 build and clean-runner install](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48159916082) produced a 68,470,928-byte stripped library and a 25,980,802-byte NuGet package. The native build took about 26 seconds after installing Clang 22.1.8 and Rust 1.91.0. The package contains the Linux x64 shared library, managed assemblies and XML docs for .NET 10 and 11, a README, and notices for V8, ICU, libc++ and the Temporal dependencies.

Both clean runners installed the package from the workflow feed and passed the SSR smoke using their standard application entry point. The reported publish directories were approximately 68 MiB for JIT and 120 MiB for Native AOT, including debug symbols and all application files.

A [timed package smoke](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48162917319) observed the JIT app listening after 302 ms and returning its first verified React response in 81 ms. The Native AOT app listened after 101 ms and served that response in 6 ms. Each figure is one observation from its own runner. Listener detection polls every 50 ms.

The packaged ELF requires **glibc 2.39 or later**. Its highest libc symbol version is `GLIBC_2.39` for `pidfd_spawnp` and `pidfd_getpid`. It also uses `libm.so.6`, `libgcc_s.so.1` and the normal glibc loader. Ubuntu 24.04 is the verified target.

## Native worker contract

See [bridge.h](bridge.h) for ABI version 1. The managed worker creates, loads, renders and frees its isolate on the same dedicated thread. Cancellation requests an interrupt from another thread. A failed isolate can be discarded and recreated once all interrupt callbacks have finished. The output pointer belongs to the native worker and the managed caller copies or parses it before the worker can render again.

The configurable heap budget applies to V8's JavaScript heap. The near-limit callback requests termination and raises the limit to give the current allocation and stack room to unwind. The worker must be discarded after this signal. The same byte budget also limits ArrayBuffer stores routed through the isolate allocator. Code, other V8 allocations, worker stacks and the .NET host add to process RSS. These controls cannot protect the process from every operating system or native allocation failure. Use trusted bundles.

An optional `INERTIA_V8_PUMP_FOREGROUND=1` build processes one nonblocking V8 foreground task on the worker thread between renders. Use it for matched measurements of heap growth and latency. Normal builds use the default V8 128 profile when the application leaves its heap option unset.
