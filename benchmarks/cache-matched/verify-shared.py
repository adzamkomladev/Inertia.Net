"""Verify exported shared-store trials, retry selection and Node summary values offline."""
import argparse
from collections import defaultdict
import gzip
import json
from pathlib import Path
import runpy
from statistics import median
import subprocess


ROOT = Path(__file__).resolve().parent
collector = runpy.run_path(str(ROOT / "collect-shared.py"))
TRIAL_FIELDS = ("p50Ms", "p95Ms", "p99Ms", "producers", "allocatedPerRequest", "maxLagMs")
SERVER_FIELDS = ("cpuMs", "gcPauseMs", "idleRss", "idleHeap", "collectedHeap")


def check_redis(row):
    """Reconcile standalone and same-slot Cluster trials without a local cache."""
    scenario = row["scenario"]
    if row["store"] not in ("redis", "cluster"):
        return
    calls = row["calls"]
    if row["store"] == "cluster" and calls.get("cmdstat_info", 0) < 3:
        raise ValueError("Missing Redis Cluster command statistics for the three primaries")
    if scenario not in ("hot", "unique", "pairs", "shift", "partial"):
        return
    requests = row["offered"]
    keys = {"hot": 1, "unique": requests, "pairs": requests // 2,
            "shift": 8 + requests // 5, "partial": 3}[scenario]
    server, = row["servers"]
    metrics = server["metrics"]
    lookups = sum(n for name, n in metrics.items() if name.startswith("inertia.cache.prop.lookups/"))
    batch = calls.get("cmdstat_mget", 0)
    reads = calls.get("cmdstat_get", 0) + 2 * batch
    script_reads = 4 * keys if row["version"] == "1.14.0" else 0
    if not (row["producers"] == keys == calls["cmdstat_set"]
            and batch == (requests if scenario == "partial" else 0)
            and lookups >= requests * (2 if scenario == "partial" else 1)
            and reads == lookups + script_reads):
        raise ValueError(f"Unexpected Redis work: {scenario}/{row['width']}/{row['round']}/{row['version']}")


def check_local(row):
    """Balance local offers, backing-store writes and Redis reads for non-expiring keys."""
    if row["store"] != "local" or row["scenario"] in ("expiry", "clear"):
        return
    calls = row["calls"]
    producers = row["producers"]
    if row["version"] == "1.13.8":
        if calls["cmdstat_set"] != producers:
            raise ValueError("Unexpected local backing-store write count")
        return

    def total(name):
        return sum(server["metrics"].get(name, 0) for server in row["servers"])

    for tier in ("store", "local"):
        prefix = f"inertia.cache.stores/{tier}/"
        if total(prefix + "attempt") != total(prefix + "admitted") + total(prefix + "rejected"):
            raise ValueError(f"Unbalanced {tier} admission counters")
    # Partial visits select two props. A single remote key uses GET instead of MGET.
    reads = calls.get("cmdstat_get", 0) + 2 * calls.get("cmdstat_mget", 0)
    misses = total("inertia.cache.prop.lookups//miss")
    offers = total("inertia.cache.stores/local/attempt")
    if (reads != misses + offers + 4 * producers
            or total("inertia.cache.stores/store/attempt") != producers
            or total("inertia.cache.stores/store/admitted") != calls["cmdstat_set"]):
        raise ValueError(f"Unexpected local Redis work: {row['scenario']}/{row['width']}/{row['round']}")


def check_postgres(row):
    """Reconcile single and batched lookups and publication statements on a warm schema."""
    if row["store"] != "postgres":
        return
    lookups = sum(n for server in row["servers"] for name, n in server["metrics"].items()
                  if name.startswith("inertia.cache.prop.lookups/"))
    producers = row["producers"]
    calls = row["calls"]
    coordinated = row["version"] == "1.14.0"
    # One 1.13.8 INSERT can publish multiple queued values.
    inserts = calls.get("insert", 0)
    if row["scenario"] == "clear":
        clears = row["seconds"]
        if producers != clears or inserts != clears or calls.get("delete") != clears * (2 if coordinated else 1):
            raise ValueError("Unexpected PostgreSQL clear counts")
    if row["scenario"] == "expiry" and producers != row["seconds"] * row["hz"]:
        raise ValueError("Unexpected PostgreSQL expiry count")
    # A rejected peer attempt need not appear as a completed SQL statement.
    publications = calls.get("with", 0)
    if coordinated:
        def count(outcome):
            return sum(s["metrics"].get("inertia.cache.stores/store/" + outcome, 0) for s in row["servers"])

        admitted = 1 if row["scenario"] == "peers" else producers
        if (count("attempt") != producers or count("admitted") != admitted
                or count("rejected") != producers - admitted or not admitted <= publications <= producers):
            raise ValueError("Unexpected PostgreSQL publication counts")
    # Each partial request combines two initial lookups in one SELECT. Rechecks are individual.
    if row["scenario"] == "partial":
        lookups -= row["offered"]
        if producers != 3:
            raise ValueError("Unexpected PostgreSQL partial reload producer count")
    if (lookups < row["offered"]
            or calls.get("select") != lookups + (2 * producers if coordinated else 0)
            or (not coordinated and (publications or not 1 <= inserts <= producers))):
        raise ValueError(f"Unexpected PostgreSQL work: {row['scenario']}/{row['width']}/{row['round']}")


def check_outage(row):
    if row["store"] != "outage":
        return
    server, = row["servers"]
    metrics = server["metrics"]
    selected = row["offered"] * (2 if row["scenario"] == "partial" else 1)
    producers = row["producers"]
    if not 0 < producers <= selected or metrics.get("inertia.cache.prop.lookups//error", 0) < selected:
        raise ValueError("Missing outage reads or invalid producer count")
    if row["version"] == "1.14.0" and not (
            metrics.get("inertia.cache.stores/store/attempt") == producers
            == metrics.get("inertia.cache.stores/store/error")
            and producers + metrics.get("inertia.cache.joined//", 0) == selected):
        raise ValueError("Unbalanced outage joins or failed writes")


def read(path):
    with (gzip.open(path, "rt") if path.suffix == ".gz" else path.open()) as stream:
        return [json.loads(line) for line in stream]


def check_attempts(accepted, rejected):
    attempts = defaultdict(list)
    for selected, rows in ((True, accepted), (False, rejected)):
        for r in rows:
            key = r["store"], r["scenario"], r["width"]
            if (r["host"] != "host-1" or r["seconds"] != 30 or r["diagnostic"]
                    or r["offered"] != 30 * r["hz"] * r["width"]
                    or r["matched"] != (r["missedBursts"] == 0 and r["timed"] == r["offered"])):
                raise ValueError(f"Inconsistent schedule or counters: {key}")
            if r["scenario"] == "peers" and [s["handlers"] for s in r["servers"]] != [r["offered"] // 2] * 2:
                raise ValueError(f"Unequal peer traffic: {key}")
            if selected:
                check_redis(r)
                check_local(r)
                check_postgres(r)
                check_outage(r)
            attempts[key, r["hz"], selected].append(r)
    for key, rates in collector["schedules"]():
        for hz in rates:
            selected = (key, hz, True) in attempts
            group = attempts.pop((key, hz, selected), [])
            if [(r["round"], r["version"]) for r in group] != collector["ORDER"]:
                raise ValueError(f"Missing, duplicate or out-of-order attempts: {key} at {hz} Hz")
            if selected != all(r["matched"] for r in group) or len({r["bytes"] for r in group}) != 1:
                raise ValueError(f"Incorrect group selection or response sizes: {key} at {hz} Hz")
            if selected:
                break
        else:
            raise ValueError(f"No accepted group: {key}")
    if attempts:
        raise ValueError(f"Unexpected attempts: {list(attempts)}")


def check_summary(accepted, summaries):
    groups = defaultdict(list)
    dimensions = ("store", "scenario", "width", "hz", "version")
    for r in accepted:
        groups[tuple(r[k] for k in dimensions)].append(r)
    for s in summaries:
        key = tuple(s[k] for k in dimensions)
        trials = groups.pop(key, [])
        if len(trials) != 3 or s["trials"] != 3 or s["completions"] != sum(r["timed"] for r in trials):
            raise ValueError(f"Invalid summary counts: {key}")
        for field in TRIAL_FIELDS + SERVER_FIELDS:
            values = [r[field] if field in TRIAL_FIELDS else sum(server[field] for server in r["servers"])
                      for r in trials]
            if s[field] != dict(min=min(values), median=median(values), max=max(values)):
                raise ValueError(f"Incorrect {field} range: {key}")
    if groups:
        raise ValueError(f"Missing summaries: {list(groups)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("accepted", "rejected", "summary"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    accepted, rejected, summaries = map(read, (args.accepted, args.rejected, args.summary))
    check_attempts(accepted, rejected)
    check_summary(accepted, summaries)
    data = collector["encode"](accepted)
    output = subprocess.check_output(["node", ROOT / "summarize.mjs", "--shared"], input=data, text=True)
    if [json.loads(line) for line in output.splitlines()] != summaries:
        raise ValueError("Recomputed Node summaries differ from the export")
    print(f"{len(accepted)} accepted trials, {len(rejected)} rejected trial rows, "
          f"{sum(r['timed'] for r in accepted):,} timed responses, {len(summaries)} summaries, "
          f"{len(summaries) * 3 * (len(TRIAL_FIELDS) + len(SERVER_FIELDS)):,} range fields")
