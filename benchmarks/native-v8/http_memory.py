"""Linux HTTP experiment. Run beside run.py with oha on PATH."""
import csv
import json
import os
from pathlib import Path
import select
import shutil
import statistics
import subprocess
import sys
import tempfile
import time
import urllib.request

framework, workers = sys.argv[1:]
fixtures = Path(os.getenv("FIXTURES", "../../tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures"))
url = "http://127.0.0.1:29438/"
dotnet = Path(shutil.which("dotnet")).resolve()
os.environ["DOTNET_ROOT"] = str(dotnet.parent)
os.environ["BENCH_HOSTFXR"] = str(max((dotnet.parent / "host/fxr").glob("*/libhostfxr.so"),
    key=lambda p: tuple(map(int, p.parent.name.split(".")))))
page_size = os.sysconf("SC_PAGE_SIZE")


def load(pid, duration, size):
    samples = []
    with tempfile.TemporaryFile() as output:
        with subprocess.Popen(["oha", "--no-tui", "--output-format", "json", "-z", f"{duration}s",
                               "-c", "64", url], stdout=output) as client:
            start = time.monotonic()
            while client.poll() is None:
                if time.monotonic() - start > duration + 15:
                    client.kill()
                    raise TimeoutError("oha")
                samples.append(rss(pid))
                time.sleep(.1)
            if client.returncode:
                raise RuntimeError("oha failed")
        output.seek(0)
        data = json.load(output)
    codes = data["statusCodeDistribution"]
    count = codes.get("200", 0)
    summary = data["summary"]
    if not count or len(codes) != 1 or summary["totalData"] != count * size or summary["successRate"] != 1:
        raise RuntimeError((summary, codes, data["errorDistribution"], size))
    return [count, round(count / summary["total"], 1), round(data["latencyPercentiles"]["p99"] * 1000, 2),
            round(statistics.median(samples), 1), round(max(samples), 1), len(samples)]


def rss(pid):
    return int(Path(f"/proc/{pid}/statm").read_text().split()[1]) * page_size / 2**20


def run(mode, variant):
    engine, _, heap = variant.partition("-")
    env = dict(os.environ, BENCH_URL=url)
    env.pop("BENCH_HEAP", None)
    if heap:
        env["BENCH_HEAP"] = heap
    flavor = {"v8": "DIRECT", "clearscript": "CLEAR_ONLY"}.get(engine, "BASIC")
    app = "Inertia.Net.Benchmarks"
    if mode == "jit":
        host = [Path("bench-v8").resolve() if engine == "v8" else dotnet, Path(f"bin/jit/{app}.dll").resolve()]
    elif engine == "v8":
        host = [Path("bench-v8").resolve(), Path(f"bin/DIRECT/{app}.so").resolve()]
    else:
        host = [Path(f"bin/{flavor}/{app}").resolve()]
    cmd = [*host, engine, framework, "home", workers, "0", fixtures, mode]
    with subprocess.Popen(cmd, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, bufsize=0) as server:
        try:
            deadline = time.monotonic() + 45
            while True:
                if time.monotonic() > deadline or not select.select([server.stdout], [], [], 45)[0]:
                    raise TimeoutError("startup")
                line = server.stdout.readline()
                if not line:
                    raise RuntimeError((cmd, server.wait()))
                if line.strip() == b"READY":
                    break
                print(line, file=sys.stderr)
            idle = round(rss(server.pid), 1)
            with urllib.request.urlopen(url, timeout=10) as response:
                size = len(response.read())
            load(server.pid, 3, size)
            values = load(server.pid, 10, size)
            server.stdin.close()
            if server.wait(timeout=15):
                raise RuntimeError((cmd, server.returncode))
            return [size, idle, *values]
        finally:
            if server.poll() is None:
                server.kill()


writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow("framework workers round mode engine bytes ready_mib requests rps p99_ms median_mib peak_mib samples".split())
variants = ["off", "quickjs", "clearscript", "v8", "v8-rust", "v8-small"]
for n in range(3):
    for mode in ("jit", "aot"):
        for variant in variants[2*n:] + variants[:2*n]:
            print(n + 1, mode, variant, file=sys.stderr)
            writer.writerow([framework, workers, n + 1, mode, variant, *run(mode, variant)])
