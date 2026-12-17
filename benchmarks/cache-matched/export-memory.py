"""Export an audited single-host memory run, including deadline misses, without host identifiers."""
import csv
from itertools import product
from pathlib import Path
import runpy
import sys

recovery = runpy.run_path(str(Path(__file__).with_name("recover-memory.py")))
rows = recovery["read"](Path(sys.argv[1]))
groups = list(product(recovery["SCENARIOS"], recovery["WIDTHS"]))
if len(rows) != 126 or len({r["host"] for r in rows}) != 1:
    raise ValueError("Expected 126 single-host trials")
valid = {}
for key in groups:
    tests = [r for r in rows if (r["scenario"], r["width"]) == key]
    if len(tests) != 6:
        raise ValueError(f"Expected six trials for {key}")
    valid[key] = recovery["matched"](key, tests)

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
