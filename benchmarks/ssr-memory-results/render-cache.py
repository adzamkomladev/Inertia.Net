"""Measure the HostingProbe's shared React bundle on Linux."""
import argparse
import csv
import itertools
import json
import os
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
FIRST_VISITS = 8


def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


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


def rss(pid):
    try:
        proc = Path("/proc") / str(pid)
        children = set()
        for thread in (proc / "task").iterdir():
            try:
                children.update((thread / "children").read_text().split())
            except FileNotFoundError:
                pass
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


def visit(base, path):
    started = time.perf_counter_ns()
    body = get(base, path)
    elapsed = (time.perf_counter_ns() - started) / 1e6
    if b"data-server-rendered" not in body:
        raise RuntimeError(f"Missing SSR HTML on {path}")
    return elapsed, body


def run(host, renderer, cache, workload):
    path, todo_rows = workload
    name, _, layout = renderer.partition("-")
    app_port, ssr_port = port(), port()
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS=f"http://127.0.0.1:{app_port}",
               PROBE_MODE="ssr", PROBE_SSR_PORT=str(ssr_port), PROBE_SSR_COMMON_BUNDLE="1", PROBE_LOG="1",
               PROBE_SSR_CACHE={"off": "0", "cached": "1", "prewarmed": "prewarm"}[cache], PROBE_SSR_PREWARM_PATH=path,
               PROBE_SSR="external" if layout == "sidecar" else name,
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
            child = stack.enter_context(process([name, str(Path(host[-1]).parent / "ssr-embedded.mjs")], env))
            ready(lambda: get(f"http://127.0.0.1:{ssr_port}", "/health"), child)
            pids.append(child.pid)

        started = time.perf_counter_ns()
        app = stack.enter_context(process(host, env))
        pids.append(app.pid)

        with rss_samples(pids) as initial_samples:
            initial = ready(outcomes, app)
            if cache == "prewarmed":
                prewarm = ready(lambda: value if (value := metrics())["prewarmCompleted"] == 1 else None, app)
                if prewarm["ssrOutcomes"] != {"rendered/ok": 1}:
                    raise RuntimeError(f"Expected the configured prewarm URL to render: {prewarm}")
            elif initial:
                raise RuntimeError(f"Expected no renders before the first visit: {initial}")
            ready_ms = (time.perf_counter_ns() - started) / 1e6
            ready_mib = sum(rss(pid) for pid in pids) / 1024

            first_ms, body = visit(base, path)
            if todo_rows and body.count(b"<tr") != todo_rows + 1:
                raise RuntimeError(f"Expected {todo_rows} rendered todo rows and one table header at {path}")
            expected_first = {"rendered/ok": 1, "rendered/cache": 1} if cache == "prewarmed" else {"rendered/ok": 1}
            if outcomes() != expected_first:
                raise RuntimeError(f"Unexpected first visit at {path}: {outcomes()}")

            repeat_ms = []
            for _ in range(FIRST_VISITS - 1):
                elapsed, repeat_body = visit(base, path)
                if repeat_body != body:
                    raise RuntimeError(f"SSR response changed at {path}")
                repeat_ms.append(elapsed)

            expected_total = {
                "off": {"rendered/ok": FIRST_VISITS},
                "cached": {"rendered/ok": 1, "rendered/cache": FIRST_VISITS - 1},
                "prewarmed": {"rendered/ok": 1, "rendered/cache": FIRST_VISITS},
            }[cache]
            if outcomes() != expected_total:
                raise RuntimeError(f"Unexpected SSR outcomes at {path}: {outcomes()}")
            initial_samples.append(sum(rss(pid) for pid in pids) / 1024)

        return dict(path=path, todo_rows=todo_rows, bytes=len(body), first_ms=first_ms, repeat_p50_ms=median(repeat_ms),
                    ready_ms=ready_ms, ready_mib=ready_mib, peak_mib=max(initial_samples))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jit", type=Path, help="published Inertia.Net.HostingProbe.dll")
    parser.add_argument("aot", type=Path, help="published Inertia.Net.HostingProbe executable")
    parser.add_argument("output", type=Path)
    parser.add_argument("--rounds", default=3, type=int)
    args = parser.parse_args()
    builds = {"jit": ["dotnet", str(args.jit.resolve())], "aot": [str(args.aot.resolve())]}
    with args.output.open("w", newline="") as output:
        columns = ("round", "renderer", "build", "cache", "path", "todo_rows", "bytes",
                   "first_ms", "repeat_p50_ms", "ready_ms", "ready_mib", "peak_mib")
        writer = csv.DictWriter(output, fieldnames=columns, lineterminator="\n")
        writer.writeheader()
        for round_number in range(1, args.rounds + 1):
            order = list(itertools.product(WORKLOADS, ENGINES, builds, ("off", "cached", "prewarmed")))
            if round_number % 2 == 0:
                order.reverse()
            for workload, renderer, build, cache in order:
                print(round_number, workload[0], renderer, build, cache, flush=True)
                row = run(builds[build], renderer, cache, workload)
                rounded = {key: round(value, 3) if isinstance(value, float) else value for key, value in row.items()}
                writer.writerow(dict(round=round_number, renderer=renderer, build=build, cache=cache, **rounded))
                output.flush()


if __name__ == "__main__":
    def interrupt(_signum, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupt)
    main()
