"""Linux driver. Resume only a contiguous prefix of completed trials."""
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time


def schedule():
    arms = [(w, a) for w in (1, 16) for a in ("ordinary", "leased", "owned")]
    for r in range(1, 4):
        for w, a in (arms[::-1] if r == 2 else arms):
            yield r, w, a


def run(output):
    os.sched_setaffinity(0, {6, 7})
    prefix = output.read_text().splitlines() if output.exists() else []
    plan = list(schedule())
    if len(prefix) > len(plan):
        raise ValueError("unexpected extra rows")
    for raw, trial in zip(prefix, plan):
        row = json.loads(raw)
        if (row["round"], row["width"], row["arm"]) != trial:
            raise ValueError("unexpected trial order")
    if len(prefix) == len(plan):
        return
    with tempfile.TemporaryDirectory() as work:
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = str(sock.getsockname()[1])
        redis = subprocess.Popen([
            "taskset", "-c", "6-7", "redis-server", "--bind", "127.0.0.1",
            "--port", port, "--save", "", "--appendonly", "no", "--dir", work,
        ], stdout=subprocess.DEVNULL)
        try:
            for _ in range(100):
                if redis.poll() is not None:
                    raise RuntimeError("Redis exited")
                if subprocess.run(["redis-cli", "-p", port, "ping"], capture_output=True).stdout.strip() == b"PONG":
                    break
                time.sleep(.05)
            else:
                raise TimeoutError("Redis startup")
            with output.open("a") as out:
                for r, width, arm in plan[len(prefix):]:
                    result = subprocess.check_output([
                        "taskset", "-c", "0-5", "dotnet", "bin/Release/net10.0/Inertia.Net.Benchmarks.dll",
                        arm, str(width), str(r), str(redis.pid), port,
                    ], text=True, timeout=90)
                    row = json.loads(result)
                    row["driverMask"] = sum(1 << n for n in os.sched_getaffinity(0))
                    print(json.dumps(row, separators=(",", ":")), file=out, flush=True)
                    print(r, width, arm, row["writes"], flush=True)
        finally:
            redis.terminate()
            redis.wait(timeout=10)


if __name__ == "__main__":
    run(Path(sys.argv[1]))
