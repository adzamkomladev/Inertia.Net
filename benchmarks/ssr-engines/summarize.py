#!/usr/bin/env python3
"""Turns the JSON lines in results/*.jsonl (or the files given) into markdown tables: median [min-max] across repeats."""
import glob
import json
import os
import statistics
import sys
from collections import defaultdict


def load(paths):
    rows = []
    for path in paths:
        with open(path) as f:
            for line in f:
                line = line.strip()
                if line.startswith("{"):
                    rows.append(json.loads(line))
    return rows


def cell(values, digits=0, spread=True):
    values = [v for v in values if v is not None]
    if not values:
        return "–"
    fmt = f"{{:,.{digits}f}}"
    med = fmt.format(statistics.median(values))
    if not spread or len(values) == 1:
        return med
    return f"{med} [{fmt.format(min(values))}–{fmt.format(max(values))}]"


def page_key(page):
    name, _, n = page.partition("-")
    return (name, int(n) if n.isdigit() else 0)


def label(r):
    name = f"{r['engine']} {r['variant']}"
    if r.get("instances"):
        name += f" ×{r['instances']}"
    if r.get("tag"):
        name += f" ({r['tag']})"
    return name


def table(header, rows):
    out = ["| " + " | ".join(header) + " |", "|" + "|".join("---" if i == 0 else "---:" for i in range(len(header))) + "|"]
    out += ["| " + " | ".join(str(c) for c in row) + " |" for row in rows]
    return "\n".join(out)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    paths = sys.argv[1:] or sorted(glob.glob(os.path.join(here, "results", "*.jsonl")))
    rows = load(paths)
    runs = [r for r in rows if r.get("kind") == "run" and r.get("status", "ok") == "ok"]
    errors = [r for r in rows if r.get("status") == "error" and r.get("kind") != "leak"]
    leaks = [r for r in rows if r.get("kind") == "leak"]
    colds = [r for r in rows if r.get("kind") == "cold"]
    print(f"Source: {', '.join(os.path.relpath(p) for p in paths)} ({len(runs)} runs, {len(colds)} cold-start lines).\n")
    print("Cells are median [min–max] across repeats; n = repeats. Latency is per render on one worker; renders/s is the total over all workers.\n")

    groups = defaultdict(list)
    for r in runs:
        groups[(r["framework"], r["page"], label(r), r["threads"])].append(r)
    order = lambda k: (k[0], page_key(k[1]), k[2], k[3])
    for framework, page in sorted({(k[0], k[1]) for k in groups}, key=lambda fp: (fp[0], page_key(fp[1]))):
        keys = sorted((k for k in groups if k[0] == framework and k[1] == page), key=order)
        print(f"## {framework} / {page}\n")
        print(table(["engine variant", "threads", "n", "p50 µs", "p99 µs", "renders/s", "CPU µs/render", "of which driver / sidecar", "RSS after MiB", "peak RSS MiB"], [
            [k[2], k[3], len(g := groups[k]), cell([r["p50_us"] for r in g]), cell([r["p99_us"] for r in g]),
             cell([r["renders_per_s"] for r in g]), cell([r["cpu_us_per_render"] for r in g]),
             "–" if g[0].get("cpu_child_us_per_render") is None else
             f"{cell([r['cpu_self_us_per_render'] for r in g], spread=False)} / {cell([r['cpu_child_us_per_render'] for r in g], spread=False)}",
             cell([r["rss_after_mib"] for r in g], spread=False), cell([r["rss_peak_mib"] for r in g], spread=False)]
            for k in keys]))
        print()

    print("## Memory (medians)\n")
    mem = defaultdict(list)
    for r in runs:
        mem[(r["framework"], r["page"], label(r), r["threads"])].append(r)
    print(table(["framework/page", "engine variant", "threads", "before init", "after init", "after warmup", "peak", "after",
                 "child after", "JS heap init→after", "heap growth B/render", "alloc B/render", "init ms", "first render ms"], [
        [f"{k[0]}/{k[1]}", k[2], k[3]] + [cell([r.get(f) for r in g], 1, spread=False) for f in
            ("rss_before_init_mib", "rss_after_init_mib", "rss_after_warmup_mib", "rss_peak_mib", "rss_after_mib", "child_rss_after_mib")]
        + [f"{cell([r.get('engine_heap_after_init_mib') for r in g], 1, False)} → {cell([r.get('engine_heap_after_mib') for r in g], 1, False)}",
           cell([r.get("engine_heap_growth_bytes_per_render") for r in g], spread=False),
           cell([r.get("alloc_bytes_per_render") for r in g], spread=False),
           cell([r.get("init_ms") for r in g], 1, False), cell([r.get("first_render_ms") for r in g], 1, False)]
        for k, g in sorted(mem.items(), key=lambda kv: order(kv[0]))]))
    print()

    firsts = [r for r in rows if r.get("kind") == "first"]
    if firsts:
        print("## Single render in a fresh process (`first`)\n")
        print(table(["framework/page", "engine variant", "init ms", "first render ms", "RSS after MiB", "out bytes", "sha256"], [
            [f"{r['framework']}/{r['page']}", label(r), r["init_ms"], r["first_render_ms"], r["rss_after_mib"], r["out_bytes"], r["sha256"][:12]]
            for r in sorted(firsts, key=lambda r: (r["framework"], page_key(r["page"]), label(r)))]))
        print()

    if colds:
        print("## Cold start: process start → first successful render\n")
        cg = defaultdict(list)
        for r in colds:
            cg[(r["framework"], r["page"], label(r))].append(r)
        print(table(["framework/page", "engine variant", "samples", "cold ms", "in-process init ms", "first render ms", "RSS after first MiB"], [
            [f"{k[0]}/{k[1]}", k[2], sum(r["samples"] for r in g),
             cell([ms for r in g for ms in r["cold_ms"]], 1), cell([r["init_ms_median"] for r in g], 1, False),
             cell([r["first_render_ms_median"] for r in g], 1, False), cell([r["rss_after_first_mib_median"] for r in g], 1, False)]
            for k, g in sorted(cg.items(), key=lambda kv: (kv[0][0], page_key(kv[0][1]), kv[0][2]))]))
        print()

    if leaks:
        print("## Leak check: engine heap in `reuse` mode (one thread)\n")
        print(table(["framework/page", "engine variant", "status", "renders", "heap init MiB", "heap at checkpoints MiB", "growth B/render", "RSS after MiB"], [
            [f"{r['framework']}/{r['page']}", label(r), r["status"], r["renders_total"], f"{r['heap_init_bytes'] / 1048576:.1f}",
             ", ".join(f"{k}: {v / 1048576:.1f}" for k, v in r["heap_bytes_at"].items()),
             "–" if r["growth_bytes_per_render"] is None else f"{r['growth_bytes_per_render']:,.0f}", r["rss_after_mib"]]
            for r in sorted(leaks, key=lambda r: (r["framework"], label(r)))]))
        print()

    if errors:
        print("## Failed runs (each still a measured row)\n")
        print(table(["framework/page", "engine variant", "threads", "renders before failure", "JS heap init→at failure MiB", "heap growth B/render", "error"], [
            [f"{r['framework']}/{r['page']}", label(r), r.get("threads"), r.get("renders_total"),
             f"{r.get('engine_heap_after_init_mib')} → {r.get('engine_heap_after_mib')}", r.get("engine_heap_growth_bytes_per_render"),
             (r.get("error") or "").splitlines()[0][:120].replace("|", "/")]
            for r in sorted(errors, key=lambda r: (r["framework"], page_key(r["page"]), label(r)))]))
        print()

    loads = [r["loadavg_before"] for r in rows if r.get("loadavg_before") is not None]
    if loads:
        print(f"Load average (1 min) before runs: median {statistics.median(loads):.2f}, max {max(loads):.2f}.")


if __name__ == "__main__":
    main()
