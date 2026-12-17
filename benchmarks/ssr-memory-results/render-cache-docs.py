"""Generate animated chart data in the SSR benchmark guide from the recorded CSV."""
import csv
import json
import math
from collections import defaultdict
from itertools import product
from pathlib import Path
from statistics import median


HERE = Path(__file__).resolve().parent
OUTPUT = HERE.parents[1] / "docs" / "Inertia.Net.Docs" / "ClientApp" / "lib" / "generated-ssr-benchmarks.json"
CACHE_MODES = ("off", "cached", "prewarmed", "behind", "prewarmed-behind")
RENDERERS = {
    "v8": "V8 · embedded",
    "quickjs": "QuickJS · embedded",
    "node-sidecar": "Node.js · sidecar",
    "bun-sidecar": "Bun · sidecar",
    "node-managed": "Node.js · managed",
    "bun-managed": "Bun · managed",
}
WORKLOADS = {
    "/": ("Home", 0),
    "/todos": ("25 todos", 25),
    "/todos?perPage=100": ("100 todos", 100),
    "/todos?perPage=1000": ("1,000 todos", 1000),
}
BUILDS = {"jit": "JIT", "aot": "Native AOT"}
WORKERS = (1, 4, 10)
# Each published CPU split declares its complete measurement scope. Never infer a missing point from another host.
MATRICES = {
    (2, 2): ("render-cache.csv", WORKLOADS, WORKERS, BUILDS),
    (6, 2): ("render-cache-6-2.csv", WORKLOADS, WORKERS, BUILDS),
}


def read(source_path, cpus, paths, worker_counts, builds):
    result = defaultdict(list)
    with source_path.open(newline="") as source:
        reader = csv.DictReader(source)
        # Only the original Actions run predates affinity columns. Its four vCPUs were split evenly.
        fields = set(reader.fieldnames or ())
        legacy = source_path.name == "render-cache.csv" and cpus == (2, 2) and fields.isdisjoint({"app_vcpus", "driver_vcpus"})
        if not legacy and not {"app_vcpus", "driver_vcpus", "seconds", "completed", "load_p50_ms", "load_p95_ms", "load_p99_ms"} <= fields:
            raise ValueError(f"Missing CPU or load measurements in {source_path}")
        for row in reader:
            if not legacy:
                if (int(row["app_vcpus"]), int(row["driver_vcpus"])) != cpus:
                    raise ValueError(f"Unexpected CPU split in {source_path}")
                completed, seconds = int(row["completed"]), int(row["seconds"])
                if completed <= 0 or seconds < 5 or not math.isclose(completed / seconds, float(row["rps"]), abs_tol=0.051):
                    raise ValueError(f"Invalid completion rate in {source_path}")
                if not 0 < float(row["load_p50_ms"]) <= float(row["load_p95_ms"]) <= float(row["load_p99_ms"]) < math.inf:
                    raise ValueError(f"Invalid load percentiles in {source_path}")
            result[row["path"], int(row["workers"]), row["build"], row["renderer"], row["cache"]].append(row)

    expected = set(product(paths, worker_counts, builds, RENDERERS, CACHE_MODES))
    if set(result) != expected:
        missing, extra = sorted(expected - result.keys()), sorted(result.keys() - expected)
        raise ValueError(f"Unexpected benchmark matrix in {source_path}. "
                         f"Missing {len(missing)}: {missing[:3]}; extra {len(extra)}: {extra[:3]}")
    for (path, workers, build, renderer, cache), runs in result.items():
        rounds = sorted(row["round"] for row in runs)
        if rounds != ["1", "2", "3"]:
            raise ValueError(f"Expected rounds 1, 2, 3 at {path} with {workers} workers, "
                             f"{build}, {renderer}, {cache}; got {rounds}")
        if any(int(row["todo_rows"]) != WORKLOADS[path][1] for row in runs):
            raise ValueError(f"Unexpected rendered row count at {path}")
        for row in runs:
            first, html = int(row["first_bytes"]), int(row["bytes"])
            if not (0 < first < html if cache == "behind" else 0 < first == html):
                raise ValueError(f"Unexpected first response size for {cache} at {path}")
    for path in paths:
        if len({row["bytes"] for key, runs in result.items() if key[0] == path for row in runs}) != 1:
            raise ValueError(f"SSR response lengths differ across configurations at {path}")
    return result


def medians(cpus, filename, paths, worker_counts, builds):
    rows = read(HERE / filename, cpus, paths, worker_counts, builds)
    for path, workers, build, renderer, cache in product(paths, worker_counts, builds, RENDERERS, CACHE_MODES):
        trials = rows[path, workers, build, renderer, cache]
        sample = dict(app_vcpus=cpus[0], driver_vcpus=cpus[1], path=path, workers=workers, build=build, renderer=renderer, cache=cache)
        for field in ("first_ms", "repeat_p50_ms", "rps", "ready_ms", "peak_mib", "first_bytes"):
            values = [float(trial[field]) for trial in trials]
            if any(not math.isfinite(value) or value <= 0 for value in values):
                raise ValueError(f"Invalid {field} for {sample}")
            if field == "first_bytes":
                sample["first_kib"] = round(median(values) / 1024, 2)
            else:
                sample[field] = round(median(values), 2)
        for field in ("load_p50_ms", "load_p95_ms", "load_p99_ms"):
            sample[field] = round(median(float(trial[field]) for trial in trials), 2) if field in trials[0] else None
        yield sample


def main():
    samples = [sample for cpus, matrix in MATRICES.items() for sample in medians(cpus, *matrix)]

    # Keep one sample per line so the next benchmark diff can be reviewed by configuration.
    labels = dict(routes={path: name for path, (name, _) in WORKLOADS.items()}, builds=BUILDS, renderers=RENDERERS)
    header = json.dumps(labels, ensure_ascii=False, indent=2).removesuffix("\n}")
    body = ",\n".join("    " + json.dumps(sample) for sample in samples)
    OUTPUT.write_text(header + ',\n  "samples": [\n' + body + "\n  ]\n}\n", encoding="utf-8")


if __name__ == "__main__":
    main()
