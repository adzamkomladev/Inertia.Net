"""Keep matched memory groups, retry failed schedules in full, and verify paired results."""
import argparse
from collections import defaultdict
from itertools import product
import json
import os
from pathlib import Path
import subprocess


ROOT = Path(__file__).resolve().parent
SCENARIOS = ("hot", "unique", "pairs", "shift", "partial", "clear", "expiry")
WIDTHS = (1, 16, 64)
EXPECTED = set(product((1, 2, 3), ("1.13.8", "1.14.0")))


def read(path):
    with path.open() as stream:
        return [json.loads(line) for line in stream if line.strip()]


def matched(key, rows):
    seen = set()
    sizes = {}
    for r in rows:
        trial = r["round"], r["version"]
        if (trial in seen or trial not in EXPECTED or r["store"] != "memory"
                or (r["scenario"], r["width"]) != key or r["diagnostic"]
                or r["appCpus"] != "0-5" or r["seconds"] != 30 or r["idle"] != 5
                or r["offered"] != r["seconds"] * r["hz"] * r["width"]
                or sum(s["handlers"] for s in r["servers"]) != r["offered"]
                or r["matched"] != (r["missedBursts"] == 0 and r["timed"] == r["offered"])
                or not 0 <= r["p50Ms"] <= r["p95Ms"] <= r["p99Ms"]
                or sizes.setdefault(r["round"], r["bytes"]) != r["bytes"]):
            raise ValueError(f"Bad trial or unmatched response sizes: {key}, {trial}")
        seen.add(trial)
    if len({(r["host"], r["hz"]) for r in rows}) > 1:
        raise ValueError(f"Mixed host or rate: {key}")
    return seen == EXPECTED and all(r["matched"] for r in rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path, help="Pure JSONL, one object per trial")
    parser.add_argument("output", type=Path)
    parser.add_argument("--run", action="store_true", help="Run missing or unmatched groups; otherwise only report")
    args = parser.parse_args()
    groups = defaultdict(list)
    original = read(args.original)
    if not original or len({r["host"] for r in original}) != 1:
        raise ValueError("Expected results from a single host")
    for r in original:
        if r["scenario"] not in SCENARIOS or r["width"] not in WIDTHS:
            raise ValueError("Unexpected group")
        groups[r["scenario"], r["width"]].append(r)
    accepted = []
    if args.run:
        if original[0]["host"] != os.uname().nodename:
            raise ValueError("Repeat on the original host")
        args.output.mkdir(parents=True, exist_ok=True)
    for key in product(SCENARIOS, WIDTHS):
        case, width = key
        rows = groups[key]
        if not matched(key, rows):
            print("Incomplete or unmatched:", case, width, len(rows), "rows", flush=True)
            if not args.run:
                continue
            for hz in (2, 1):
                path = args.output / f"{case}-{width}-{hz}.jsonl"
                if not path.exists():
                    env = dict(os.environ, APP_CPUS="0-5", STORES="memory", CASES=case, WIDTHS=str(width),
                               BURSTS_PER_SECOND=str(hz), SECONDS_PER_TRIAL="30", ROUNDS="3", IDLE_SECONDS="5")
                    with path.open("x") as stream:
                        subprocess.run(["taskset", "-c", "6-7", "node", "run.mjs"], env=env, cwd=ROOT,
                                       stdout=stream, timeout=420, check=True)
                rows = read(path)
                if any(r["hz"] != hz or r["host"] != original[0]["host"] for r in rows):
                    raise ValueError(f"Wrong retry host or frequency: {path}")
                if matched(key, rows):
                    break
            else:
                print("Still unmatched:", key, flush=True)
                continue
        accepted.extend(rows)
    print(f"{len(accepted)} of 126 trials in complete matched groups")
    if args.run:
        if len(accepted) != 126:
            raise ValueError("Incomplete matrix, keeping all raw attempts")
        data = "".join(json.dumps(r, separators=(",", ":")) + "\n" for r in accepted)
        summary = subprocess.check_output(["node", "summarize.mjs", "--memory"], cwd=ROOT, input=data, text=True)
        if len(summary.splitlines()) != 42:
            raise ValueError("Expected 42 version-specific summaries")
        (args.output / "accepted.jsonl").write_text(data)
        (args.output / "summary.jsonl").write_text(summary)


if __name__ == "__main__":
    main()
