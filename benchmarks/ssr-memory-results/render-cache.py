"""Measure the HostingProbe's shared React bundle on Linux."""
import argparse
import csv
import itertools
import json
import math
import os
import random
import signal
import socket
import subprocess
import tempfile
import threading
import time
from contextlib import contextmanager, ExitStack
from pathlib import Path
from statistics import median
from urllib.error import URLError
from urllib.request import urlopen


ENGINES = ("v8", "quickjs", "node-sidecar", "bun-sidecar", "node-managed", "bun-managed")
WORKLOADS = (
    ("/", 0),
    ("/todos", 25),
    ("/todos?perPage=100", 100),
    ("/todos?perPage=1000", 1000),
)
WORKERS = (1, 4, 10)
CACHE_MODES = ("off", "cached", "prewarmed", "behind", "prewarmed-behind")
FIRST_VISITS = 8
LOAD_CONNECTIONS = 16
LOAD_WARMUP_SECONDS = 2
LOAD_SECONDS = 5


def pinned(command, cpus):
    return ["taskset", "--cpu-list", ",".join(map(str, cpus)), *command]


def cpu_split(cpus, app, driver):
    """Choose disjoint sets from the CPUs allowed by the host/container."""
    if app is None and driver is None:
        app = len(cpus) // 2
        driver = len(cpus) - app
    if app is None or driver is None or min(app, driver) < 1:
        raise ValueError("Specify both --app-vcpus and --driver-vcpus as positive integers")
    if app + driver > len(cpus):
        raise ValueError(f"Requested {app} app + {driver} driver vCPUs, but only {len(cpus)} are available")
    return cpus[:app], cpus[app:app + driver]


def verify_affinity(pid, cpus):
    if os.sched_getaffinity(pid) != set(cpus):
        raise RuntimeError(f"Unexpected CPU affinity for process {pid}; expected {cpus}")


def port_range(count):
    """Reserve a consecutive block for all renderer listeners and the app."""
    # A health check can take a not-yet-started worker's port as its source port
    # (even connecting to itself). Keep listeners outside Linux's ephemeral range.
    low, high = map(int, Path("/proc/sys/net/ipv4/ip_local_port_range").read_text().split())
    start, stop = max(((1024, low), (high + 1, 65536)), key=lambda span: span[1] - span[0])
    if stop - start < count:
        raise RuntimeError("Not enough non-ephemeral ports for the benchmark")
    for _ in range(100):
        base = random.randint(start, stop - count)
        with ExitStack() as stack:
            try:
                for offset in range(count):
                    sock = stack.enter_context(socket.socket())
                    sock.bind(("127.0.0.1", base + offset))
                return base
            except OSError:
                continue
    raise RuntimeError("Could not find a free listener port range")


@contextmanager
def process(command, env):
    with tempfile.TemporaryFile() as logs:
        child = subprocess.Popen(command, env=env, stdout=logs, stderr=logs, start_new_session=True)
        try:
            yield child
        except Exception:
            logs.seek(0)
            print(logs.read().decode(errors="replace"), flush=True)
            raise
        finally:
            try:
                os.killpg(child.pid, signal.SIGTERM)
                child.wait(timeout=8)
            except ProcessLookupError:
                pass
            except subprocess.TimeoutExpired:
                os.killpg(child.pid, signal.SIGKILL)
                child.wait()


def get(base, path):
    with urlopen(base + path, timeout=5) as response:
        return response.read()


def ready(check, child):
    deadline = time.monotonic() + 30
    while child.poll() is None and time.monotonic() < deadline:
        try:
            value = check()
            if value is not None:
                return value
        except URLError:
            pass
        time.sleep(0.01)
    raise RuntimeError(f"Readiness failed (process exit: {child.poll()})")


def child_pids(pid):
    children = set()
    for thread in (Path("/proc") / str(pid) / "task").iterdir():
        try:
            children.update(map(int, (thread / "children").read_text().split()))
        except FileNotFoundError:
            pass
    return children


def rss(pid):
    try:
        proc = Path("/proc") / str(pid)
        children = child_pids(pid)
        status = (proc / "status").read_text().splitlines()
        return next(int(line.split()[1]) for line in status if line.startswith("VmRSS:")) + sum(rss(child) for child in children)
    except (FileNotFoundError, ProcessLookupError, StopIteration):
        return 0


@contextmanager
def rss_samples(pids):
    samples = []
    stopping = threading.Event()

    def sample():
        while not stopping.is_set():
            samples.append(sum(rss(pid) for pid in pids) / 1024)
            stopping.wait(0.05)

    thread = threading.Thread(target=sample)
    thread.start()
    try:
        yield samples
    finally:
        stopping.set()
        thread.join()


def visit(base, path, deferred=False):
    started = time.perf_counter_ns()
    body = get(base, path)
    elapsed = (time.perf_counter_ns() - started) / 1e6
    if deferred:
        if b"data-server-rendered" in body or b"data-page=" not in body:
            raise RuntimeError(f"Expected a client-rendered first visit at {path}")
    elif b"data-server-rendered" not in body:
        raise RuntimeError(f"Missing SSR HTML on {path}")
    return elapsed, body


def run(host, driver, renderer, cache, workload, workers, server_cpus, driver_cpus, seconds):
    path, todo_rows = workload
    name, _, layout = renderer.partition("-")
    ssr_port = port_range(workers + 1)
    app_port = ssr_port + workers
    prewarm = cache in ("prewarmed", "prewarmed-behind")
    behind = cache in ("behind", "prewarmed-behind")
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS=f"http://127.0.0.1:{app_port}",
               PROBE_MODE="ssr", PROBE_SSR_PORT=str(ssr_port), PROBE_SSR_WORKERS=str(workers),
               PROBE_SSR_COMMON_BUNDLE="1", PROBE_LOG="1",
               PROBE_SSR_CACHE="prewarm" if prewarm else "0" if cache == "off" else "1",
               PROBE_SSR_PREFERRED="1", PROBE_SSR_RENDER_BEHIND="1" if behind else "0", PROBE_SSR_PREWARM_PATH=path,
               PROBE_SSR="external" if layout == "sidecar" else name, PROBE_SSR_QUEUE_TIMEOUT_MS="30000",
               INERTIA_SSR_PORT=str(ssr_port), DOTNET_gcServer="0")
    env["Logging__LogLevel__Default"] = "Warning"
    base = env["ASPNETCORE_URLS"]

    def metrics():
        return json.loads(get(base, "/__metrics"))

    def outcomes():
        return metrics()["ssrOutcomes"]

    with ExitStack() as stack:
        pids = []
        if layout == "sidecar":
            bundle = Path(host[-1]).parent / "ssr-embedded.mjs"
            for index in range(workers):
                child_env = dict(env, INERTIA_SSR_PORT=str(ssr_port + index))
                child = stack.enter_context(process(pinned([name, str(bundle)], server_cpus), child_env))
                ready(lambda index=index: get(f"http://127.0.0.1:{ssr_port + index}", "/health"), child)
                pids.append(child.pid)

        started = time.perf_counter_ns()
        app = stack.enter_context(process(pinned(host, server_cpus), env))
        pids.append(app.pid)

        with rss_samples(pids) as initial_samples:
            initial = ready(outcomes, app)
            if prewarm:
                prewarm = ready(lambda: value if (value := metrics())["prewarmCompleted"] == 1 else None, app)
                if prewarm["ssrOutcomes"] != {"rendered/ok": 1}:
                    raise RuntimeError(f"Expected the configured prewarm URL to render: {prewarm}")
            elif initial:
                raise RuntimeError(f"Expected no renders before the first visit: {initial}")
            ready_ms = (time.perf_counter_ns() - started) / 1e6
            ready_mib = sum(rss(pid) for pid in pids) / 1024

            deferred = behind and not prewarm
            first_ms, first_body = visit(base, path, deferred=deferred)
            expected = {"rendered/ok": 1}
            if prewarm:
                expected["rendered/cache"] = 1
            if deferred:
                expected["deferred/render-behind"] = 1
                # Rendering starts after the response. The ok counter precedes storage, so confirm a
                # real cache hit before timing repeats. Do not charge this wait to the first visitor.
                ready(lambda: True if outcomes().get("rendered/ok") else None, app)

                def cached_copy():
                    candidate = get(base, path)
                    if b"data-server-rendered" in candidate:
                        return candidate
                    expected["deferred/render-behind"] += 1
                    return None

                body = ready(cached_copy, app)
                expected["rendered/cache"] = 1
            else:
                body = first_body
            if todo_rows and body.count(b"<tr") != todo_rows + 1:
                raise RuntimeError(f"Expected {todo_rows} rendered todo rows and one table header at {path}")
            if outcomes() != expected:
                raise RuntimeError(f"Unexpected first visit at {path}: {outcomes()}")

            repeat_ms = []
            for _ in range(FIRST_VISITS - 1):
                elapsed, repeat_body = visit(base, path)
                if repeat_body != body:
                    raise RuntimeError(f"SSR response changed at {path}")
                repeat_ms.append(elapsed)

            counter = "rendered/ok" if cache == "off" else "rendered/cache"
            expected[counter] = expected.get(counter, 0) + FIRST_VISITS - 1
            if outcomes() != expected:
                raise RuntimeError(f"Unexpected SSR outcomes at {path}: {outcomes()}")
            initial_samples.append(sum(rss(pid) for pid in pids) / 1024)

        # Throughput runs after the sequential visits. Uncached mode keeps rendering; the cached modes serve the entry
        # filled by the first visit or by startup prewarm. No --expect: /__metrics verifies the SSR outcome instead of
        # capturing every response body, which would make the client copy the 1,000-row HTML on every request.
        for pid in pids:
            verify_affinity(pid, server_cpus)
        if layout == "managed":
            children = child_pids(app.pid)
            if len(children) != workers:
                raise RuntimeError(f"Expected {workers} managed renderer processes, found {len(children)}")
            for pid in children:
                verify_affinity(pid, server_cpus)
        # A slow render needs a longer window to collect about 40 completions for a stable rate.
        load_seconds = max(seconds, math.ceil(40 * median(repeat_ms) / 1000))
        before = outcomes()
        # The driver inherits the controller's CPU set. Check the actual process before accepting a trial.
        command = [*driver, "load", base + path, "--connections", str(LOAD_CONNECTIONS), "--rate", "0",
                   "--warmup", str(LOAD_WARMUP_SECONDS), "--seconds", str(load_seconds)]
        with subprocess.Popen(command, env=dict(os.environ, DOTNET_gcServer="0"), stdout=subprocess.PIPE, text=True) as load:
            try:
                verify_affinity(load.pid, driver_cpus)
                stdout, _ = load.communicate(timeout=60 + load_seconds)
            finally:
                if load.poll() is None:
                    load.kill()
            if load.returncode:
                raise subprocess.CalledProcessError(load.returncode, command)
            result = json.loads(stdout)
        after = outcomes()
        if (not result["completed"] or result["errors"] or after.get(counter, 0) - before.get(counter, 0) != result["totalResponses"]
                or set(after) != set(before)
                or any(after[k] != before[k] for k in before if k != counter)):
            raise RuntimeError(f"Invalid throughput load at {path}: {result}, {before} -> {after}")

        return dict(app_vcpus=len(server_cpus), driver_vcpus=len(driver_cpus),
                    path=path, todo_rows=todo_rows, workers=workers, bytes=len(body), first_bytes=len(first_body), first_ms=first_ms,
                    repeat_p50_ms=median(repeat_ms), rps=result["rps"], ready_ms=ready_ms, ready_mib=ready_mib,
                    peak_mib=max(initial_samples), completed=result["completed"], seconds=result["seconds"],
                    load_p50_ms=result["p50Ms"], load_p95_ms=result["p95Ms"], load_p99_ms=result["p99Ms"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jit", type=Path, help="published Inertia.Net.HostingProbe.dll")
    parser.add_argument("aot", type=Path, help="published Inertia.Net.HostingProbe executable")
    parser.add_argument("output", type=Path)
    parser.add_argument("--first-round", default=1, type=int, help="starting round number for parallel trials")
    parser.add_argument("--rounds", default=3, type=int)
    parser.add_argument("--seconds", default=LOAD_SECONDS, type=int, help="minimum measured seconds per load (default: 5)")
    parser.add_argument("--workers", type=int, nargs="+", default=list(WORKERS), choices=(1, 2, 4, 6, 8, 10))
    parser.add_argument("--workload", action="append", choices=[path for path, _ in WORKLOADS])
    parser.add_argument("--build", choices=["jit", "aot"], help="limit the host build; the load driver always uses JIT")
    parser.add_argument("--app-vcpus", type=int, help="CPUs shared by the app and renderers (default: half)")
    parser.add_argument("--driver-vcpus", type=int, help="separate CPUs for the load driver (default: remaining half)")
    args = parser.parse_args()
    if min(args.rounds, args.first_round, args.seconds) < 1:
        parser.error("Round numbers, counts and load duration must be positive")
    driver = ["dotnet", str(args.jit.resolve())]
    cpus = sorted(os.sched_getaffinity(0))
    try:
        server_cpus, driver_cpus = cpu_split(cpus, args.app_vcpus, args.driver_vcpus)
    except ValueError as error:
        parser.error(str(error))
    print(f"App and renderers: {server_cpus}; load driver: {driver_cpus}", flush=True)
    os.sched_setaffinity(0, driver_cpus)
    verify_affinity(0, driver_cpus)
    builds = {"jit": driver, "aot": [str(args.aot.resolve())]}
    if args.build:
        builds = {args.build: builds[args.build]}
    workloads = tuple(workload for workload in WORKLOADS if not args.workload or workload[0] in args.workload)
    with args.output.open("w", newline="") as output:
        columns = ("round", "app_vcpus", "driver_vcpus", "renderer", "build", "cache", "path", "todo_rows", "workers", "bytes", "first_bytes",
                   "first_ms", "repeat_p50_ms", "rps", "ready_ms", "ready_mib", "peak_mib",
                   "completed", "seconds", "load_p50_ms", "load_p95_ms", "load_p99_ms")
        writer = csv.DictWriter(output, fieldnames=columns, lineterminator="\n")
        writer.writeheader()
        for round_number in range(args.first_round, args.first_round + args.rounds):
            order = list(itertools.product(workloads, args.workers, ENGINES, builds, CACHE_MODES))
            if round_number % 2 == 0:
                order.reverse()
            for workload, workers, renderer, build, cache in order:
                print(round_number, workload[0], workers, renderer, build, cache, flush=True)
                row = run(builds[build], driver, renderer, cache, workload, workers, server_cpus, driver_cpus, args.seconds)
                rounded = {key: round(value, 3) if isinstance(value, float) else value for key, value in row.items()}
                writer.writerow(dict(round=round_number, renderer=renderer, build=build, cache=cache, **rounded))
                output.flush()


if __name__ == "__main__":
    def interrupt(_signum, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupt)
    main()
