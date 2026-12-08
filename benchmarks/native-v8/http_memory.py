"""Run from benchmarks/native-v8 on Linux after publishing Probe.csproj."""
import argparse
import csv
import hashlib
import http.client
import itertools
import json
import os
from pathlib import Path
import select
import shutil
import signal
import statistics
import subprocess
import sys
import tempfile
import time
import traceback

FRAMEWORKS = ("react", "vue", "svelte")
FIXTURES = ("home", "todos-25", "todos-100")
ENGINES = ("bare", "off", "precomputed", "quickjs", "clearscript", "v8", "v8-rust", "v8-small", "node", "bun")
URL = "http://127.0.0.1:29438/"


class ShutdownError(RuntimeError):
    def __init__(self, cmd, status):
        super().__init__(cmd, status)
        self.status = status


def arguments():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("framework", choices=FRAMEWORKS)
    parser.add_argument("workers", type=int, nargs="+", choices=(1, 4, 10))
    parser.add_argument("--page", default="home", choices=FIXTURES)
    parser.add_argument("--rounds", default=3, type=int)
    parser.add_argument("--seconds", default=10, type=int)
    parser.add_argument("--warmup", default=3, type=int)
    parser.add_argument("--rate", default=0, type=int, help="Fixed requests/s. Zero runs at saturation.")
    parser.add_argument("--modes", nargs="+", choices=("jit", "aot"), default=("jit", "aot"))
    extra_engines = ("v8-pump", "v8-preview", "bun-long-idle", "bun-isolated-health")
    parser.add_argument("--engines", nargs="+", choices=(*ENGINES, *extra_engines), default=ENGINES)
    parser.add_argument("--normal-health", action="store_true", help="Use normal sidecar liveness checks.")
    parser.add_argument("--keep-going", action="store_true", help="Measure remaining cases after a failure, then exit nonzero.")
    parser.add_argument("--fixtures", type=Path, default=Path(os.getenv(
        "FIXTURES", "../../tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures")))
    args = parser.parse_args()
    if min(args.rounds, args.seconds, args.warmup) < 1 or args.rate < 0:
        parser.error("rounds, seconds and warmup must be positive, and rate must be zero or greater")
    for name in ("workers", "modes", "engines"):
        values = getattr(args, name)
        if len(set(values)) != len(values):
            parser.error(f"{name} cannot contain duplicates")
    return args


def processes(pid):
    """Get descendants from every thread, including siblings with the same executable."""
    descendants = [pid]
    seen = {pid}
    for process in descendants:
        for path in Path(f"/proc/{process}/task").glob("*/children"):
            try:
                for child in map(int, path.read_text().split()):
                    if child not in seen:
                        seen.add(child)
                        descendants.append(child)
            except FileNotFoundError:
                continue
    return pid, *sorted(seen - {pid})


def rss(pids):
    page_size = os.sysconf("SC_PAGE_SIZE")
    return sum(int(Path(f"/proc/{pid}/statm").read_text().split()[1]) for pid in pids) * page_size / 2**20


def cpu(pids):
    ticks = 0
    for pid in pids:
        fields = Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()
        ticks += int(fields[11]) + int(fields[12])
    return ticks / os.sysconf("SC_CLK_TCK")


def load(pids, duration, size, rate, *, verify_rate=True):
    samples = []
    command = ["oha", "--no-tui", "--output-format", "json", "-z", f"{duration}s", "-c", "64"]
    if rate:
        command += ["-q", str(rate), "--latency-correction"]
    with tempfile.TemporaryFile() as output:
        with subprocess.Popen([*command, URL], stdout=output) as client:
            deadline = time.monotonic() + duration + 15
            cadence = .1
            next_sample = time.monotonic()
            try:
                while client.poll() is None:
                    if time.monotonic() > deadline:
                        raise TimeoutError("oha")
                    host = rss(pids[:1])
                    sidecars = rss(pids[1:])
                    samples.append((host, sidecars, host + sidecars))
                    next_sample += cadence
                    time.sleep(max(0, next_sample - time.monotonic()))
            finally:
                if client.poll() is None:
                    client.kill()
            if client.returncode:
                raise RuntimeError(f"oha exited {client.returncode}")
        output.seek(0)
        data = json.load(output)
    codes = data["statusCodeDistribution"]
    errors = {key: value for key, value in data["errorDistribution"].items() if key != "aborted due to deadline"}
    count = codes.get("200", 0)
    summary = data["summary"]
    if not count or len(codes) != 1 or summary["totalData"] != count * size or errors or not samples:
        raise RuntimeError((summary, codes, data["errorDistribution"], size, len(samples)))
    # A low actual rate makes matched-load RSS comparisons misleading.
    rps = count / summary["total"]
    if rate and verify_rate and not .90 * rate <= rps <= 1.10 * rate:
        raise RuntimeError(f"Requested {rate} requests/s, achieved {rps:.1f}. Retry at a lower common rate.")
    host, sidecars, total = zip(*samples)
    latencies = data["latencyPercentiles"]
    return [count, round(rps, 1), *(round(latencies[key] * 1000, 2) for key in ("p50", "p95", "p99")),
            round(statistics.median(total), 1), round(max(total), 1), len(samples),
            round(max(host), 1), round(max(sidecars), 1), data["errorDistribution"].get("aborted due to deadline", 0)]


def output(server, marker):
    deadline = time.monotonic() + 45
    while (remaining := deadline - time.monotonic()) > 0:
        if not select.select([server.stdout], [], [], remaining)[0]:
            break
        line = server.stdout.readline().decode().strip()
        if line.startswith(marker):
            return line[len(marker):]
        if not line and server.poll() is not None:
            raise RuntimeError(f"Host exited {server.returncode} while waiting for {marker}")
        print(line, file=sys.stderr)
    raise TimeoutError(f"Host did not send {marker}")


def counters(server):
    server.stdin.write(b"STATS\n")
    return json.loads(output(server, "STATS "))


def expected_response(args, variant):
    template = "<!doctype html><html><head>{}</head><body>{}</body></html>"
    if variant in ("bare", "off"):
        page = (args.fixtures / "pages" / f"{args.page}.json").read_bytes().decode("utf-8")
        body = f'<script data-page="app" type="application/json">{page}</script><div id="app"></div>'
        return template.format("", body).encode()
    fixture = (args.fixtures / args.framework / f"{args.page}.html").read_bytes()
    head, body = fixture.decode("utf-8").rstrip("\r\n").split("\n<!--inertia-body-->\n", 1)
    return template.format(head, body).encode()


def check_http(expected):
    with_http = http.client.HTTPConnection("127.0.0.1", 29438, timeout=10)
    try:
        with_http.request("GET", "/")
        response = with_http.getresponse()
        actual = response.read()
        if response.status != 200 or actual != expected:
            raise RuntimeError(f"Expected exact fixture HTML, got {response.status}, {len(actual)} bytes")
        with_http.request("GET", "/unmatched")
        response = with_http.getresponse()
        if response.status != 404 or response.read():
            raise RuntimeError(f"Expected empty 404, got {response.status}")
    finally:
        with_http.close()


def run(args, mode, variant, workers, dotnet, fxr):
    if variant.startswith("v8-") and variant != "v8-preview":
        engine, _, heap = variant.partition("-")
    else:
        engine, heap = ("bun" if variant in ("bun-long-idle", "bun-isolated-health") else variant), ""
    env = dict(os.environ, BENCH_URL=URL, DOTNET_ROOT=str(dotnet.parent), BENCH_HOSTFXR=str(fxr))
    env.pop("BENCH_HEAP", None)
    if heap:
        env["BENCH_HEAP"] = heap
    env["BENCH_NORMAL_HEALTH"] = str(int(args.normal_health))
    env["BENCH_BUN_LONG_IDLE"] = str(int(variant == "bun-long-idle"))
    env["BENCH_ISOLATE_HEALTH"] = str(int(variant == "bun-isolated-health"))
    flavor = {"v8": "DIRECT", "clearscript": "CLEAR_ONLY"}.get(engine, "BASIC")
    app = "Inertia.Net.Benchmarks"
    if variant == "v8-preview":
        output_dir = Path(f"bin/preview-{mode}").resolve()
        host = [dotnet, output_dir / f"{app}.dll"] if mode == "jit" else [output_dir / app]
    elif mode == "jit":
        host = [Path("bench-v8").resolve() if engine == "v8" else dotnet, Path(f"bin/jit/{app}.dll").resolve()]
    elif engine == "v8":
        host = [Path("bench-v8").resolve(), Path(f"bin/DIRECT/{app}.so").resolve()]
    else:
        host = [Path(f"bin/{flavor}/{app}").resolve()]
    cmd = [*host, engine, args.framework, args.page, str(workers), "0", args.fixtures, mode]
    expected = expected_response(args, variant)
    with subprocess.Popen(cmd, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          bufsize=0, start_new_session=True) as server:
        try:
            output(server, "READY")
            pids = processes(server.pid)
            nchildren = workers if engine in ("node", "bun") else 0
            if len(pids) != nchildren + 1:
                raise RuntimeError(f"Expected {nchildren} child processes, found {pids[1:]}")
            ready = round(rss(pids), 1)
            check_http(expected)
            load(pids, args.warmup, len(expected), args.rate, verify_rate=False)
            before = counters(server)
            cpu_before = cpu(pids)
            measured = load(pids, args.seconds, len(expected), args.rate)
            cpu_ms = round(1000 * (cpu(pids) - cpu_before) / measured[0], 4)
            after = counters(server)
            if processes(server.pid) != pids:
                raise RuntimeError("Child process list changed during measurement")
            server.stdin.close()
            if server.wait(timeout=15):
                raise ShutdownError(cmd, server.returncode)
            allocated_per_request = round((after[0] - before[0]) / measured[0], 1)
            pause_ms = round((after[5] - before[5]) / 10_000, 2)
            return [len(expected), ready, *measured, cpu_ms, allocated_per_request,
                    round(after[1] / 2**20, 2), *(after[i] - before[i] for i in range(2, 5)),
                    pause_ms, hashlib.sha256(expected).hexdigest()]
        finally:
            # Kill the process group on an unsuccessful run, including sidecars
            # left running if the host itself has already stopped.
            try:
                os.killpg(server.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass


def measure_round(args, mode, variant, workers, dotnet, fxr):
    for attempt in range(3):
        try:
            return run(args, mode, variant, workers, dotnet, fxr), attempt
        except ShutdownError as error:
            if (mode, variant, error.status) != ("aot", "clearscript", -signal.SIGSEGV) or attempt == 2:
                raise
            print(f"Discarded ClearScript Native AOT round after teardown SIGSEGV. "
                  f"Retrying in a fresh process ({attempt + 1}/2).", file=sys.stderr, flush=True)


def main():
    args = arguments()
    dotnet = Path(shutil.which("dotnet")).resolve()
    fxr = max((dotnet.parent / "host/fxr").glob("*/libhostfxr.so"),
              key=lambda p: tuple(map(int, p.parent.name.split("."))))
    writer = csv.writer(sys.stdout, lineterminator="\n")
    columns = ("framework page workers round mode engine rate bytes ready_mib requests rps p50_ms p95_ms p99_ms "
               "median_mib peak_mib samples host_peak_mib sidecar_peak_mib deadline_aborts cpu_ms "
               "managed_bytes_per_request managed_heap_mib gen0 gen1 gen2 gc_pause_ms html_sha256 retries")
    writer.writerow(columns.split())
    configs = list(itertools.product(args.workers, args.modes, args.engines))
    failures = []
    for n in range(args.rounds):
        order = configs if n % 2 == 0 else configs[::-1]
        shift = n * len(order) // args.rounds
        for workers, mode, variant in order[shift:] + order[:shift]:
            print(n + 1, workers, mode, variant, file=sys.stderr, flush=True)
            try:
                values, retries = measure_round(args, mode, variant, workers, dotnet, fxr)
            except Exception:
                if not args.keep_going:
                    raise
                failures.append((n + 1, workers, mode, variant))
                traceback.print_exc(file=sys.stderr)
                continue
            writer.writerow([args.framework, args.page, workers, n + 1, mode, variant, args.rate,
                             *values, retries])
            sys.stdout.flush()
    if failures:
        raise SystemExit(f"Failed configurations: {failures}")


if __name__ == "__main__":
    main()
