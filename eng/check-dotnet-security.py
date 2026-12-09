"""Check pinned .NET SDKs and runtime images against Microsoft's security releases."""

import json
from pathlib import Path
import re
import sys
from urllib.request import urlopen


def version(value):
    return tuple(map(int, value.split(".")))


def main():
    root = Path(__file__).resolve().parents[1]
    sdk = json.loads((root / "global.json").read_text())["sdk"]["version"]
    pins = [("global.json", "sdk", sdk)]
    for dockerfile in sorted((root / "benchmarks/frameworks/inertianet").glob("*Dockerfile*")):
        for image, pin in re.findall(
            r"mcr\.microsoft\.com/dotnet/(sdk|aspnet|runtime|runtime-deps):(\d+\.\d+\.\d+)",
            dockerfile.read_text(),
        ):
            pins.append((str(dockerfile.relative_to(root)), image, pin))

    releases = {}
    failed = False
    for path, image, pin in pins:
        channel = ".".join(pin.split(".")[:2])
        if channel not in releases:
            url = f"https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/{channel}/releases.json"
            with urlopen(url, timeout=30) as response:
                releases[channel] = json.load(response)["releases"]
        entries = releases[channel]
        patched = max(version(row["release-version"]) for row in entries if row["security"] and "-" not in row["release-version"])
        current = version(pin)
        if image == "sdk":
            match = next(
                (row for row in entries if any(item["version"] == pin for item in row["sdks"])),
                None,
            )
            if match is None:
                print(f"{path}: SDK {pin} is missing from .NET {channel} release metadata.", file=sys.stderr)
                failed = True
                continue
            current = version(match["release-version"])
        if current < patched:
            print(f"{path}: {image} {pin} predates .NET {'.'.join(map(str, patched))} security servicing.", file=sys.stderr)
            failed = True
        else:
            print(f"{path}: {image} {pin} includes the current .NET {channel} security servicing.")
    return int(failed)


if __name__ == "__main__":
    sys.exit(main())
