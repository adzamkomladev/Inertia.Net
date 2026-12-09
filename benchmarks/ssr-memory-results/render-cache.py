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
URLS = ("/", "/todos")
RATE = 50
SECONDS = 5


def pinned(command, cpus):
    return ["taskset", "--cpu-list", ",".join(map(str, cpus)), *command]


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


def run(host, driver, renderer, cache):
    name, _, layout = renderer.partition("-")
    cpus = sorted(os.sched_getaffinity(0))
    server_cpus, driver_cpus = cpus[:len(cpus) // 2], cpus[len(cpus) // 2:]
    if not server_cpus:
        raise RuntimeError("The benchmark needs at least two CPUs for separate server and client affinity")
    app_port, ssr_port = port(), port()
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS=f"http://127.0.0.1:{app_port}",
               PROBE_MODE="ssr", PROBE_SSR_PORT=str(ssr_port), PROBE_SSR_COMMON_BUNDLE="1", PROBE_LOG="1",
               PROBE_SSR_CACHE={"off": "0", "cached": "1", "prewarmed": "prewarm"}[cache],
               PROBE_SSR="external" if layout == "sidecar" else name,
               INERTIA_SSR_PORT=str(ssr_port), DOTNET_gcServer="0")
    env["Logging__LogLevel__Default"] = "Warning"
    base = env["ASPNETCORE_URLS"]

    def metrics():
        return json.loads(get(base, "/__metrics"))

    def outcomes():
        return metrics()["ssrOutcomes"]

    rows = []
    with ExitStack() as stack:
        pids = []
        if layout == "sidecar":
            child = stack.enter_context(process(pinned([name, str(Path(host[-1]).parent / "ssr-embedded.mjs")], server_cpus), env))
            ready(lambda: get(f"http://127.0.0.1:{ssr_port}", "/health"), child)
            pids.append(child.pid)

        started = time.perf_counter_ns()
        app = stack.enter_context(process(pinned(host, server_cpus), env))
        initial = ready(outcomes, app)
        if cache == "prewarmed":
            prewarm = ready(lambda: data if (data := metrics())["prewarmCompleted"] == len(URLS) else None, app)
            if prewarm["ssrOutcomes"] != {"rendered/ok": len(URLS)}:
                raise RuntimeError(f"Expected both prewarm paths to render: {prewarm}")
        elif initial:
            raise RuntimeError(f"Expected no renders before the first visit: {initial}")
        ready_ms = (time.perf_counter_ns() - started) / 1e6
        pids.append(app.pid)

        if cache != "off":
            for index, path in enumerate(URLS, 1):
                first, expected = visit(base, path)
                current = outcomes()
                renders = len(URLS) if cache == "prewarmed" else index
                hits = index if cache == "prewarmed" else 0
                if current.get("rendered/ok") != renders or current.get("rendered/cache", 0) != hits:
                    raise RuntimeError(f"Unexpected first visit at {path}: {current}")
                # No follow-up for this route until both first visits have been checked.
                rows.append((dict(path=path, first_ms=first, bytes=len(expected), ready_ms=ready_ms), expected))
            for row, expected in rows:
                before = outcomes().get("rendered/cache", 0)
                followups = [visit(base, row["path"]) for _ in range(20)]
                if any(body != expected for _, body in followups) or outcomes().get("rendered/cache") != before + 20:
                    raise RuntimeError(f"Expected all repeat visits to hit the cache: {row['path']}")
                row["repeat_p50_ms"] = median(elapsed for elapsed, _ in followups)
            return [row for row, _ in rows]
        else:
            for path in URLS:
                _, body = visit(base, path)
                before = outcomes().get("rendered/ok", 0)
                with rss_samples(pids) as samples:
                    result = json.loads(subprocess.check_output(
                        pinned([*driver, "load", base + path, "--expect", "data-server-rendered", "--connections", "8",
                                "--rate", str(RATE), "--warmup", "2", "--seconds", str(SECONDS)], driver_cpus),
                        env=dict(os.environ, DOTNET_gcServer="0"), text=True, timeout=30))
                after = outcomes()
                if (result["errors"] or result["rps"] < RATE * 0.95
                        or after.get("rendered/ok", 0) - before < RATE * SECONDS * 0.95
                        or set(after) != {"rendered/ok"}):
                    raise RuntimeError(f"Invalid uncached load at {path}: {result}, {after}")
                rows.append(dict(path=path, rps=result["rps"], p50_ms=result["p50Ms"], p99_ms=result["p99Ms"], peak_mib=max(samples), bytes=len(body)))
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jit", type=Path, help="published Inertia.Net.HostingProbe.dll")
    parser.add_argument("aot", type=Path, help="published Inertia.Net.HostingProbe executable")
    parser.add_argument("output", type=Path)
    parser.add_argument("--rounds", default=3, type=int)
    args = parser.parse_args()
    driver = ["dotnet", str(args.jit.resolve())]
    builds = {"jit": driver, "aot": [str(args.aot.resolve())]}
    with args.output.open("w", newline="") as output:
        columns = ("round", "renderer", "build", "cache", "path", "bytes", "rps", "p50_ms", "p99_ms", "peak_mib",
                   "first_ms", "repeat_p50_ms", "ready_ms")
        writer = csv.DictWriter(output, fieldnames=columns, lineterminator="\n")
        writer.writeheader()
        for round_number in range(1, args.rounds + 1):
            order = list(itertools.product(ENGINES, builds, ("off", "cached", "prewarmed")))
            if round_number % 2 == 0:
                order.reverse()
            for renderer, build, cache in order:
                print(round_number, renderer, build, cache, flush=True)
                for row in run(builds[build], driver, renderer, cache):
                    rounded = {key: round(value, 3) if isinstance(value, float) else value for key, value in row.items()}
                    writer.writerow(dict(round=round_number, renderer=renderer, build=build, cache=cache, **rounded))
                output.flush()


if __name__ == "__main__":
    def interrupt(_signum, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupt)
    main()
