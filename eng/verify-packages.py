"""Verify the release set and compare indexed NuGet packages with the tested inputs."""
import argparse
import hashlib
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

IDS = {"Inertia.Net"} | {"Inertia.Net." + suffix for suffix in (
    "Aspire.Hosting EntityFrameworkCore MongoDB Redis Postgres Pwa Pwa.Redis Mvc FastEndpoints "
    "Live.SignalR Live.Sse Ssr.QuickJs Ssr.V8 Testing Templates").split()}


def entries(path, signed):
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        if len(set(names)) != len(names) or (".signature.p7s" in names) != signed:
            raise ValueError(f"{path}: duplicate entries or unexpected signature state")
        return {name: hashlib.sha256(archive.read(name)).digest()
                for name in names if name != ".signature.p7s"}


def packages(directory, version):
    expected = {f"{name}.{version}.nupkg": name for name in IDS}
    actual = {p.name for p in directory.glob("*.nupkg")}
    if difference := actual.symmetric_difference(expected):
        raise ValueError(f"Unexpected or missing packages: {sorted(difference)}")
    for path in directory.glob("*.snupkg"):
        if path.with_suffix(".nupkg").name not in expected:
            raise ValueError(f"Unexpected symbol package {path}")
    for filename, name in sorted(expected.items()):
        path = directory / filename
        with zipfile.ZipFile(path) as archive:
            specs = [n for n in archive.namelist() if n.lower().endswith(".nuspec")]
            if len(specs) != 1 or "/" in specs[0]:
                raise ValueError(f"{path}: expected one root nuspec")
            metadata = ET.fromstring(archive.read(specs[0])).find("{*}metadata")
            for key, value in [("id", name), ("version", version)]:
                if [e.text for e in metadata.findall("{*}" + key)] != [value]:
                    raise ValueError(f"{path}: incorrect {key}")
        yield path, name, entries(path, False)


def compare(original, downloaded):
    actual = entries(downloaded, True)
    if original != actual:
        changed = [key for key in original.keys() | actual.keys() if original.get(key) != actual.get(key)]
        raise ValueError(f"{downloaded}: package contents differ: {changed}")


def fetch(url, path, deadline):
    while True:
        try:
            with urllib.request.urlopen(url, timeout=60) as response:
                path.write_bytes(response.read())
            return
        except urllib.error.HTTPError as error:
            if error.code not in (404, 408, 429, 500, 502, 503, 504):
                raise
        except (urllib.error.URLError, TimeoutError):
            pass
        if time.monotonic() >= deadline:
            raise TimeoutError(f"{url} did not become available")
        time.sleep(15)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    parser.add_argument("version")
    parser.add_argument("--published", action="store_true")
    args = parser.parse_args()
    checked = list(packages(args.directory, args.version))
    if not args.published:
        return
    deadline = time.monotonic() + 1200
    with tempfile.TemporaryDirectory() as scratch:
        for path, name, original in checked:
            downloaded = Path(scratch) / path.name
            suffix = f"{name}/{args.version}/{path.name}".lower()
            fetch(f"https://api.nuget.org/v3-flatcontainer/{suffix}", downloaded, deadline)
            subprocess.run(["dotnet", "nuget", "verify", "--all", downloaded], check=True)
            compare(original, downloaded)
            print(f"Verified {path.name}")


if __name__ == "__main__":
    main()
