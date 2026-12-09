"""Generate animated chart data in the SSR benchmark guide from the recorded CSV."""
import csv
import json
from collections import defaultdict
from itertools import product
from pathlib import Path
from statistics import median


HERE = Path(__file__).resolve().parent
DOC = HERE.parents[1] / "docs" / "Inertia.Net.Docs" / "content" / "docs" / "ssr-benchmarks.mdx"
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

    expected = set(product(WORKLOADS, WORKERS, BUILDS, RENDERERS, ("off", "cached", "prewarmed")))
    if set(result) != expected:
        raise ValueError(f"Unexpected benchmark matrix. Missing: {expected - set(result)}")
    for (path, workers, _, _, _), runs in result.items():
        if len(runs) != 3 or {row["round"] for row in runs} != {"1", "2", "3"}:
            raise ValueError(f"Expected three distinct rounds at {path} with {workers} workers")
        if any(int(row["todo_rows"]) != WORKLOADS[path][1] for row in runs):
            raise ValueError(f"Unexpected rendered row count at {path}")
    for path in WORKLOADS:
        if len({row["bytes"] for key, runs in result.items() if key[0] == path for row in runs}) != 1:
            raise ValueError(f"SSR response lengths differ across configurations at {path}")
    return result


def chart(rows, path, workers, build, title, unit, field, series, lower_is_better=True, indent="      "):
    def value(renderer, caches):
        if isinstance(caches, str):
            caches = (caches,)
        return round(median(float(row[field]) for cache in caches for row in rows[path, workers, build, renderer, cache]), 2)

    def js(item):
        return json.dumps(item, ensure_ascii=False)

    lines = [f"{indent}<Bars", f"{indent}  title={js(title)}", f"{indent}  unit={js(unit)}"]
    if lower_is_better:
        lines.append(f"{indent}  lowerIsBetter")
    if len(series) > 1:
        lines.append(f"{indent}  series={{[")
        lines.extend(f"{indent}    {js(dict(label=label, color=color))}," for _, label, color in series)
        lines.append(f"{indent}  ]}}")
    lines.append(f"{indent}  data={{[")
    for renderer, label in RENDERERS.items():
        values = [value(renderer, cache) for cache, _, _ in series]
        item = dict(label=label, value=values[0]) if len(values) == 1 else dict(label=label, values=values)
        lines.append(f"{indent}    {js(item)},")
    lines.extend([f"{indent}  ]}}", f"{indent}/>"])
    return "\n".join(lines)


def main():
    rows = read()
    uncached = ("off", "Uncached", "var(--muted-foreground)")
    cached = ("cached", "Cache fill", "var(--primary)")
    prewarmed = ("prewarmed", "Prewarmed", "var(--info)")
    # Cached and prewarmed runs have the same steady state; one median over all six trials is less noisy.
    cached_throughput = [(("cached", "prewarmed"), "Cached", "var(--primary)")]
    tabs = ['<Tabs label="Workers">']
    for workers in WORKERS:
        worker_label = f"{workers} worker" if workers == 1 else f"{workers} workers"
        tabs.extend([f'  <Tab label="{worker_label}">', "", '    <Tabs label="Benchmark route">'])
        for path, (label, count) in WORKLOADS.items():
            response = "Home page" if not count else f"{count:,} rendered todo rows"
            tabs.extend([
                f'      <Tab label="{label}">',
                "",
                f"`GET {path}` · {response}",
                "",
                '        <Tabs label=".NET build" className="my-0 rounded-none border-0">',
            ])
            for build, build_name in BUILDS.items():
                tabs.extend([
                    f'        <Tab label="{build_name}">',
                    chart(rows, path, workers, build, "Uncached SSR", "ms per visit", "repeat_p50_ms", [uncached], indent="          "),
                    chart(rows, path, workers, build, "Uncached throughput", "req/s", "rps", [uncached], lower_is_better=False, indent="          "),
                    chart(rows, path, workers, build, "First visit with SSR caching", "ms per visit", "first_ms", [cached, prewarmed], indent="          "),
                    chart(rows, path, workers, build, "Cached throughput", "req/s", "rps", cached_throughput, lower_is_better=False, indent="          "),
                    chart(rows, path, workers, build, "Peak process memory", "MiB", "peak_mib", [uncached, cached, prewarmed], indent="          "),
                    "        </Tab>",
                ])
            tabs.extend(["        </Tabs>", "      </Tab>"])
        tabs.extend(["    </Tabs>", "  </Tab>"])
    tabs.append("</Tabs>")
    start_marker = "{/* Benchmark tabs start */}"
    end_marker = "{/* Benchmark tabs end */}"
    before, remainder = DOC.read_text().split(start_marker, 1)
    _, after = remainder.split(end_marker, 1)
    DOC.write_text(before + start_marker + "\n\n" + "\n".join(tabs) + "\n\n" + end_marker + after)


if __name__ == "__main__":
    main()
