# SSR findings (round 2, 2026-12-11). Base c041477. 8-core EPYC, load avg 9-18 from other agents: wall clock is noise unless paired.
Setup: Node v26.15.0, Bun 1.4.5, .NET 10 probe (`--ssr-perf`, ssr-probe-and-helpers.patch). Sidecar = replica of the stock @inertiajs/core 3.11
createServer request path (readableToString, writeHead+write+end, console.warn swap) running the QuickJS test fixture bundles
(React 19 / Svelte 5; renderInertiaPage = JSON.stringify(await render(JSON.parse(text)))), on loopback 139xx.
Metric: instructions:u per render. .NET = (count at N2 - count at N1)/(N2-N1), TieredCompilation=0, spin limit 0; Node = perf stat -p over the run / renders (exact).

## Where an SSR render's CPU goes (react todos-25, c=1)
Node 3.3-3.6M instr/render; .NET 175-194k (about 5%). Node CPU 0.5-0.8 ms/render (process.cpuUsage, c=8).
Node profile: bundle JS + V8 builtins ~41%, JSON (stringify result incl. cons-string flatten, parse page) ~14%, kernel 17%, node http/io 8.5%, GC 2%.
.NET profile (all JIT, instr): FastRender.String (unescape) 11%, ChunkedEncodingReadStream ~10%, header parsing ~4%, rest sockets/async/CTS.
.NET task-clock at c=1: 1.97 ms/render for 187k instr (cycles:u 1.18M, IPC 0.16: thread-pool spin + sched_yield 25.8/render).
Syscalls/render: .NET sendto 2 (headers+page > 4096 B; home: 1), recvfrom 5 (todos-100: 10), epoll_wait 1. Node writev 1, read 1.83, epoll_pwait 3.1, futex 3.8.

## Page JSON copies (question from the brief)
.NET serializes once; the SSR request body reuses PageJson (ReadOnlyMemoryContent, first <=4 KiB memcpy into the connection buffer).
Node: bytes->string, JSON.parse, the framework re-serializes the page into the body's <script data-page> (escapes "/" as "\/", so it is
not .NET's bytes), JSON.stringify({head, body}) escapes all of it again (+7% bytes), .NET unescapes into one pooled array, root view writes it.
So the page crosses as 4 text passes; S1 removes the escape/unescape pass. Reusing .NET's bytes for the script needs a client-adapter change (not trialled).

S1 M: HTTP SSR accepts the embedded engines' HTML framing (0x00, u32 LE head length, head joined with \n, body). SsrGateway.cs:661 ParseRender -> ParseEmbeddedRender
  (JSON still parsed as before: JSON never starts with 0x00). Node side: a server that skips JSON.stringify (reference: ssr/server.mjs SSR_VARIANT=raw, Content-Length, corked writes).
  .NET instr/render JSON(chunked) -> framing:   react home 69-71k -> 63k; react todos-25 184-185k -> 78k; react todos-100 502-505k -> 108-109k;
                                                svelte todos-25 187-194k -> 77-78k; svelte todos-100 501-508k -> 101-108k.
  Node instr/render JSON -> framing:           react home 331-342k -> 301-312k; react todos-25 3.32-3.37M -> 3.02-3.06M; react todos-100 12.07-12.38M -> 10.96-11.17M;
                                                svelte todos-25 1.22-1.24M -> 0.93-1.01M; svelte todos-100 4.03-4.08M -> 2.83-2.86M.
  Total per render: react todos-25 3.53M -> 3.12M (-12%); svelte todos-100 4.56M -> 2.94M (-36%). Response 24281 -> 22673 B (react todos-25).
  Control: JSON with Content-Length (no chunking) .NET 172-174k, Node 3.35-3.50M: the Node gain is JSON.stringify, not framing.
  Verified: head/body byte-identical to the JSON response for 3 pages x react/svelte; new test An_ssr_server_may_answer_with_the_html_framing
  (fails without the fix); 200 SSR tests net10.0 + net11.0; Inertia.Net builds -warnaserror. Wall clock at c=1: not significant on this box.
  Gap: the stock @inertiajs server cannot emit it. Needs our own Node server in the templates (top-level createServer() in the ssr entry makes
  @inertiajs/vite skip its wrapper; must keep /health, /shutdown, ready line, JSON error bodies, bigint revival) or an upstream option. Not written.
  Patch ssr-http-html-framing.patch (gateway + test + protocol.md deviation). Risk low for .NET (additive); protocol deviation documented.
S2 S: chunked response read grows the buffer instead of a 1-byte read when full. SsrGateway.cs:645. The 1-byte read refilled the connection's
  4 KiB buffer, so every later read copied through it. Content-Length responses keep the exact-size + 1-byte probe.
  react todos-100: .NET 494-508k -> 490-498k instr/render (-1.5%), recvfrom 10 -> 6.7/render; todos-25 unchanged (5). 199 SSR tests net10.0.
  Small; moot with S1 framing (Content-Length). Patch ssr-chunked-read-growth.patch.
S3 S: docs: one Node process renders on one core; raise Instances; prefer Instances to cluster: true. Patch ssr-docs-node-instances.patch.
  c=8, react todos-25 (pairs): 1 instance 1465/1800 r/s; 2 instances 1077/1767; 4 instances 3739/2921. 4-instance spread 0.21-0.27 per instance.
  cluster(4 workers, one URL) vs 4 instances, 3 paired rounds: 2255/1999/1659 vs 2449/3478/2254 r/s; one round's workers got 5.4G vs 9.6G instr.
  Node RSS 100-160 MiB per instance. Default stays 1: a build that ignores INERTIA_SSR_PORT breaks with Instances > 1.

## Embedded (QuickJS, bridge built from eng/quickjs at c041477, no PGO)
Shipped object result (old S2), first local numbers, gateway path, todos-25: react 56.26M -> 55.31M instr/render (-1.7%); svelte 8.92M -> 7.88M (-11.7%).
QuickJS react = 16x Node's instructions for the same render: JS_CallInternal 42%, js_strict_eq_slow 5%, __JS_AtomToValue 5%, lre_exec 3%, cycle GC <1%.
Workers 1 -> 4: process working set 56 -> 66 MiB at start (~3.3 MiB per worker); start 190-384 ms.

## Looked at and left alone
- Thread-pool spin (DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0): .NET task-clock 1.97 -> 1.09 ms/render at c=1, but c=8 throughput fell in 3/3 pairs (3563/3089/3072 -> 2466/2362/2869 r/s).
- Node --max-semi-space-size=64: 3.39-3.49M vs default 3.33-3.51M instr/render; --single-threaded-gc 3.46-3.59M. No gain.
- Bun 1.4.5 on the same node:http server: 3.42-3.54M instr, 1.2 ms CPU/render vs Node 3.26-3.29M, 0.7 ms; lower throughput 3/3 pairs (499/584/411 vs 827/718/506, c=4); RSS 65 vs 125 MiB.
- Content-Length instead of chunked from Node: .NET -6%, Node 0; upstream-only; S1 includes it.
- Keep-alive race (Node 5 s idle close vs .NET 1 min pool): 30 renders spaced 4998/5001/5004 ms, 0 fell back.
- Two sendto per request above ~3.9 KB (SocketsHttpHandler 4 KiB write buffer): only a ConnectCallback stream would merge them; estimate <1%, not run.
- Own raw-socket HTTP/1.1 client instead of HttpClient: estimate <2% of total after S1 (.NET is 78k of 3.1M), not run.
- Unix domain socket: stock server listens on {port, host} only; estimate a few us vs 300-700 us Node CPU per render, not run.
- Fresh Node first renders (curl, includes ~1-1.5 ms curl overhead): #1 21 ms, #2 33 ms, #3-10 4-5 ms, steady 2.2 ms. PrewarmPaths covers it.
- QuickJS cycle GC <1%; RecycleAfterRenders/bytecode reuse unchanged from round 1.

Not run: V8 engine (artifacts libinertia_v8.so is ABI 1; build needs the V8 download); AOT smoke; full solution build/test; Vue through Node;
Kestrel + root view end to end (probe calls the renderer); UDS; quiet-machine wall clock; the Node server half of S1; docs llms-full.txt regeneration.
Helper: ssr-probe-and-helpers.patch (--ssr-perf http|idle|engine|alloc, ssr/server.mjs, nodes.sh, e2e.sh, ab2.sh, engine-ab.sh, spread.sh, mkvariant.sh, bundles.py).
