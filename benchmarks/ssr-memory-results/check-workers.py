"""Reconcile offered slots, HTTP results and pool events before reporting medians."""
import csv
from itertools import product
from math import isclose, isfinite
from pathlib import Path
from statistics import median
import sys


def check(source, http=False, rounds=3):
    rates = (dict.fromkeys(("node-sidecar", "node-managed", "bun-sidecar", "bun-managed"), 800)
             if http else {"v8": 1500, "quickjs": 180})
    trials = {}
    with source.open() as stream:
        for line, row in enumerate(csv.DictReader(stream), 2):
            key = row["engine"], int(row["cap"]), row["pool"], int(row["round"])
            engine, cap, pool, _ = key
            n = {k: float(v) for k, v in row.items() if k not in ("engine", "pool")}
            if key in trials or not all(isfinite(v) and v >= 0 for v in n.values()):
                raise ValueError(f"{line}: duplicate or invalid value: {key}")
            served = n["completed"] + n["drain"]
            grown = n["warm_grow"] + n["grow"]
            if not (n["seconds"] >= 30 and n["idle_seconds"] >= 15
                    and all(n[k].is_integer() for k in ("offered", "completed", "drain", "dropped",
                            "queue_samples", "queue_ge_1ms", "warm_grow", "grow", "retire", "idle_retire", "replacements"))
                    and (engine == "quickjs" or n["replacements"] == 0)
                    and n["rate"] == rates[engine]
                    and (not http or (n["max_active_per_endpoint"] == 1 and n["renderer_cores"] > 0))
                    and n["rate"] * n["seconds"] == n["offered"] == served + n["dropped"]
                    and n["errors"] == 0 and n["completed"] > 0
                    and isclose(n["completed"] / n["seconds"], n["rps"], abs_tol=0.000051)
                    and 0 < n["p50_ms"] <= n["p95_ms"] <= n["p99_ms"]
                    and n["queue_ge_1ms"] <= n["queue_samples"] <= served + 1
                    and 0 < n["app_cores"] <= 6.1 and 0 < n["driver_cores"] <= 2.1
                    and min(n["peak_mib"], n["end_mib"], n["idle_mib"]) > 0
                    and (pool == "adaptive" or grown == 0)
                    and 0 <= grown - n["retire"] < cap
                    and grown == n["retire"] + n["idle_retire"]):
                raise ValueError(f"{line}: accounting, measurement or retirement mismatch: {row}")
            trials[key] = n
    if len({(n["seconds"], n["idle_seconds"]) for n in trials.values()}) > 1:
        raise ValueError("Mismatched measurement or idle windows")
    expected = set(product(rates, (1, 2, 4, 6, 8, 10), ("fixed",) if http else ("fixed", "adaptive"), range(1, rounds + 1)))
    if trials.keys() != expected:
        raise ValueError(f"Missing: {sorted(expected - trials.keys())}; extra: {sorted(trials.keys() - expected)}")
    return trials


def summarize(runs):
    fields = ("rps", "dropped", "p50_ms", "p95_ms", "p99_ms", "lag_p99_ms", "app_cores",
              "driver_cores", "queue_mean_ms", "queue_ge_1ms", "peak_mib", "idle_mib",
              "warm_grow", "grow", "retire", "idle_retire", "replacements")
    for key in sorted({k[:3] for k in runs}):
        samples = [v for k, v in runs.items() if k[:3] == key]
        engine, cap, pool = key
        row = dict(engine=engine, cap=cap, pool=pool, trials=len(samples),
                   high_lag_trials=sum(v["lag_p99_ms"] > 25 for v in samples))
        for field in fields + (("renderer_cores",) if "renderer_cores" in samples[0] else ()):
            values = [v[field] for v in samples]
            for fn in (min, median, max):
                row[f"{field}_{fn.__name__}"] = fn(values)
        yield row


if __name__ == "__main__":
    runs = check(Path(sys.argv[1]), "--http" in sys.argv)
    if "--csv" in sys.argv:
        rows = list(summarize(runs))
        writer = csv.DictWriter(sys.stdout, fieldnames=rows[0], lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
        sys.exit(0)
    print(len(runs), "trials verified")
    for field in ("offered", "completed", "drain", "dropped", "errors", "grow", "warm_grow", "idle_retire", "replacements"):
        print(field, int(sum(r[field] for r in runs.values())))
    fields = ("rps", "dropped", "p50_ms", "p95_ms", "p99_ms", "lag_p99_ms", "app_cores",
              "driver_cores", "queue_mean_ms", "peak_mib", "idle_mib")
    print("engine cap pool", *fields)
    for key in sorted({k[:3] for k in runs}):
        print(*key, *(round(median(runs[*key, i][f] for i in range(1, 4)), 2) for f in fields))
