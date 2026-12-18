import argparse
import csv
import gzip
from itertools import groupby
from math import ceil
from pathlib import Path
from statistics import median


root = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("--local", action="store_true")
parser.add_argument("--write", action="store_true")
args = parser.parse_args()
arms = {
    "sparse-scan": (4096, 95904),
    "sparse-index": (4096, 95904),
    "dense-scan": (100000, 0),
    "dense-index": (100000, 0),
    "redis-small": (4096, 0),
    "redis-scan": (4096, 95904),
    "redis-index": (4096, 95904),
    "redis-empty": (0, 100000),
}
if args.local:
    root /= "local"
    arms = {name: counts for name, counts in arms.items() if not name.startswith("redis-")}


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def summarize(arm, trial, position, rows):
    targets, others = arms[arm]
    fills, clears, totals, scans = [], [], [], []
    elapsed = 0
    for cycle, row in enumerate(rows):
        x = {k: int(v) for k, v in row.items() if k != "arm"}
        require((x["round"], x["position"], x["cycle"]) == (trial, position, cycle), row)
        require((x["targets"], x["others"]) == (targets, others), row)
        require(x["hz"] == 1_000_000_000, row)
        if args.local:
            require("scan" not in x and "unlink" not in x, row)
            x["scan"] = 0
        elif arm in {"redis-small", "redis-scan", "redis-empty"}:
            require(x["unlink"] == targets + 1, row)
        else:
            require(x["unlink"] == (targets if arm == "redis-index" else 0), row)
        require(x["scan"] > 0 if arm in {"redis-small", "redis-scan", "redis-empty"} else x["scan"] == 0, row)
        fill, clear = x["fill_ticks"] / 1e6, x["clear_ticks"] / 1e6
        require(fill > 0 and clear > 0 and elapsed < 30000, row)
        require(x["elapsed_ms"] - elapsed + 1 >= fill + clear, row)
        elapsed = x["elapsed_ms"]
        fills.append(fill)
        clears.append(clear)
        totals.append(fill + clear)
        scans.append(x["scan"])
    require(elapsed >= 30000, (arm, trial, elapsed))
    p95 = sorted(clears)[ceil(0.95 * len(clears)) - 1]
    return [median(clears), p95, median(fills), median(totals)] + ([] if args.local else [median(scans)])


summary = "arm,round,cycles,clear_ms,clear_p95_ms,fill_ms,fill_plus_clear_ms"
summary += "\n" if args.local else ",scan_calls\n"
with gzip.open(root / "cycles.csv.gz", "rt") as source:
    groups = groupby(csv.DictReader(source), key=lambda r: (r["round"], r["arm"]))
    trials = {arm: [] for arm in arms}
    for trial in range(1, 4):
        for position, arm in enumerate(reversed(arms) if trial == 2 else arms, 1):
            key, group = next(groups)
            require(key == (str(trial), arm), key)
            rows = list(group)
            values = summarize(arm, trial, position, rows)
            trials[arm].append(values)
            summary += f"{arm},{trial},{len(rows)}," + ",".join(f"{v:.4f}" for v in values) + "\n"
    require(next(groups, None) is None, "extra trials")
for arm, values in trials.items():
    summary += f"{arm},median,," + ",".join(f"{median(col):.4f}" for col in zip(*values)) + "\n"

path = root / "summary.csv"
if args.write:
    path.write_text(summary)
else:
    require(path.read_text() == summary, "summary does not match cycles")
print(summary, end="")
