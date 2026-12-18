"""Verify concatenated adaptive traces and print ranges across fresh hosts."""
from collections import defaultdict
from datetime import datetime
import json
from math import isclose
from statistics import median
import sys

targets = (1, 2, 4, 6, 8, 10)


def follows(previous, current):
    return (previous["to"] <= current["from"] <= current["to"]
            and previous["verified"] < current["verified"]
            and previous["constrained"] <= current["constrained"]
            and previous["replacements"] <= current["replacements"])


def verify(rows):
    first = next(rows)
    if (first["type"] != "initial" or first["state"]["verified"] != 1 or first["hz"] <= 0
            or first["burstWidth"] != (32 if first["engine"] == "v8" else 16)):
        raise ValueError(first)
    state = first["state"]
    for count in range(1, 11):
        if count > 1:
            event = next(rows)
            low, high = event["previous"], event["next"]
            if not (event["type"] == "growth" and event["bursts"] > 0
                    and state["workers"] == low["workers"] == count - 1 and high["workers"] == count
                    and (state == low if event["bursts"] == 1 else follows(state, low))
                    and follows(low, high)):
                raise ValueError(event)
            state = high
        if count not in targets:
            continue
        row = next(rows)
        start, end, after = row["start"], row["end"], row["after"]
        seconds = (end["ms"] - start["ms"]) / 1000
        if not (row["type"] == "window" and state == row["before"]
                and state["workers"] == row["workers"] == after["workers"] == count
                and follows(state, after) and state["to"] + 990 <= start["ms"] < end["ms"] <= after["from"]
                and (first["engine"] == "quickjs" or after["replacements"] == 0)
                and row["warm"] > 0 and row["completed"] > 0 and 0 <= row["drain"] <= count
                and after["verified"] - state["verified"] == row["warm"] + row["completed"] + row["drain"]
                and 4.99 <= seconds <= 5.25 and isclose(seconds, row["seconds"])
                and isclose(row["completed"] / seconds, row["rps"])
                and isclose((end["ticks"] - start["ticks"]) / first["hz"] / seconds, row["cores"])
                and 0 < row["cores"] <= 6.1 and min(start["mib"], end["mib"]) > 0
                and max(start["mib"], end["mib"]) <= row["peakMiB"]):
            raise ValueError(row)
        state = after
        yield row


def traces():
    rows = map(json.loads, sys.stdin)
    last = None
    for rnd in range(1, 4):
        engines = ("v8", "quickjs")
        for engine in engines if rnd % 2 else reversed(engines):
            trial = [next(rows) for _ in range(16)]
            for row in trial:
                stamp = datetime.fromisoformat(row["utc"])
                if ((row["engine"], row["round"], row["pid"]) != (engine, rnd, trial[0]["pid"])
                        or (last and stamp <= last)):
                    raise ValueError(row)
                last = stamp
            yield from verify(iter(trial))
    if next(rows, None) is not None:
        raise ValueError("Unexpected trailing events")


groups = defaultdict(list)
for window in traces():
    groups[window["engine"], window["workers"]].append(window)
print("| Engine | Workers | Responses/s | App cores | Peak RSS (MiB) |")
print("|---|---:|---:|---:|---:|")
for (engine, workers), group in groups.items():
    cells = []
    for key in ("rps", "cores", "peakMiB"):
        values = [row[key] for row in group]
        cells.append(f"{median(values):.2f} ({min(values):.2f}–{max(values):.2f})")
    print(f"| {engine} | {workers} | {' | '.join(cells)} |")
