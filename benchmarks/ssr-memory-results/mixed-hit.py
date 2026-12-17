"""Verify observed SSR hit ratios and independent worker / HTML warmup on fresh hosts."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import csv
import http.client
import json
import math
import os
from pathlib import Path
import runpy
import threading
import time
from statistics import median

worker = runpy.run_path(str(Path(__file__).with_name("worker-sweep.py")))
runner = worker["runner"]
cpu = worker["cpu_seconds"]
clock = time.perf_counter


def percentile(values, p):
    return sorted(values)[math.ceil(len(values) * p / 100) - 1]


def url_field(path):
    # The React SSR bundle escapes slashes in the embedded JSON script.
    return b'"url":' + json.dumps(path).replace("/", "\\/").encode()


def measure(host, cpus, engine, pool, target, worker_warm, html_warm, seconds):
    settings = dict(PROBE_SSR_CACHE="prewarm" if html_warm else "1", PROBE_SSR_PREWARM_PATH="/todos")
    if worker_warm:
        settings["PROBE_SSR_WORKER_WARMUP_PATH"] = "/todos"
    started = clock()
    with worker["host_process"](host, engine, 4, pool, cpus, **settings) as (base, app, children, roots):
        def snapshot():
            return json.loads(runner["get"](base, "/__metrics"))

        def metrics():
            return snapshot()["ssrOutcomes"]

        def ready():
            # The listener accepts connections before StartedAsync finishes.
            data = snapshot()
            counts = data["ssrOutcomes"]
            if worker_warm and counts.get("worker/warm", 0) < 4:
                return None
            # Worker capture and HTML prewarming each execute an internal request.
            if html_warm and (data["prewarmCompleted"] < 1 + int(worker_warm)
                              or counts.get("rendered/ok", 0) < 1):
                return None
            return counts

        wanted = "rendered/cache" if html_warm else "rendered/ok"
        initial = runner["ready"](ready, app)
        ready_ms = (clock() - started) * 1000
        if initial.get("worker/warm", 0) != (4 if worker_warm else 0):
            raise RuntimeError(f"Unexpected warmup count: {initial}")
        first_ms, body = runner["visit"](base, "/todos")
        first = metrics()
        first_hits = first.get("rendered/cache", 0) - initial.get("rendered/cache", 0)
        first_renders = first.get("rendered/ok", 0) - initial.get("rendered/ok", 0)
        if (first_hits + first_renders != 1 or first.get(wanted, 0) != initial.get(wanted, 0) + 1
                or body.count(b"<tr") != 26
                or body.count(url_field("/todos")) != 1):
            raise RuntimeError(f"First visit mismatch: {initial}, {first}")
        local = threading.local()
        sockets = []

        def request(index, due):
            if not hasattr(local, "connection"):
                local.connection = http.client.HTTPConnection(base.removeprefix("http://"), timeout=10)
                sockets.append(local.connection)
            # Spread misses over each block of 100 instead of clustering them at the end.
            hot = index < 0 or (index * 37) % 100 < target
            path = "/todos" if hot else f"/todos?visit={index}"
            start = clock()
            local.connection.request("GET", path)
            response = local.connection.getresponse()
            actual = response.read()
            end = clock()
            expected = body if hot else body.replace(url_field("/todos"), url_field(path))
            if response.status != 200 or actual != expected:
                raise RuntimeError(f"Incorrect rendered response: {index}, {response.status}, {path}")
            return (end - due) * 1000, (start - due) * 1000, end

        try:
            with ThreadPoolExecutor(max_workers=16) as executor:
                burst = clock()
                futures = [executor.submit(request, -1, burst) for _ in range(16)]
                burst_ms = max(f.result()[0] for f in futures)
                before = metrics()
                if before.get("rendered/cache", 0) != int(html_warm) + 16:
                    raise RuntimeError(f"Expected hot burst: {before}")
                with runner["rss_samples"](roots) as rss:
                    server = cpu(app.pid)
                    renderer = sum(map(cpu, children))
                    client = time.process_time()
                    start = clock()
                    futures = []
                    for i in range(100 * seconds):
                        due = start + i / 100
                        if due > clock():
                            time.sleep(max(0, due - clock()))
                        futures.append(executor.submit(request, i, due))
                    results = [f.result() for f in futures]
                    time.sleep(max(0, start + seconds - clock()))
                    elapsed = clock() - start
                    driver_cores = (time.process_time() - client) / elapsed
                    app_cores = (cpu(app.pid) - server) / elapsed
                    renderer_cores = (sum(map(cpu, children)) - renderer) / elapsed
                after = metrics()
        finally:
            for connection in sockets:
                connection.close()

        def delta(name):
            return after.get(name, 0) - before.get(name, 0)

        hits, renders = delta("rendered/cache"), delta("rendered/ok")
        if hits != seconds * target or hits + renders != len(results) or after.get("worker/failed"):
            raise RuntimeError(f"Unexpected cache or worker outcomes: {before}, {after}")
        latency, lag, finished = zip(*results)
        completed = sum(t < start + seconds for t in finished)
        try:
            serial = [request(-1, clock())[0] for _ in range(9)]
        finally:
            if hasattr(local, "connection"):
                local.connection.close()
        return dict(ready_ms=ready_ms, first_ms=first_ms, burst_ms=burst_ms, serial_p50_ms=percentile(serial, 50),
                    first_hits=first_hits, first_renders=first_renders,
                    hits=hits, renders=renders, completed=completed, drain=len(results) - completed,
                    rps=completed / seconds, p50_ms=percentile(latency, 50), p95_ms=percentile(latency, 95),
                    p99_ms=percentile(latency, 99), lag_p99_ms=percentile(lag, 99), app_cores=app_cores,
                    renderer_cores=renderer_cores, driver_cores=driver_cores, peak_mib=max(rss),
                    queue_samples=delta("queue/count"), queue_ms=delta("queue/ns") / 1e6,
                    warm_workers=initial.get("worker/warm", 0), replacements=delta("worker/replacement"))


def schedule(smoke):
    cases = []
    for engine in runner["ENGINES"]:
        for pool in (["fixed", "adaptive"] if "-" not in engine else ["fixed"]):
            for target in ([50] if smoke else [0, 50, 90, 99, 100]):
                cases.append((engine, pool, target, False, False))
        for warm in ([False] if engine.endswith("sidecar") else [False, True]):
            for html in (False, True):
                if warm or html:
                    cases.append((engine, "fixed", 50, warm, html))
    return [(rnd, *case) for rnd in range(1, 2 if smoke else 4)
            for case in (cases if rnd % 2 else reversed(cases))]


FIELDS = ("round", "engine", "pool", "target", "worker_warm", "html_warm")


def verify(path, smoke=False, partial=False):
    planned = schedule(smoke)
    with path.open(newline="") as stream:
        rows = list(csv.DictReader(stream))
    if len(rows) > len(planned) or (not partial and len(rows) != len(planned)):
        raise ValueError(f"{path}: expected {len(planned)} windows, found {len(rows)}")
    for line, (row, case) in enumerate(zip(rows, planned), 2):
        if tuple(row[k] for k in FIELDS) != tuple(map(str, case)):
            raise ValueError(f"{path}:{line}: expected {case}")
        seconds = 1 if smoke else 30
        n = {k: float(v) for k, v in row.items() if k not in FIELDS}
        if not (all(math.isfinite(v) and v >= 0 for v in n.values())
                and all(row[k].isascii() and row[k].isdigit() for k in (
                    "first_hits", "first_renders", "hits", "renders", "completed", "drain",
                    "warm_workers", "queue_samples", "replacements"))
                and n["first_hits"] == int(case[5]) and n["first_renders"] == int(not case[5])
                and n["seconds"] == seconds and n["warm_workers"] == (4 if case[4] else 0)
                and n["hits"] == case[3] * seconds
                and n["hits"] + n["renders"] == 100 * seconds == n["completed"] + n["drain"]
                and n["completed"] > 0 and abs(n["completed"] / seconds - n["rps"]) <= 0.000051
                and 0 < n["p50_ms"] <= n["p95_ms"] <= n["p99_ms"]
                and min(n[k] for k in ("ready_ms", "first_ms", "burst_ms", "serial_p50_ms", "peak_mib")) > 0
                and n["queue_samples"] <= n["renders"]
                and (case[1] == "quickjs" or n["replacements"] == 0)):
            raise ValueError(f"{path}:{line}: invalid measurements: {row}")
    return rows


def summarize(rows, path):
    groups = {}
    for row in rows:
        key = tuple(row[k] for k in FIELDS[1:])
        groups.setdefault(key, []).append(row)
    with path.open("x", newline="") as stream:
        writer = None
        for key, samples in groups.items():
            summary = dict(zip(FIELDS[1:], key))
            summary["trials"] = len(samples)
            summary["late_trials"] = sum(float(r["lag_p99_ms"]) > 10 for r in samples)
            for field in ("ready_ms", "first_ms", "burst_ms", "serial_p50_ms", "rps", "p50_ms", "p95_ms",
                          "p99_ms", "lag_p99_ms", "app_cores", "renderer_cores", "driver_cores", "peak_mib",
                          "queue_samples", "queue_ms", "replacements"):
                values = [float(r[field]) for r in samples]
                for fn in (min, median, max):
                    summary[f"{field}_{fn.__name__}"] = fn(values)
            if writer is None:
                writer = csv.DictWriter(stream, fieldnames=summary, lineterminator="\n")
                writer.writeheader()
            writer.writerow(summary)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path, nargs="?", help="Published HostingProbe DLL; omit with --check")
    parser.add_argument("output", type=Path)
    parser.add_argument("--smoke", action="store_true")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--resume", action="store_true")
    mode.add_argument("--check", action="store_true")
    parser.add_argument("--summary", type=Path)
    args = parser.parse_args()
    if args.smoke and args.summary:
        parser.error("Smoke results cannot be used for summaries")
    if not args.check:
        if args.host is None:
            parser.error("A published host is required")
        cpus, driver = runner["cpu_split"](sorted(os.sched_getaffinity(0)), 6, 2)
        os.sched_setaffinity(0, driver)
        runner["verify_affinity"](0, driver)
        seconds = 1 if args.smoke else 30
        previous = verify(args.output, args.smoke, partial=True) if args.resume else []
        with args.output.open("a" if args.resume else "x", newline="") as stream:
            writer = None
            for rnd, *case in schedule(args.smoke)[len(previous):]:
                print(rnd, *case, flush=True)
                row = dict(zip(FIELDS, (rnd, *case)))
                row.update(seconds=seconds, **measure(args.host, cpus, *case, seconds))
                if writer is None:
                    writer = csv.DictWriter(stream, fieldnames=row, lineterminator="\n")
                    if previous and list(previous[0]) != list(row):
                        raise ValueError("Incompatible checkpoint columns")
                    if not stream.tell():
                        writer.writeheader()
                writer.writerow({k: round(v, 4) if isinstance(v, float) else v for k, v in row.items()})
                stream.flush()
    rows = verify(args.output, args.smoke)
    print(len(rows), "windows verified", {k: sum(int(r[k]) for r in rows) for k in ("hits", "renders", "completed", "drain")})
    if args.summary:
        summarize(rows, args.summary)


if __name__ == "__main__":
    main()
