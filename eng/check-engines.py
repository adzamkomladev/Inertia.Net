"""Check the pinned Rusty V8, QuickJS and QuickJS-NG versions against their latest upstream releases."""

import json
import os
from pathlib import Path
import re
import sys
from urllib.request import Request, urlopen


def fetch(url, headers=None):
    request = Request(url, headers={"User-Agent": "Inertia.Net engine check", **(headers or {})})
    with urlopen(request, timeout=30) as response:
        return response.read().decode()


def pin(text, pattern, path):
    match = re.search(pattern, text, re.MULTILINE)
    if not match:
        sys.exit(f"{path}: no pin matches {pattern}")
    return match.group(1)


def version(value):
    return tuple(map(int, re.findall(r"\d+", value)))


def main():
    root = Path(__file__).resolve().parents[1]
    v8_script = (root / "eng/v8/build-native.sh").read_text()
    quickjs_script = (root / "eng/quickjs/build-native.sh").read_text()
    github = {"Accept": "application/vnd.github+json"}
    if os.environ.get("GH_TOKEN"):
        github["Authorization"] = f"Bearer {os.environ['GH_TOKEN']}"

    bellard_page = fetch("https://bellard.org/quickjs/")
    engines = [
        (
            "Rusty V8",
            "eng/v8/build-native.sh",
            pin(v8_script, r"^version=(\d+\.\d+\.\d+)$", "eng/v8/build-native.sh"),
            json.loads(fetch("https://crates.io/api/v1/crates/v8"))["crate"]["max_stable_version"],
        ),
        (
            "QuickJS",
            "eng/quickjs/build-native.sh",
            pin(quickjs_script, r"^\s*version=(\d{4}-\d{2}-\d{2});", "eng/quickjs/build-native.sh"),
            max(re.findall(r"quickjs-(\d{4}-\d{2}-\d{2})\.tar\.xz", bellard_page), key=version),
        ),
        (
            "QuickJS-NG",
            "eng/quickjs/build-native.sh (--flavor ng)",
            pin(quickjs_script, r"^\s*version=(\d+\.\d+\.\d+);", "eng/quickjs/build-native.sh"),
            json.loads(fetch("https://api.github.com/repos/quickjs-ng/quickjs/releases/latest", github))["tag_name"].lstrip("v"),
        ),
    ]

    behind = False
    lines = ["| Engine | Pinned | Latest | |", "|---|---|---|---|"]
    for name, path, pinned, latest in engines:
        stale = version(latest) > version(pinned)
        behind |= stale
        lines.append(f"| {name} (`{path}`) | {pinned} | {latest} | {'update' if stale else 'current'} |")
        print(f"{name}: pinned {pinned}, latest {latest}{' (behind)' if stale else ''}")

    if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(summary, "a", encoding="utf-8") as file:
            file.write("\n".join(["## Embedded engine versions", "", *lines, ""]))
    if behind:
        print("An embedded engine is behind its latest release: review its advisories and update (SECURITY.md, Maintainer checks).")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
