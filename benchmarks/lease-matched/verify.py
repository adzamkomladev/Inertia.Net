"""Verify the full matrix, then emit medians (or ranges) in README units."""
import argparse
from hashlib import sha256
import json
import math
from pathlib import Path
from statistics import median
from uuid import UUID

# Preserve the raw counter but never summarize an impossible reading.
BAD_ALLOCATION = UUID("ca0954bc-4db8-4ce7-96df-aa5b7a1aba0a")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def verify(rows):
    fixture = json.dumps([
        dict(id=i, name=f"Item {i:04d}", available=i % 3 != 0, quantity=i % 61)
        for i in range(2048)
    ], separators=(",", ":")).encode()
    digest = sha256(fixture).hexdigest().upper()
    groups = {(w, a): [] for w in (1, 16) for a in ("ordinary", "leased", "owned")}
    order = list(groups)
    require(len(rows) == 18, "expected 18 rows")
    require(len({UUID(t["trial"]) for t in rows}) == 18, "duplicate trial")
    require(len({(t["runtime"], t["redisBytes"]) for t in rows}) == 1, "mixed runtime or encoding")
    for i, (t, key) in enumerate(zip(rows, order + order[::-1] + order)):
        w, arm = key
        label = f"row {i + 1}: "
        require((t["width"], t["arm"]) == key and t["round"] == i // 6 + 1, label + "order")
        require(t["runtime"].startswith("10.") and t["serverGC"] is True and t["processors"] == 6
                and t["appMask"] == 63 and t["driverMask"] == t["redisMask"] == 192, label + "environment")
        require(t["sha256"] == digest and t["jsonBytes"] == len(fixture) > 85000
                and t["entryBytes"] == len(fixture) + 22 > t["redisBytes"] > 5, label + "fixture")
        require(30 <= t["seconds"] < 31, label + "window/drain")
        require(len(t["counts"]) == w and all(type(n) is int and n > 0 for n in t["counts"])
                and sum(t["counts"]) == t["writes"], label + "writes")
        require(len(t["collections"]) == 3 and all(type(n) is int and n >= 0 for n in t["collections"])
                and 0 <= t["pauseMs"] < 1000 * t["seconds"], label + "GC")
        for field in ("cpuMs", "redisCpuMs", "allocated", "endBytes", "idleBytes"):
            require(math.isfinite(t[field]) and t[field] > 0, label + field)
        if UUID(t["trial"]) == BAD_ALLOCATION:
            require(i == 12 and t["allocated"] == 2841149456 and t["writes"] == 25259,
                    label + "unexpected allocation exception")
            print(label + "excluded allocation only: below mandatory decoded array bytes")
        elif arm != "leased":
            require(t["allocated"] >= t["writes"] * t["entryBytes"], label + "missing full arrays")
        for stage in ("baseline", "idle", "released"):
            s = t[stage]
            require(0 < s["lohLive"] <= s["live"] <= s["committed"]
                    and s["lohLive"] <= s["lohSize"] <= s["committed"], label + stage)
        groups[key].append(t)
    return groups


def metrics(t):
    n = t["writes"]
    yield n / t["seconds"]
    yield None if UUID(t["trial"]) == BAD_ALLOCATION else t["allocated"] / n
    yield t["cpuMs"] * 1000 / n
    yield t["redisCpuMs"] * 1000 / n
    yield from t["collections"]
    yield t["pauseMs"]
    mib = 2 ** 20
    yield t["endBytes"] / mib
    yield t["idleBytes"] / mib
    for stage in ("baseline", "idle", "released"):
        yield t[stage]["live"] / mib
        yield t[stage]["lohLive"] / mib
    yield t["idle"]["committed"] / mib


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("file", type=Path, default=Path("trials.jsonl"), nargs="?")
    parser.add_argument("--ranges", action="store_true")
    args = parser.parse_args()
    rows = [json.loads(line) for line in args.file.read_text().splitlines()]
    verified = verify(rows)
    print("Validated writes:", sum(t["writes"] for t in rows))
    print("width arm ops/s B/op app-us redis-us G0 G1 G2 pause-ms end idle base-live base-LOH "
          "idle-live idle-LOH released-live released-LOH idle-committed")
    for key, group in verified.items():
        columns = ([v for v in column if v is not None] for column in zip(*(metrics(t) for t in group)))
        print(*key, *(f"{min(c):.2f}–{max(c):.2f}" if args.ranges else f"{median(c):.2f}" for c in columns))
