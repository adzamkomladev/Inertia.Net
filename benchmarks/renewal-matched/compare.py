"""Recompute paired tails from raw request schedules, including the actual renewal interval."""
import json
import math
import statistics
import sys
from pathlib import Path

root = Path(sys.argv[1])


def load(name):
    return json.loads((root / (name + ".json")).read_text())


def tails(values):
    values = sorted(values)
    return [values[math.ceil(len(values) * p / 100) - 1] for p in (95, 99)]


env = load("manifest")
summary = load("summary")
rate = env["rate"]
first = rate * env["due"]
modes = ["old", "off", "on"]
rows = {}
for entry in summary:
    key = entry["round"], entry["mode"]
    assert key not in rows
    rows[key] = entry
assert len(rows) == len(env["order"])

print("round,slice,requests,mode,p95_ms,p99_ms,scheduled_p95_ms,scheduled_p99_ms")
groups = {}
for n in range(1, len(rows) // 3 + 1):
    trials = {mode: load(f"{n}-{mode}") for mode in modes}
    on = trials["on"]
    stores = on["end"]["sample"]["storedAt"]
    assert len(stores) == env["targets"]
    last = math.ceil((max(stores) / 1e6 - on["start"]) * rate / 1000)
    count = rate * env["seconds"]
    assert first < last <= count
    for label, lo, hi in [("all", 0, count), ("due", first, first + rate), ("wave", first, last)]:
        for mode, trial in trials.items():
            samples = trial["samples"][lo:hi]
            assert len(samples) == hi - lo
            pair = tails(s["ms"] for s in samples)
            scheduled = tails(s["ms"] + s["lag"] for s in samples)
            if label != "wave":
                stats = rows[n, mode]["latencyMs" if label == "all" else "dueSecondMs"]
                assert pair == [stats["p95"], stats["p99"]]
            values = pair + scheduled
            groups.setdefault((label, mode), []).append(values)
            print(n, label, len(samples), mode, *values, sep=",")
for (label, mode), values in groups.items():
    for fn in (min, statistics.median, max):
        print(fn.__name__, label, "", mode, *map(fn, zip(*values)), sep=",")
