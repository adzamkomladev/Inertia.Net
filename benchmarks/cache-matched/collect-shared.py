"""Collect the first matched schedule per shared-store group, retaining rejected attempts."""
import argparse
from itertools import product
import json
from pathlib import Path
import subprocess


ROOT = Path(__file__).resolve().parent
STORES = ("redis", "local", "cluster", "postgres", "outage")
CASES = ("hot", "unique", "pairs", "shift", "partial", "peers", "expiry", "clear")
ORDER = [(n, v) for n in (1, 2, 3) for v in (
    ("1.14.0", "1.13.8") if n == 2 else ("1.13.8", "1.14.0"))]


def schedules():
    for store, case, width in product(STORES, CASES, (1, 16, 64)):
        if store == "outage" and case in ("peers", "expiry", "clear"):
            continue
        yield (store, case, width), ((2, 1) if case == "expiry" else (5, 2, 1))


def collect(directory):
    accepted, rejected, pending = [], [], []
    hosts = set()
    for key, rates in schedules():
        stem = "-".join(map(str, key))
        for rate in rates:
            path = directory / f"{stem}-{rate}.jsonl"
            if not path.exists():
                pending.append(path.name)
                break
            rows = [json.loads(line) for line in path.read_text().splitlines()]
            if len(rows) > 6:
                raise ValueError(f"{path}: extra trials")
            for row, expected in zip(rows, ORDER):
                hosts.add(row["host"])
                if ((row["store"], row["scenario"], row["width"]) != key or row["hz"] != rate
                        or (row["round"], row["version"]) != expected or row["diagnostic"]
                        or row["matched"] != (row["missedBursts"] == 0 and row["timed"] == row["offered"])):
                    raise ValueError(f"{path}: invalid trial for {expected}")
            if len(rows) < 6:
                pending.append(f"{path.name}: incomplete ({len(rows)}/6), inspect stderr")
                break
            if any(a["bytes"] != b["bytes"] for a, b in zip(rows[::2], rows[1::2])):
                raise ValueError(f"{path}: unequal response sizes")
            if all(row["matched"] for row in rows):
                accepted.extend(rows)
                break
            rejected.extend(rows)
        else:
            pending.append(f"{stem}: no matched rate")
    if len(hosts) > 1:
        raise ValueError("Mixed benchmark hosts")
    return accepted, rejected, pending


def encode(rows):
    return "".join(json.dumps({**row, "host": "host-1"}, separators=(",", ":")) + "\n" for row in rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--export", type=Path, help="New directory for a complete audited matrix")
    args = parser.parse_args()
    accepted, rejected, pending = collect(args.directory)
    print(f"{len(accepted) // 6} matched groups, {len(rejected) // 6} rejected schedules, "
          f"{len(pending)} outstanding groups")
    if pending:
        print(*pending, sep="\n")
        if args.export:
            parser.error("Incomplete matrix")
        return
    data = encode(accepted)
    summary = subprocess.check_output(["node", "summarize.mjs", "--shared"], cwd=ROOT, input=data, text=True)
    if len(summary.splitlines()) != 222:
        raise ValueError("Expected 222 version-specific summaries")
    print(f"{sum(r['timed'] for r in accepted):,} timed responses, 222 summaries verified")
    if args.export:
        args.export.mkdir()
        (args.export / "accepted.jsonl").write_text(data)
        (args.export / "rejected.jsonl").write_text(encode(rejected))
        (args.export / "summary.jsonl").write_text(summary)


if __name__ == "__main__":
    main()
