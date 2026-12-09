"""Generate the SSR benchmark figures from the recorded CSV (requires matplotlib)."""
import csv
from collections import defaultdict
from pathlib import Path
from statistics import median

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.ticker import MaxNLocator


HERE = Path(__file__).resolve().parent
IMAGES = HERE.parents[1] / "docs" / "Inertia.Net.Docs" / "wwwroot" / "benchmarks"
RENDERERS = {
    "v8": "V8 · embedded",
    "quickjs": "QuickJS · embedded",
    "node-sidecar": "Node.js · sidecar",
    "bun-sidecar": "Bun · sidecar",
    "node-managed": "Node.js · managed",
    "bun-managed": "Bun · managed",
}
PANELS = (("/", "jit"), ("/", "aot"), ("/todos", "jit"), ("/todos", "aot"))
COLORS = ("#315b84", "#0b796b")


def read():
    result = defaultdict(list)
    with (HERE / "render-cache.csv").open(newline="") as source:
        for row in csv.DictReader(source):
            result[row["path"], row["build"], row["renderer"], row["cache"]].append(row)
    return result


def chart(rows, filename, title, caption, field, series):
    fig, grid = plt.subplots(2, 2, figsize=(12, 8.3), sharex=True, sharey=True)
    fig.subplots_adjust(left=0.16, right=0.96, top=0.83, bottom=0.12, wspace=0.23, hspace=0.46)
    fig.suptitle(title, x=0.16, y=0.965, ha="left", fontsize=24, fontweight="bold", color="#122438")
    fig.text(0.16, 0.912, caption, color="#3a526a", fontsize=12)

    for axis, (path, build) in zip(grid.flat, PANELS, strict=True):
        axis.set_title(f"{path}   ·   {'JIT' if build == 'jit' else 'Native AOT'}", loc="left", pad=10, fontweight="bold")
        axis.set_axisbelow(True)
        axis.grid(axis="x", color="#dbe4ec", linewidth=0.8)
        axis.spines[:].set_visible(False)
        paired = len(series) > 1
        for index, (cache, label) in enumerate(series):
            positions = [pos + (index - 0.5) * 0.34 if paired else pos for pos in range(len(RENDERERS))]
            values = [median(float(row[field]) for row in rows[path, build, engine, cache]) for engine in RENDERERS]
            bars = axis.barh(positions, values, height=0.30 if paired else 0.52, color=COLORS[index], label=label)
            axis.bar_label(bars, labels=[f"{value:.2f}" for value in values], padding=4, fontsize=9, color="#122438")

        axis.set_yticks(range(len(RENDERERS)), RENDERERS.values(), fontsize=10)
        axis.tick_params(axis="both", which="both", length=0, colors="#3a526a", labelbottom=True)
        axis.xaxis.set_major_locator(MaxNLocator(5))
        axis.set_xlabel("milliseconds", fontsize=10, color="#3a526a")
        axis.margins(x=0.22)

    grid[0, 0].invert_yaxis()
    if len(series) > 1:
        handles, labels = grid[0, 0].get_legend_handles_labels()
        fig.legend(handles, labels, frameon=False, loc="lower left", bbox_to_anchor=(0.153, 0.018), ncol=2)
    fig.text(0.96, 0.015, "In-process Node.js and Bun are unavailable.", ha="right", fontsize=9, color="#3a526a")
    fig.savefig(IMAGES / filename, dpi=160, facecolor="white")
    plt.close(fig)


def main():
    IMAGES.mkdir(parents=True, exist_ok=True)
    rows = read()
    chart(rows, "ssr-uncached.png", "Uncached SSR", "HTTP p50 at 50 requests/s · Same React bundle · Lower is faster",
          "p50_ms", [("off", "Uncached")])
    chart(rows, "ssr-cache-prewarm.png", "First HTML visit with SSR caching", "Milliseconds from request to full HTML · Lower is faster",
          "first_ms", [("cached", "Cached · first visit fills"), ("prewarmed", "Cached and prewarmed")])


if __name__ == "__main__":
    main()
