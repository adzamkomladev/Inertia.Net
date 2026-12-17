"""Matched offered load on fresh, CPU-pinned HostingProbe processes (Linux)."""
import argparse
from contextlib import ExitStack, contextmanager
import csv
import json
import os
from pathlib import Path
import runpy
import subprocess
import time

HERE = Path(__file__).resolve().parent
runner = runpy.run_path(str(HERE / "render-cache.py"))


def cpu_seconds(pid):
    fields = Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()
    return (int(fields[11]) + int(fields[12])) / os.sysconf("SC_CLK_TCK")


@contextmanager
def host_process(host, engine, cap, pool, app_cpus, **overrides):
    name, _, layout = engine.partition("-")
    port = runner["port_range"](cap + 1)
    base = f"http://127.0.0.1:{port + cap}"
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Production", ASPNETCORE_URLS=base,
               PROBE_MODE="ssr", PROBE_SSR="external" if layout == "sidecar" else name,
               PROBE_SSR_COMMON_BUNDLE="1", PROBE_SSR_PORT=str(port), INERTIA_SSR_PORT=str(port),
               PROBE_SSR_CACHE="0", PROBE_SSR_WORKERS=str(cap), PROBE_SSR_MAX_ACTIVE="1" if layout else str(cap),
               PROBE_SSR_ADAPTIVE=str(int(pool == "adaptive")), PROBE_SSR_WORKER_METRICS="1",
               PROBE_SSR_QUEUE_TIMEOUT_MS="30000", DOTNET_gcServer="0", Logging__LogLevel__Default="Warning")
    env.pop("PROBE_SSR_WORKER_WARMUP_PATH", None)
    env.update(overrides)

    with ExitStack() as stack:
        def launch(command, settings):
            return stack.enter_context(runner["process"](runner["pinned"](command, app_cpus), settings))

        children = set()
        if layout == "sidecar":
            for index in range(cap):
                settings = dict(env, INERTIA_SSR_PORT=str(port + index))
                child = launch([name, str(host.resolve().parent / "ssr-embedded.mjs")], settings)
                runner["ready"](lambda i=index: runner["get"](f"http://127.0.0.1:{port + i}", "/health"), child)
                children.add(child.pid)
        app = launch(["dotnet", str(host.resolve())], env)
        runner["ready"](lambda: runner["get"](base, "/__metrics"), app)
        runner["verify_affinity"](app.pid, app_cpus)
        if layout == "managed":
            children = runner["child_pids"](app.pid)
        if layout and len(children) != cap:
            raise RuntimeError(f"Expected {cap} {engine} processes; found {children}")
        for pid in children:
            runner["verify_affinity"](pid, app_cpus)
        # rss() already traverses managed children.
        roots = [app.pid, *children] if layout == "sidecar" else [app.pid]
        yield base, app, children, roots


def trial(args, engine, rate, cap, pool, app_cpus):
    def metrics():
        return json.loads(runner["get"](base, "/__metrics"))["ssrOutcomes"]

    def load(seconds):
        return json.loads(subprocess.check_output(
            ["node", HERE / "offered.mjs", base + "/todos", str(rate), str(seconds)], timeout=seconds + 30))

    with host_process(args.host, engine, cap, pool, app_cpus) as (base, app, children, roots):
        warm = load(3)
        before = metrics()
        start = time.monotonic()
        cpu = cpu_seconds(app.pid)
        renderer_cpu = sum(map(cpu_seconds, children))
        with runner["rss_samples"](roots) as samples:
            data = load(args.seconds)
        elapsed = time.monotonic() - start
        cores = (cpu_seconds(app.pid) - cpu) / elapsed
        renderer_cores = (sum(map(cpu_seconds, children)) - renderer_cpu) / elapsed
        after = metrics()
        end_rss = sum(map(runner["rss"], roots)) / 1024
        time.sleep(args.idle)
        idle_rss = sum(map(runner["rss"], roots)) / 1024
        idle = metrics()

    def delta(name):
        return after.get(name, 0) - before.get(name, 0)

    # Each driver first fetches an untimed byte reference.
    rendered = data["completed"] + data["drain"] + 1
    if (warm["errors"] or data["errors"] or data["offered"] != rendered - 1 + data["dropped"]
            or delta("rendered/ok") != rendered or not 0 <= delta("queue/over1ms") <= delta("queue/count") <= rendered
            or any(key.startswith("worker/") and key not in ("worker/grow", "worker/retire", "worker/constrained")
                   and not (engine == "quickjs" and key == "worker/replacement")
                   for key in idle)):
        raise RuntimeError((warm, data, before, after, idle))
    if "-" in engine:
        data.update(renderer_cores=renderer_cores, max_active_per_endpoint=1)
    return dict(**data, app_cores=cores, queue_mean_ms=delta("queue/ns") / rendered / 1e6,
                queue_ge_1ms=delta("queue/over1ms"), queue_samples=delta("queue/count"),
                warm_grow=before.get("worker/grow", 0), grow=delta("worker/grow"),
                retire=after.get("worker/retire", 0), idle_retire=idle.get("worker/retire", 0) - after.get("worker/retire", 0),
                constrained=delta("worker/constrained"), peak_mib=max(samples), end_mib=end_rss, idle_mib=idle_rss,
                replacements=idle.get("worker/replacement", 0))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--rounds", type=int, default=3)
    parser.add_argument("--seconds", type=int, default=30)
    parser.add_argument("--idle", type=int, default=15)
    parser.add_argument("--workers", type=int, nargs="+", default=[1, 2, 4, 6, 8, 10])
    parser.add_argument("--http", action="store_true", help="Run fixed Node and Bun pools instead of embedded pools")
    parser.add_argument("--resume", action="store_true", help="Continue a partial CSV from the same host and settings")
    parser.add_argument("--engine", choices=runner["ENGINES"], help="Restrict a diagnostic run to one engine")
    args = parser.parse_args()
    app, driver = runner["cpu_split"](sorted(os.sched_getaffinity(0)), 6, 2)
    os.sched_setaffinity(0, driver)
    runner["verify_affinity"](0, driver)
    rates = ({engine: 800 for engine in runner["ENGINES"] if "-" in engine} if args.http
             else {"v8": 1500, "quickjs": 180})
    pools = ("fixed",) if args.http else ("fixed", "adaptive")
    if args.engine:
        if args.engine not in rates:
            parser.error("Use --http only for managed or sidecar engines")
        rates = {args.engine: rates[args.engine]}
    cases = [(engine, cap, pool) for engine in rates for cap in args.workers for pool in pools]
    done = set()
    if args.resume:
        with args.output.open(newline="") as previous:
            for record in csv.DictReader(previous):
                key = int(record["round"]), record["engine"], int(record["cap"]), record["pool"]
                if (key in done or key[1:] not in cases or not 1 <= key[0] <= args.rounds
                        or int(record["rate"]) != rates[key[1]] or int(record["seconds"]) != args.seconds
                        or int(record["idle_seconds"]) != args.idle or not record.get("replacements")
                        or int(record["errors"]) or int(record["offered"]) != sum(
                            int(record[k]) for k in ("completed", "drain", "dropped"))):
                    raise ValueError(f"Invalid or incompatible trial: {record}")
                done.add(key)
    with args.output.open("a" if args.resume else "x", newline="") as output:
        writer = None
        for rnd in range(1, args.rounds + 1):
            for engine, cap, pool in cases if rnd % 2 else reversed(cases):
                if (rnd, engine, cap, pool) in done:
                    continue
                row = dict(round=rnd, engine=engine, cap=cap, pool=pool, rate=rates[engine],
                           seconds=args.seconds, idle_seconds=args.idle)
                row.update(trial(args, engine, rates[engine], cap, pool, app))
                row = {k: round(v, 4) if isinstance(v, float) else v for k, v in row.items()}
                if writer is None:
                    writer = csv.DictWriter(output, fieldnames=row, lineterminator="\n")
                    if not args.resume:
                        writer.writeheader()
                writer.writerow(row)
                output.flush()
                print(row, flush=True)


if __name__ == "__main__":
    main()
