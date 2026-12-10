# SSR findings (from SSR investigator). Metric: perf stat instructions:u, tiered JIT off (box load 20-47).
S1 S: fast path in ParseRender for {"head":[strings],"body":string}; Vector128 unescape; fallback to Utf8JsonReader. SsrGateway.cs:759 (ParseRender), :816 (Unescape). Patch ssr-fast-parse.patch.
  Parse react: home 44k->8.3k; todos-25 714k->113k; todos-100 2.71M->423k. Gateway render loopback ~790k->~188k (-76%). V8 direct svelte -34%, react -14%. Wall todos-25 parse 38-44->9-16us.
  Byte-identical on 9 fixtures; 195 SSR unit tests net10+net11; 49 QuickJS golden tests. Cause: @inertiajs/core escapes attr quotes (~1 escape/15 bytes).
S1a S: same with IndexOfAny(SearchValues)+CopyTo: todos-25 714k->238k; render -60%. Simpler fallback.
S2 L: embedded engines non-JSON result contract (no JSON.stringify): upper bound V8 svelte ~20%, react ~5%, QuickJS svelte ~10%. Native ABI + bundle contract change. Only if uncached V8 throughput becomes a goal.
S3 M: thread hand-offs per embedded render (BlockingCollection->worker->TCS): 43k (V8)/60k (QuickJS) instr trivial render; latency unmeasurable on loaded box. Re-measure on quiet machine; not recommended yet.
Negative: cached HttpClient <1%; QuickJS recycle ~0.1%; engine startup 120-205ms (not request path); chunked buffer growth <1%; root-view splice no copy; in-place unescape low value.
SSR cache hit: 216 B, ~5.6us; SsrKey SHA-256 of 5.7KB = 160 B, 3.7-4us. Non-crypto hash -> crafted collision cache poisoning risk (see cache-ssrkey-xxhash128.patch). Side: SsrKey UTF8.GetBytes(mount) per hit for named mounts -> stackalloc.
Not run: full build/tests, AOT smoke, throughput vs real Node (Node is bottleneck), Node-side transport changes.
Helper: ssr-probe-and-ab-toggles.patch (--ssr-perf), ssr/server.mjs, ssr/responses.mjs, ssr/bundles.sh.
