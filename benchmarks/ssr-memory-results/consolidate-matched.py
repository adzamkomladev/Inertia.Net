"""Combine complete matched-rate Actions artifacts into provenance-tagged CSVs."""
import argparse
import csv
from itertools import product
from pathlib import Path
import re

FRAMEWORKS = ("react", "vue", "svelte")
PAGES = ("home", "todos-25", "todos-100")
WORKERS = ("1", "4", "10")
MODES = ("jit", "aot")
ENGINES = ("bare", "off", "precomputed", "quickjs", "clearscript", "v8", "v8-rust", "v8-small", "node", "bun")
CONFIGURATIONS = set(product(WORKERS, MODES, ENGINES))


def read_csv(path):
    with path.open(newline="") as source:
        return list(csv.DictReader(source))


def write_csv(path, rows):
    with path.open("w", newline="") as output:
        writer = csv.DictWriter(output, fieldnames=list(rows[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def select_artifact(source, name):
    candidates = [case for case in source.glob(f"*/{name}") if (case / "http-summary.csv").is_file()]
    if not candidates:
        raise ValueError(f"No completed artifact for {name}")
    return max(candidates, key=lambda case: int(case.parent.name))


def validate(path, rows, framework, page, is_summary):
    keys = ("workers", "mode", "engine")
    expected = CONFIGURATIONS
    if not is_summary:
        keys += ("round",)
        expected = {(*key, n) for key, n in product(CONFIGURATIONS, ("1", "2", "3"))}
    if len(rows) != len(expected) or {tuple(row[key] for key in keys) for row in rows} != expected:
        raise ValueError(f"Missing or duplicate cases in {path}")
    rate = 100 if page == "home" else 30
    if not all(
        (row["framework"], row["page"], int(row["rate"])) == (framework, page, rate)
        and rate * .9 <= float(row["rps"]) <= rate * 1.1
        for row in rows
    ):
        raise ValueError(f"Wrong workload or achieved rate in {path}")
    if is_summary:
        if {row["rounds"] for row in rows} != {"3"}:
            raise ValueError(f"Incomplete medians in {path}")
    else:
        for serve_ssr in (False, True):
            hashes = {row["html_sha256"] for row in rows if (row["engine"] not in ("bare", "off")) == serve_ssr}
            if len(hashes) != 1:
                raise ValueError(f"Different output bytes among equivalent cases in {path}")


def consolidate(source, destination):
    raw, medians, runners = [], [], []
    for framework, page in product(FRAMEWORKS, PAGES):
        name = f"ssr-matched-{framework}-{page}"
        case = select_artifact(source, name)
        run_log = (case / "runner.txt").read_text(encoding="utf-8")
        provenance = {"runner": name, "run_id": case.parent.name, "commit": run_log.splitlines()[0]}
        cpu = re.search(r"^Model name:\s*(.+)$", run_log, re.MULTILINE)
        if cpu is None:
            raise ValueError(f"Missing CPU model in {case / 'runner.txt'}")
        runners.append(dict(provenance, cpu_model=cpu[1]))
        for filename, output in (("http.csv", raw), ("http-summary.csv", medians)):
            path = case / filename
            rows = read_csv(path)
            validate(path, rows, framework, page, is_summary=output is medians)
            for row in rows:
                row.setdefault("retries", "0")
                output.append(dict(provenance, **row))

    destination.mkdir(parents=True, exist_ok=True)
    write_csv(destination / "matched-http.csv", raw)
    write_csv(destination / "matched-http-summary.csv", medians)
    write_csv(destination / "matched-http-runners.csv", runners)
    print(f"Verified and wrote {len(raw)} rounds and {len(medians)} medians from {len(runners)} jobs.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Artifact directory with subdirectories named by Actions run ID")
    parser.add_argument("destination", type=Path, help="Output directory for the three combined CSV files")
    args = parser.parse_args()
    consolidate(args.source, args.destination)
