"""Linux runner and standalone checkpoint verifier for K6."""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import statistics
import subprocess


versions = {"baseline": "1.13.8", "default": "1.14.0", "cost": "1.14.0"}


def build():
    for version in sorted(set(versions.values())):
        subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror",
                        "-p:UseSharedCompilation=false", f"-p:AdapterVersion={version}",
                        "-o", f"out/{version}"], check=True)


def matrix(smoke):
    for rnd in range(1, 2 if smoke else 4):
        for case in ("hot", "shift"):
            for mode in reversed(versions) if rnd == 2 else versions:
                yield rnd, case, mode


def require(ok, message):
    if not ok:
        raise ValueError(message)


def trial(key, seconds):
    _, case, mode = key
    version = versions[mode]
    folder = Path("out", version)
    deps = json.loads((folder / "Capacity.deps.json").read_text())
    package = deps["libraries"][f"Inertia.Net/{version}"]
    require(package["type"] == "package", "Expected published package")
    raw = subprocess.check_output(["taskset", "-c", "0-5", "dotnet", folder / "Capacity.dll",
                                   case, mode, str(seconds)], timeout=seconds + 60)
    return dict(key=key, driver=sorted(os.sched_getaffinity(0)), package=package["sha512"],
                binary=hashlib.sha256((folder / "Capacity.dll").read_bytes()).hexdigest(),
                **json.loads(raw))


def verify(row, key, seconds):
    _, case, mode = key
    shift, cost = case == "shift", mode == "cost"
    require(tuple(row["key"]) == key and row["shift"] == shift and row["cost"] == cost,
            "Wrong trial/order")
    require(row["adapter"] == versions[mode] + ".0" and row["runtime"].startswith("10.")
            and row["package"] and row["binary"], "Wrong build")
    require(row["processors"] == 6 and row["affinity"] == 63 and row["driver"] == [6, 7],
            "Wrong CPU sets")
    require(row["seconds"] == seconds and row["idleSeconds"] == (5 if seconds == 30 else 1),
            "Wrong window")
    r = row["result"]
    n = seconds * 12000
    distinct = 6 * (min(3072, seconds * 400) + (min(8, seconds * 2) if shift else 1) * 128)
    require(r["operations"] == n and 0 < r["hits"] <= n - distinct
            and r["repeats"] == n - distinct - r["hits"], "Wrong trace/miss counts")
    require(seconds * 1000 <= r["elapsedMs"] < seconds * 1000 + 500 and
            0 <= r["late"] <= seconds * 120 * (0.05 if seconds == 30 else 1), "Load fell behind")
    length = 1024 if shift else 512
    charge = length + (732 if cost else 0)
    require(row["budget"] == 2097152 and row["length"] == length and r["charge"] == charge
            and 0 < r["entries"] <= min(distinct, 2097152 // charge, 1536 if cost else n),
            "Capacity violation")
    require(r["waits"] > 0 and r["waitNs"] > 0, "Missing runtime contention")
    retained = (r["idleHeap"] - row["releasedHeap"]) / 2**20
    require(retained * 2**20 >= length * r["entries"] and row["releasedHeap"] > 0
            and r["idleRss"] > 0, f"Invalid heap: {row}")
    metrics = dict(hitPct=100 * r["hits"] / n, retainedMiB=retained,
                   hitPctPerMiB=100 * r["hits"] / n / retained,
                   idleMiB=r["idleHeap"] / 2**20, entries=r["entries"],
                   writes=n - r["hits"], repeatMisses=r["repeats"],
                   lostOrRejected=n - r["hits"] - r["entries"],
                   waits=r["waits"], waitMs=r["waitNs"] / 1e6,
                   waitUsPerOp=r["waitNs"] / 1000 / n, late=r["late"],
                   bytesPerOp=r["allocatedBytes"] / n, cpuMs=r["cpuMs"], pauseMs=r["pauseMs"])
    require(all(math.isfinite(x) and x >= 0 for x in metrics.values()), "Invalid measurement")
    return metrics


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=["build", "run", "verify"])
    parser.add_argument("--smoke", action="store_true")
    parser.add_argument("--dir", type=Path)
    args = parser.parse_args()
    os.chdir(Path(__file__).resolve().parent)
    if args.action == "build":
        return build()
    seconds = 2 if args.smoke else 30
    folder = args.dir or Path("out", "smoke" if args.smoke else "full")
    if args.action == "run":
        os.sched_setaffinity(0, {6, 7})
        folder.mkdir(parents=True, exist_ok=True)
    groups, builds, pids = {}, {}, set()
    runtime = None
    paths = []
    for key in matrix(args.smoke):
        rnd, case, mode = key
        path = folder / f"{rnd}-{case}-{mode}.json"
        paths.append(path)
        new = args.action == "run" and not path.exists()
        if new:
            print("Running", path, flush=True)
            row = trial(key, seconds)
        else:
            row = json.loads(path.read_text())
        metrics = verify(row, key, seconds)
        identity = row["package"], row["binary"]
        require(builds.setdefault(row["adapter"], identity) == identity, "Mixed builds")
        runtime = runtime or row["runtime"]
        require(runtime == row["runtime"] and row["pid"] not in pids, "Mixed runtime or reused PID")
        pids.add(row["pid"])
        if new:
            temp = path.with_suffix(".tmp")
            temp.write_text(json.dumps(row, indent=2) + "\n")
            temp.replace(path)
        groups.setdefault((case, mode), []).append(metrics)
    require(set(folder.glob("*.json")) == set(paths), "Unexpected checkpoints")
    print("case,mode,metric,n,median,min,max")
    for (case, mode), rows in groups.items():
        for name in rows[0]:
            values = [r[name] for r in rows]
            print(case, mode, name, len(values), statistics.median(values), min(values), max(values), sep=",")


if __name__ == "__main__":
    main()
