"""Summarize one HTTP run's raw CSVs. Retain each file's runner identity."""
import argparse
import csv
from pathlib import Path
from collections import defaultdict
import statistics
import sys


def summarize(path):
    with path.open() as source:
        rows = list(csv.DictReader(source))
    if not rows:
        raise ValueError(f"No measurements in {path}")
    metrics = ("rps", "p50_ms", "p95_ms", "p99_ms", "cpu_ms", "ready_mib", "median_mib", "peak_mib",
               "host_peak_mib", "sidecar_peak_mib", "managed_bytes_per_request", "managed_heap_mib", "gc_pause_ms")
    keys = ("framework", "page", "workers", "mode", "rate")
    groups = defaultdict(list)
    for row in rows:
        groups[tuple(row[key] for key in keys) + (row["engine"],)].append(row)
    expected_rounds = {row["round"] for row in rows}
    medians = {}
    for group, configs in groups.items():
        rounds = {row["round"] for row in configs}
        if rounds != expected_rounds or len(configs) != len(rounds):
            raise ValueError(f"Missing or duplicate rounds for {group} in {path}")
        if any(int(row["requests"]) < 1 or int(row["samples"]) < 1 for row in configs):
            raise ValueError(f"Empty round for {group} in {path}")
        if len({row["html_sha256"] for row in configs}) != 1:
            raise ValueError(f"Different response HTML for {group} in {path}")
        medians[group] = {key: round(statistics.median(float(row[key]) for row in configs), 4) for key in metrics}
        medians[group]["retries"] = sum(int(row.get("retries", 0)) for row in configs)
    for group, measured in sorted(medians.items()):
        baseline = medians.get((*group[:-1], "off"))
        deltas = {f"delta_{key}": round(measured[key] - baseline[key], 4) if baseline else ""
                  for key in ("ready_mib", "median_mib", "peak_mib")}
        yield dict(zip((*keys, "engine"), group), rounds=len(expected_rounds), **measured, **deltas)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    args = parser.parse_args()
    summary = list(summarize(args.csv))
    writer = csv.DictWriter(sys.stdout, fieldnames=summary[0], lineterminator="\n")
    writer.writeheader()
    writer.writerows(summary)
