# Live props findings (from live investigator)
L1 S: SSE client handover (keep old stream until new sends `connected`; no "disconnected" on channel-set change) samples/*/ClientApp/lib/inertia-sse.ts:67-75 + template. Spurious live reloads 2->0 per 2 navigations. Patch live-sse-client-handover.patch. Needs Playwright live.spec.ts.
L2 S: SignalR ResyncAsync abort spread 0-10 s random (like SSE P10). src/Inertia.Net.Live.SignalR/SignalRLiveTransport.cs:47-51. 1000 clients all within 30ms -> p50 5.1s, 10 in first 100ms. Patch live-signalr-resync-spread.patch.
L3 S docs: Cache()+RemovePropAsync before value-less publish, or publish values. README.md:1779-1790. 1000 reloads: 1000 loader runs p99 254ms -> 1 run p99 69ms.
L4 S: presize LiveWire.Write / SSE Event() buffers from payload length; WriteRawValue; Validate uses ValueEquals. LiveBackplane.cs:80,:223; SseLiveConnections.cs:89-95. LiveWire.Write small 5176->904 B; 2KB values 7192->4936 B. Patch live-wire-presize.patch. 28/28 tests.
L5 M: SSE writes direct to BodyWriter instead of SseFormatter. InertiaLiveSseExtensions.cs:135-136. Idle heap 14.8->13.7 KB/stream, copies 3->1, bursts -5%. Patch live-sse-direct-writer.patch.
Baseline: SSE 0.7-0.9 KB/publish @1000 subs; 64% CPU kernel loopback. SignalR 1.5-2.0 MB/publish @1000 (SignalR internals, unfixable); idle 21-26 KB vs SSE 14-16 KB.
Negative: sync continuations (p99 worse 76-90 -> 126-172ms); batch flush (Kestrel already merges); no-Clone backplane read (worse 1016->1216 B); skip parse w/o subscribers (2-5us, <0.5% core); fewer heartbeat timers (2-3% core @10k is sends); client jitter (worse than L3); Redis channel concat (trivial).
Not run: full build/tests, net11, Playwright, real Redis/Postgres (in-memory backplanes used). Timings +-20% noise.
