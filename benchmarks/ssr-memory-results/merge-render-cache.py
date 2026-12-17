"""Merge the per-route CSV files from the SSR benchmark matrix into one file."""
import argparse
import csv
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("inputs", type=Path, nargs="+")
    parser.add_argument("--expected-rows", type=int)
    args = parser.parse_args()

    rows = []
    fields = None
    for input in args.inputs:
        with input.open(newline="") as source:
            reader = csv.DictReader(source)
            if reader.fieldnames is None:
                raise ValueError(f"{input} has no header")
            if fields is None:
                fields = reader.fieldnames
            elif reader.fieldnames != fields:
                raise ValueError(f"{input} has different columns")
            rows.extend(reader)

    def key(row):
        app, driver = int(row["app_vcpus"]), int(row["driver_vcpus"])
        if min(app, driver) < 1:
            raise ValueError("Both vCPU counts must be positive")
        return app, driver, int(row["round"]), row["path"], int(row["workers"]), row["renderer"], row["build"], row["cache"]

    if len(rows) != len({key(row) for row in rows}):
        raise ValueError("The inputs contain duplicate rounds")
    if args.expected_rows is not None and len(rows) != args.expected_rows:
        raise ValueError(f"Expected {args.expected_rows} rows, found {len(rows)}")

    rows.sort(key=key)
    with args.output.open("w", newline="") as output:
        writer = csv.DictWriter(output, fieldnames=fields, lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
    print(f"{len(rows)} rows from {len(args.inputs)} files")


if __name__ == "__main__":
    main()
