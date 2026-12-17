"""Audit the published 6+2 SPA schedule, work counters and summary without starting a host."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import re
import runpy
from statistics import median

probe = runpy.run_path(str(Path(__file__).with_name("run.py")))
PACKAGE_DLLS = {
    "1.13.8": "432306049048d59faf59287eca4effaa97727f68053352b47a51df36c4bf6cf4",
    "1.14.0": "3e5f3600807ac952ceec2aa568c4a785001745051de87503c0c9c61ad8f8ec48",
}


def verify_build(directory):
    env = json.loads((directory / "environment.json").read_text())
    settings = dict(server="0-5", client="6-7", connections=16, rate=200, text_rate=80,
                    seconds=30, warmup=5, rounds=3, cases=".")
    if env["diagnostic"] or any(env["args"][k] != v for k, v in settings.items()):
        raise ValueError("Unexpected benchmark settings")
    for version, sha in PACKAGE_DLLS.items():
        host = probe["dll"](version)
        libs = json.loads(host.with_suffix(".deps.json").read_text())["libraries"]
        if (libs[f"Inertia.Net/{version}"]["sha512"] != env["packages"][version]
                or hashlib.sha256(host.with_name("Inertia.Net.dll").read_bytes()).hexdigest() != sha):
            raise ValueError(f"Unexpected Inertia.Net build: {version}")
    print("Both net10.0 DLLs match the published NuGet packages; 6+2 settings verified")


def verify(directory, first_round=False):
    cases = list(probe["matrix"]())
    paired = [(case, version) for case in cases for version in probe["VERSIONS"]
              if case.kind != "text-segmented" or version == "1.14.0"]
    if len(paired) != 66:
        raise ValueError("Unexpected case matrix")
    schedule = [(i, case, version) for i in range(1, 2 if first_round else 4)
                for case, version in (paired if i % 2 else reversed(paired))]
    with (directory / "trials.csv").open(newline="") as stream:
        rows = [r for r in csv.DictReader(stream) if not first_round or r["round"] == "1"]
    hashes = probe["historical_refs"]()
    groups = {}
    for (number, case, version), row in zip(schedule, rows, strict=True):
        key = (case.name, version)
        if (row["round"], row["case"], row["version"]) != (str(number), *key):
            raise ValueError(f"Missing, duplicate or out-of-order trial: {number} {key}")
        rate = 80 if case.kind.startswith("text") else 200
        completed, sent = int(row["completed"]), int(row["total_sent"])
        if not (int(row["rate"]) == rate and int(row["seconds"]) == 30
                and abs(completed - 30 * rate) <= 0.02 * 30 * rate and completed <= sent
                and abs(float(row["rps"]) - completed / 30) <= 0.050001
                and 0 < float(row["p50_ms"]) <= float(row["p95_ms"]) <= float(row["p99_ms"]) < math.inf
                and 0 < float(row["alloc_B_per_req"]) < math.inf and int(row["bytes"]) > 0):
            raise ValueError(f"Invalid load or timing: {number} {key}")
        for field in ("failures", "errors", "ssr"):
            if int(row[field]):
                raise ValueError(f"Unexpected {field}: {number} {key}")
        work = case.work()
        if (any(int(row[k]) != expected * sent for k, expected in work.items())
                or float(row["sql_per_req"]) != work["countSql"] + work["listSql"]):
            raise ValueError(f"Unexpected loader or query counts: {number} {key}")
        equivalent = (case.name.replace("-lazy", "-eager").replace("-segmented", ""), False)
        digest = row["sha256"]
        if not re.fullmatch("[0-9a-f]{64}", digest) or hashes.setdefault(equivalent, digest) != digest:
            raise ValueError(f"Response mismatch: {number} {key}")
        groups.setdefault(key, []).append(row)
    if len({r["runtime"] for r in rows}) != 1:
        raise ValueError("Runtime changed between trials")
    print(f"{len(rows)} trials, {sum(int(r['completed']) for r in rows):,} timed successes; "
          "rates, response hashes and work counters verified")
    if first_round:
        return
    with (directory / "summary.csv").open(newline="") as stream:
        summaries = list(csv.DictReader(stream))
    count = 0
    for summary in summaries:
        key = summary["case"], summary["version"]
        trials = groups.pop(key)
        if int(summary["rounds"]) != 3 or int(summary["completed"]) != sum(int(r["completed"]) for r in trials):
            raise ValueError(f"Incorrect trial totals: {key}")
        for metric in ("rps", "p50_ms", "p95_ms", "p99_ms", "alloc_B_per_req", "sql_per_req", "bytes"):
            for fn in (min, median, max):
                if float(summary[f"{metric}_{fn.__name__}"]) != fn(float(r[metric]) for r in trials):
                    raise ValueError(f"Incorrect {metric} {fn.__name__}: {key}")
                count += 1
    if groups:
        raise ValueError(f"Missing summaries: {list(groups)}")
    print(f"{len(summaries)} configurations, {count:,} summary fields verified")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--first-round", action="store_true", help="Audit round one only; skip the final summary")
    parser.add_argument("--build", action="store_true", help="Also check the local builds and recorded settings")
    args = parser.parse_args()
    if args.build:
        verify_build(args.directory)
    verify(args.directory, args.first_round)
