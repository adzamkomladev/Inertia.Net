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


def read():
    result = defaultdict(list)
    with (HERE / "render-cache.csv").open(newline="") as source:
        for row in csv.DictReader(source):
            result[row["path"], int(row["workers"]), row["build"], row["renderer"], row["cache"]].append(row)

    expected = set(product(WORKLOADS, WORKERS, BUILDS, RENDERERS, CACHE_MODES))
    if set(result) != expected:
        raise ValueError(f"Unexpected benchmark matrix. Missing: {expected - set(result)}")
    for (path, workers, _, _, cache), runs in result.items():
        if len(runs) != 3 or {row["round"] for row in runs} != {"1", "2", "3"}:
            raise ValueError(f"Expected three distinct rounds at {path} with {workers} workers")
        if any(int(row["todo_rows"]) != WORKLOADS[path][1] for row in runs):
            raise ValueError(f"Unexpected rendered row count at {path}")
        for row in runs:
            first, html = int(row["first_bytes"]), int(row["bytes"])
            if not (0 < first < html if cache == "behind" else first == html):
                raise ValueError(f"Unexpected first response size for {cache} at {path}")
    for path in WORKLOADS:
        if len({row["bytes"] for key, runs in result.items() if key[0] == path for row in runs}) != 1:
            raise ValueError(f"SSR response lengths differ across configurations at {path}")
    return result


def main():
    rows = read()
    samples = []
    for path, workers, build, renderer, cache in product(WORKLOADS, WORKERS, BUILDS, RENDERERS, CACHE_MODES):
        trials = rows[path, workers, build, renderer, cache]
        sample = dict(path=path, workers=workers, build=build, renderer=renderer, cache=cache)
        for field in ("first_ms", "repeat_p50_ms", "rps", "ready_ms", "peak_mib", "first_bytes"):
            values = [float(trial[field]) for trial in trials]
            if any(not math.isfinite(value) or value <= 0 for value in values):
                raise ValueError(f"Invalid {field} for {sample}")
            if field == "first_bytes":
                sample["first_kib"] = round(median(values) / 1024, 2)
            else:
                sample[field] = round(median(values), 2)
        samples.append(sample)

    # Keep one sample per line so the next benchmark diff can be reviewed by configuration.
    labels = dict(routes={path: name for path, (name, _) in WORKLOADS.items()}, builds=BUILDS, renderers=RENDERERS)
    header = json.dumps(labels, ensure_ascii=False, indent=2).removesuffix("\n}")
    body = ",\n".join("    " + json.dumps(sample) for sample in samples)
    OUTPUT.write_text(header + ',\n  "samples": [\n' + body + "\n  ]\n}\n", encoding="utf-8")


if __name__ == "__main__":
    main()
