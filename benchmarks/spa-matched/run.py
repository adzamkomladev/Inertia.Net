"""Sequential paired Linux HTTP trials. Run build.sh separately first."""
import argparse
import csv
import hashlib
import http.client
import json
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess
import tempfile
import time
from collections import defaultdict
from dataclasses import dataclass

ROOT = Path(__file__).resolve().parent
VERSIONS = ("1.13.8", "1.14.0")
JSON = {"X-Inertia": "true", "X-Inertia-Version": "1"}
COMPONENT = "Todos/Index"


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


@dataclass(frozen=True)
class Case:
    kind: str
    size: int = 0
    mode: str = "json"

    @property
    def name(self):
        return f"{self.kind}-{self.size}-{self.mode}"

    @property
    def path(self):
        return "/todos?perPage=1000" if self.kind.startswith("rows-") and self.size == 1000 else "/todos"

    def selected(self):
        count = 50 if self.kind == "nested" else 1
        return [i * self.size // count for i in range(count)]

    def headers(self):
        if self.mode == "html":
            return {}
        if self.mode == "json":
            return JSON
        if self.kind == "once":
            return {**JSON, "X-Inertia-Except-Once-Props": "plans"}
        field = "Except" if self.mode == "except" else "Data"
        paths = "stats"
        if self.kind.startswith("rows-"):
            paths = "todos" if self.mode == "except" else "pagination"
        if self.kind in ("keys", "nested"):
            prefix = "data." if self.kind == "nested" else ""
            paths = ",".join(f"{prefix}key{i}" for i in self.selected())
        return {**JSON, "X-Inertia-Partial-Component": COMPONENT, f"X-Inertia-Partial-{field}": paths}

    def work(self):
        ef = self.kind.startswith("ef-")
        lists = int(self.kind in ("ef-eager", "rows-eager") or
                    (self.kind == "rows-lazy" and self.mode in ("json", "html")))
        loaders = int(ef or self.kind in ("deferred", "validation", "live"))
        return dict(visits=1, failures=0, ssr=0, lists=lists, loaders=loaders,
                    listSql=lists if ef else 0, countSql=int(ef))

    def validate(self, body, initial=False):
        if self.mode == "html":
            require(b'<div id="app"></div>' in body, "missing SPA root")
            body = re.search(rb'<script data-page="app"[^>]*>(.*?)</script>', body, re.S)[1]
        page = json.loads(body)
        require((page["component"], page["url"], page["version"]) == (COMPONENT, self.path, "1"), self.name)
        props = page["props"]
        errors = {"email": "required"} if self.kind == "validation" else {}
        require(props.pop("errors") == errors, "unexpected validation errors")
        if self.kind in ("keys", "nested"):
            indices = set(range(self.size))
            if self.mode == "only":
                indices = set(self.selected())
            elif self.mode == "except":
                indices.difference_update(self.selected())
            expected = {f"key{i}": i for i in indices}
            if self.kind == "nested":
                expected = {"data": expected}
        elif self.kind.startswith("text"):
            expected = {"text": "x" * (1024 * self.size)}
        elif self.kind.startswith("rows-"):
            expected = {"pagination": {"page": 1, "perPage": self.size, "total": 1000}}
            if self.mode != "only":
                expected.update(appName="Probe", auth={"email": "ada@example.com"}, filters={"status": "all", "search": ""})
            if self.mode in ("html", "json"):
                require([t["id"] for t in props.pop("todos")] == list(range(1, self.size + 1)), "bad rows")
        elif self.kind.startswith("ef-") and initial:
            require(page["deferredProps"] == {"default": ["stats"]}, "missing deferred count")
            require([t["userId"] for t in props.pop("todos")] == [1] * 25, "wrong authenticated rows")
            expected = {"appName": "Probe", "auth": {"email": "ada@example.com"}}
        elif self.kind == "once":
            require(page["onceProps"]["plans"]["prop"] == "plans", "bad once metadata")
            expected = {"plans": 25} if initial else {}
        elif self.kind == "deferred" and initial:
            require(page["deferredProps"] == {"sidebar": ["stats"], "default": ["other"]}, "bad groups")
            expected = {}
        else:
            if self.kind == "live":
                require(page["liveProps"]["stats"]["listeners"][0]["events"] == ["Changed"], "bad listener")
            expected = {"stats": 25}
        require(props == expected, f"{self.name}: unexpected props {list(props)[:8]}")


def matrix():
    for size in (5, 10, 20, 1000, 1024, 2048):
        yield Case("keys", size, "only")
        if size <= 20:
            yield Case("keys", size)
    for mode in ("only", "except"):
        yield Case("nested", 1000, mode)
    for size in (25, 1000):
        for mode in ("html", "json", "only"):
            yield Case("rows-eager", size, mode)
        for mode in ("only", "except"):
            yield Case("rows-lazy", size, mode)
    for size in (256, 350, 512, 1024):
        yield Case("text", size)
        yield Case("text-segmented", size)
    for kind in ("deferred", "once", "validation", "live", "ef-eager", "ef-lazy"):
        yield Case(kind, mode="skip" if kind == "once" else "only")


def historical_refs():
    evidence = ROOT.parents[1] / "docs/evidence/perf-2026-12-16"
    refs = {}
    with (evidence / "http.csv").open() as stream:
        for row in csv.DictReader(stream):
            if row["engine"] == "off" and row["mode"] in ("json", "partial"):
                mode = "json" if row["mode"] == "json" else "only"
                refs[Case("rows-eager", int(row["rows"]), mode).name, False] = row["response_sha256"]
    with (evidence / "sqlite.csv").open() as stream:
        refs[Case("ef-eager", mode="only").name, False] = next(csv.DictReader(stream))["response_sha256"]
    return refs


def dll(version):
    return ROOT / "bin" / version / "Release/net10.0/Matched.dll"


def get(port, path, headers=None, status=200):
    client = http.client.HTTPConnection("127.0.0.1", port, timeout=15)
    try:
        client.request("GET", path, headers=headers or {})
        response = client.getresponse()
        body = response.read()
        require(response.status == status, f"{path}: HTTP {response.status}")
        if path.startswith("/todos"):
            inertia = "X-Inertia" in headers
            require((response.getheader("X-Inertia") == "true") == inertia, "wrong response type")
            require("x-inertia" in response.getheader("Vary", "").lower(), "missing Vary")
        return body, response.headers
    finally:
        client.close()


def cpus(spec):
    return {i for part in spec.split(",") for bounds in [part.split("-")]
            for i in range(int(bounds[0]), int(bounds[-1]) + 1)}


def measure(args, case, version, refs, tmp):
    rate = args.text_rate if args.text_rate is not None and case.kind.startswith("text") else args.rate
    url = f"http://127.0.0.1:{args.port}"
    env = dict(os.environ, CASE=case.kind, SIZE=str(case.size), TMPDIR=tmp,
               ASPNETCORE_URLS=url, ASPNETCORE_ENVIRONMENT="Production", DOTNET_ENVIRONMENT="Production")
    server = subprocess.Popen(["taskset", "-c", args.server, "dotnet", dll(version)], env=env)

    def metrics():
        data = json.loads(get(args.port, "/metrics")[0])
        require(data["pid"] == server.pid and not data["serverGc"], "unexpected server or GC")
        return data

    try:
        deadline = time.monotonic() + 40
        while True:
            require(server.poll() is None and time.monotonic() < deadline, "server startup failed")
            try:
                metrics()
                break
            except ConnectionRefusedError:
                time.sleep(.05)
        require(os.sched_getaffinity(server.pid) == cpus(args.server), "wrong server affinity")
        auth = {}
        if case.kind.startswith("ef-"):
            auth["Cookie"] = get(args.port, "/login", status=204)[1]["Set-Cookie"].split(";")[0]
        headers = {**case.headers(), **auth}

        def reference(initial=False):
            body = get(args.port, case.path, {**JSON, **auth} if initial else headers)[0]
            case.validate(body, initial)
            digest = hashlib.sha256(body).hexdigest()
            key = (case.name.replace("-lazy", "-eager").replace("-segmented", ""), initial)
            require(refs.setdefault(key, digest) == digest, f"body mismatch: {key}")
            return len(body), digest

        if auth or case.kind in ("once", "deferred"):
            start = metrics()
            reference(True)
            end = metrics()
            expected = (1, 1, 0, 0) if auth else (0, 0, 0, int(case.kind == "once"))
            require(tuple(end[k] - start[k] for k in ("lists", "listSql", "countSql", "loaders")) == expected,
                    "unexpected initial work")
        size, digest = reference()
        reference()
        cmd = ["dotnet", dll(VERSIONS[0]), "load", url + case.path, "--connections", str(args.connections),
               "--warmup", str(args.warmup), "--seconds", str(args.seconds), "--rate", str(rate)]
        for key, value in headers.items():
            cmd.extend(["--header", f"{key}: {value}"])
        before = metrics()
        with subprocess.Popen(cmd, stdout=subprocess.PIPE, text=True) as driver:
            try:
                require(os.sched_getaffinity(driver.pid) == cpus(args.client), "wrong driver affinity")
                output, _ = driver.communicate(timeout=args.warmup + args.seconds + 60)
                require(driver.returncode == 0, "load driver failed")
            finally:
                if driver.poll() is None:
                    driver.kill()
        after = metrics()
        result = json.loads(output)
        total = result["totalResponses"]
        require(result["errors"] == 0 and result["completed"] > 0, result)
        work = {k: after[k] - before[k] for k in case.work()}
        require(work == {k: n * total for k, n in case.work().items()}, f"work mismatch: {total}, {work}")
        reference()
        return dict(case=case.name, version=version, runtime=after["runtime"], rate=rate,
                    seconds=result["seconds"], completed=result["completed"], rps=result["rps"],
                    p50_ms=result["p50Ms"], p95_ms=result["p95Ms"], p99_ms=result["p99Ms"],
                    errors=result["errors"], bytes=size, sha256=digest, total_sent=total,
                    alloc_B_per_req=round((after["allocated"] - before["allocated"]) / total, 2),
                    sql_per_req=(work["listSql"] + work["countSql"]) / total,
                    gen2=after["gen2"] - before["gen2"], pause_ms=after["pause"] - before["pause"], **work)
    finally:
        server.terminate()
        try:
            server.wait(timeout=10)
        except subprocess.TimeoutExpired:
            server.kill()
            server.wait()


def summarize(rows, directory):
    groups = defaultdict(list)
    for row in rows:
        groups[row["case"], row["version"]].append(row)
    with (directory / "summary.csv").open("w") as stream:
        for index, ((name, version), trials) in enumerate(groups.items()):
            summary = dict(case=name, version=version, rounds=len(trials), completed=sum(t["completed"] for t in trials))
            for metric in ("rps", "p50_ms", "p95_ms", "p99_ms", "alloc_B_per_req", "sql_per_req", "bytes"):
                values = [t[metric] for t in trials]
                for fn in (min, statistics.median, max):
                    summary[f"{metric}_{fn.__name__}"] = fn(values)
            if not index:
                writer = csv.DictWriter(stream, fieldnames=summary)
                writer.writeheader()
            writer.writerow(summary)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--list", action="store_true")
    parser.add_argument("--cases", default=".", help="regular expression against case names")
    parser.add_argument("--server", default="0-5")
    parser.add_argument("--client", default="6-7")
    parser.add_argument("--port", type=int, default=52891)
    parser.add_argument("--connections", type=int, default=16)
    parser.add_argument("--rate", type=int, default=200, help="total requests/s; 0 for closed loop")
    parser.add_argument("--text-rate", type=int, help="override rate for both versions and all text variants")
    parser.add_argument("--seconds", type=int, default=30)
    parser.add_argument("--warmup", type=int, default=5)
    parser.add_argument("--rounds", type=int, default=3)
    args = parser.parse_args()
    cases = [c for c in matrix() if re.search(args.cases, c.name)]
    require(cases and min(args.rounds, args.seconds, args.connections, args.warmup) > 0 and args.rate >= 0, "bad selection")
    require(args.text_rate is None or args.text_rate > 0, "bad text rate")
    if args.list:
        for case in cases:
            print(case.name)
        return
    require(cpus(args.server).isdisjoint(cpus(args.client)), "overlapping CPUs")
    os.sched_setaffinity(0, cpus(args.client))
    require(os.sched_getaffinity(0) == cpus(args.client), "unavailable client CPUs")
    directory = ROOT / "results" / time.strftime("%Y%m%d-%H%M%S")
    directory.mkdir(parents=True)
    packages = {}
    for version in VERSIONS:
        libs = json.loads(dll(version).with_suffix(".deps.json").read_text())["libraries"]
        packages[version] = libs[f"Inertia.Net/{version}"]["sha512"]
    (directory / "environment.json").write_text(json.dumps(dict(
        args=vars(args), packages=packages, host=platform.uname()._asdict(),
        diagnostic=args.seconds < 30 or args.rounds < 3, cases=[c.name for c in cases]), indent=2))
    print(directory, flush=True)
    rows, refs = [], historical_refs()
    trials = [(case, version) for case in cases for version in VERSIONS
              if case.kind != "text-segmented" or version == VERSIONS[1]]
    missed = []
    with (directory / "trials.csv").open("w") as stream, (directory / "rejected.jsonl").open("w") as rejected:
        for number in range(1, args.rounds + 1):
            for case, version in trials if number % 2 else reversed(trials):
                print(number, case.name, version, flush=True)
                for attempt in (1, 2):
                    with tempfile.TemporaryDirectory(dir=directory) as tmp:
                        row = dict(round=number, **measure(args, case, version, refs, tmp))
                    if not row["rate"] or abs(row["rps"] - row["rate"]) <= row["rate"] * .02:
                        break
                    print(json.dumps(dict(attempt=attempt, **row)), file=rejected, flush=True)
                    print("missed target", row["rate"], "achieved", row["rps"], flush=True)
                else:
                    missed.append((number, case.name, version))
                    continue
                if not rows:
                    writer = csv.DictWriter(stream, fieldnames=row)
                    writer.writeheader()
                writer.writerow(row)
                stream.flush()
                rows.append(row)
    require(not missed, f"Incomplete groups; lower the rate for both versions: {missed}")
    summarize(rows, directory)


if __name__ == "__main__":
    main()
