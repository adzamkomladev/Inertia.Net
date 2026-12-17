"""Reconcile memory trials against the response schedule and published summary."""
import argparse
import csv
from itertools import product
from pathlib import Path
import runpy
from statistics import median

recovery = runpy.run_path(str(Path(__file__).with_name("recover-memory.py")))
metrics = ("p50Ms", "p95Ms", "p99Ms", "producers", "allocatedPerRequest", "maxLagMs",
           "cpuMs", "gcPauseMs", "idleRss", "idleHeap", "collectedHeap")


def expected_producers(case, offered, seconds, hz):
    # Distinct keys (or successive revisions) in the timed schedule, excluding warmup.
    return {
        "hot": 1,
        "unique": offered,
        "pairs": (offered + 1) // 2,
        "shift": 8 + offered // 5,
        "partial": 3,
        "clear": seconds,
        "expiry": seconds * hz,
    }[case]


def summarize(trials):
    groups = {}
    with trials.open(newline="") as stream:
        for r in csv.DictReader(stream):
            key = r["scenario"], int(r["width"])
            groups.setdefault(key, []).append(r)
    if set(groups) != set(product(recovery["SCENARIOS"], recovery["WIDTHS"])):
        raise ValueError("Incomplete memory schedule")
    for (case, width), rows in groups.items():
        hz = int(rows[0]["hz"])
        offered = 30 * hz * width
        if hz not in (1, 2, 10) or (case == "expiry" and hz > 2):
            raise ValueError(f"Unexpected rate: {case}/{width}")
        if [(int(r["round"]), r["version"]) for r in rows] != [
                (1, "1.13.8"), (1, "1.14.0"), (2, "1.14.0"), (2, "1.13.8"), (3, "1.13.8"), (3, "1.14.0")]:
            raise ValueError(f"Invalid order: {case}/{width}")
        for r in rows:
            if not (r["store"] == "memory" and r["appCpus"] == "0-5" and r["diagnostic"] == "False"
                    and int(r["hz"]) == hz and int(r["seconds"]) == 30 and int(r["idle"]) == 5
                    and int(r["handlers"]) == int(r["offered"]) == int(r["timed"]) == offered
                    and float(r["rps"]) == hz * width and int(r["missedBursts"]) == 0
                    and r["matched"] == r["groupMatched"] == "True"
                    and int(r["bytes"]) == int(rows[0]["bytes"]) > 0
                    and int(r["allocated"]) / offered == float(r["allocatedPerRequest"])
                    and 0 < float(r["p50Ms"]) <= float(r["p95Ms"]) <= float(r["p99Ms"])):
                raise ValueError(f"Invalid measurement: {case}/{width}/{r['round']}/{r['version']}")
            if int(r["producers"]) != expected_producers(case, offered, 30, hz):
                raise ValueError(f"Producer count differs from distinct keys or revisions: {case}/{width}")
        for version in ("1.13.8", "1.14.0"):
            group = [r for r in rows if r["version"] == version]
            summary = dict(scenario=case, width=width, hz=hz, version=version, completions=3 * offered)
            for name in metrics:
                for fn in (min, median, max):
                    summary[f"{name}_{fn.__name__}"] = fn(float(r[name]) for r in group)
            yield summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trials", type=Path)
    parser.add_argument("summary", type=Path)
    parser.add_argument("--write", action="store_true", help="Create the summary instead of checking it")
    args = parser.parse_args()
    summaries = list(summarize(args.trials))
    if args.write:
        with args.summary.open("x", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=summaries[0], lineterminator="\n")
            writer.writeheader()
            writer.writerows(summaries)
    else:
        with args.summary.open(newline="") as stream:
            for expected, actual in zip(summaries, csv.DictReader(stream), strict=True):
                if actual != {k: str(v) for k, v in expected.items()}:
                    raise ValueError(f"Incorrect summary for {expected['scenario']}/{expected['width']}/{expected['version']}")
    print(f"126 trials, {sum(s['completions'] for s in summaries):,} timed responses, "
          f"{len(summaries)} summaries, {len(summaries) * len(metrics) * 3:,} range fields")
