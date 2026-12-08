# Managed sidecars with five-second health checks

The Vue Home sidecar fixture reproduced intermittent Bun render connection failures on GitHub Actions Linux. Node passed under the same health checks and load. Bun failed in both .NET modes at both idle settings.

## Timeout comparison

One server process per renderer. Each test used a fresh host, 64 HTTP clients, a three-second warm-up and 60 seconds under load. The process supervisor probed health every five seconds. The benchmark required SSR and verified the response, so a render connection failure surfaced as HTTP 500.

| Renderer and idle setting | .NET host | HTTP 200 | HTTP 500 | Result |
|---|---|---:|---:|---|
| Node default | JIT | 190,712 | 0 | Passed |
| Node default | Native AOT | 191,252 | 0 | Passed |
| Bun default | JIT | 240,930 | 9 | Failed |
| Bun default | Native AOT | 227,114 | 3 | Failed |
| Bun 60 s | JIT | 242,607 | 1 | Failed |
| Bun 60 s | Native AOT | 231,124 | 2 | Failed |

Application logs show that the .NET HTTP client received `HttpIOException (ResponseEnded)` while sending SSR requests to Bun's loopback endpoint. Node retained its original child process in both accepted rounds. The errors are separate from requests oha abandoned at the end of the timed window. Failed runs are excluded from renderer timing comparisons.

The ordinary SSR benchmarks used 30-second checks and finished within shorter measurement windows. Those results describe short runs and leave this compatibility issue open. An earlier test with normal health checks and Bun's default idle timeout also observed seven HTTP 500s in JIT.

[Timeout comparison run and diagnostic logs](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48163127889) · [Verified sidecar rounds](sidecars-verified.csv) · [Earlier reproducer](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48161483102)

## Dedicated health connection pool

The follow-up kept Bun's default idle timeout, five-second liveness interval and ordinary render transport. One case moved only the loopback health requests to their own identically configured connection pool. Both cases ran on the same VM with the same Bun binary and Vue bundle.

| Bun health routing | .NET host | HTTP 200 | HTTP 500 | Result |
|---|---|---:|---:|---|
| Shared pool | JIT | 241,077 | 4 | Failed |
| Dedicated pool | JIT | 239,909 | 0 | Passed |
| Shared pool | Native AOT | 219,447 | 3 | Failed |
| Dedicated pool | Native AOT | 220,091 | 0 | Passed |

All 460,000 completed responses with the dedicated pool matched Vue Home over the two timed rounds. The result supports isolating probe connections from render connections. Pinpointing the socket-level cause requires tracing both ends. The diagnostic harness applies the isolation. A production change should preserve named HTTP client customizations, loopback safeguards and per-mount timeouts.

The `sidecar-pool` diagnostic is archived at commit `ea66ec8`. Build the probe at that
revision, then run the following from `benchmarks/native-v8` to reproduce both cases.
The timeout comparison used commit `3e024eb`.

```sh
python3 http_memory.py vue 1 --rounds 1 --seconds 60 --normal-health --keep-going \
  --engines bun bun-isolated-health
```

[Pool isolation workflow at ea66ec8](https://github.com/adzamkomladev/Inertia.Net/blob/ea66ec86d45f72ebf8e1eda67c0f91e583b7b4b8/.github/workflows/native-v8-benchmark.yml) · [Timeout workflow at 3e024eb](https://github.com/adzamkomladev/Inertia.Net/blob/3e024eb465d90a5a948131f7ad46dcf19d4d1f85/.github/workflows/native-v8-benchmark.yml)

[Pool isolation run and diagnostic logs](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48165464002) · [Verified rounds with run provenance](sidecars-verified.csv)

## Production transport verification

The ordinary `sidecars` suite passed with the production transport isolation at commit
`8a17088`. Each mode exercised Node, Bun with its default idle timeout and Bun with a
60-second timeout. All six one-minute rounds used five-second health checks and verified
a combined 2,642,771 completed HTTP responses with zero HTTP errors. The archived
diagnostic handler was absent from this run.

[Production transport run](https://github.com/adzamkomladev/Inertia.Net/actions/runs/48167843657) · [Verified rounds with run provenance](sidecars-verified.csv)
