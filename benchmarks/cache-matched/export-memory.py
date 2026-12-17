"""Export an audited single-host memory run, including deadline misses, without host identifiers."""
import argparse
import csv
from itertools import product
from pathlib import Path
import runpy
import sys

recovery = runpy.run_path(str(Path(__file__).with_name("recover-memory.py")))
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("files", nargs="+", type=Path)
parser.add_argument("--rejected", action="store_true", help="Export failed six-trial retry groups only")
args = parser.parse_args()
rows = [r for path in args.files for r in recovery["read"](path)]
groups = list(product(recovery["SCENARIOS"], recovery["WIDTHS"]))
if len({r["host"] for r in rows}) != 1 or (not args.rejected and len(rows) != 126):
    raise ValueError("Expected one host and a complete matrix unless exporting rejected retries")
valid = {}
for key in groups:
    tests = [r for r in rows if (r["scenario"], r["width"]) == key]
    if not tests and args.rejected:
        continue
    if len(tests) != 6:
        raise ValueError(f"Expected six trials for {key}")
    valid[key] = recovery["matched"](key, tests)
    if args.rejected and valid[key]:
        raise ValueError(f"Cannot export a matched group as rejected: {key}")

writer = None
for r in rows:
    server, = r["servers"]
    if (r["timed"] > r["offered"] or r["timed"] / r["seconds"] != r["rps"]
            or server["producers"] != r["producers"] or len(r["rssKiB"]) != r["seconds"]):
        raise ValueError(f"Invalid work counters: {r['scenario']}, {r['width']}")
    row = {k: v for k, v in r.items() if k not in ("host", "calls", "servers", "rssKiB")}
    row["groupMatched"] = valid[r["scenario"], r["width"]]
    row.update({k: v for k, v in server.items() if k not in ("producers", "metrics")})
    row["sampledPeakKiB"] = max(s[0] for s in r["rssKiB"])
    if writer is None:
        writer = csv.DictWriter(sys.stdout, fieldnames=row, lineterminator="\n")
        writer.writeheader()
    writer.writerow(row)
