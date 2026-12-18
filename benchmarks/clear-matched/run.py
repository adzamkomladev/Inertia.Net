import contextlib
import csv
import fcntl
import os
from pathlib import Path
import socket
import subprocess
import tempfile


@contextlib.contextmanager
def server():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = str(sock.getsockname()[1])
    with tempfile.TemporaryDirectory() as directory:
        process = subprocess.Popen([
            "taskset", "-c", "6-7", os.getenv("REDIS_SERVER", "redis-server"),
            "--dir", directory, "--bind", "127.0.0.1", "--port", port,
            "--save", "", "--appendonly", "no",
        ], stdout=subprocess.PIPE, text=True)
        try:
            for line in process.stdout:
                if "Ready to accept connections" in line:
                    yield port
                    return
            raise RuntimeError("Redis failed to start")
        finally:
            process.terminate()
            process.wait(timeout=10)


os.chdir(Path(__file__).parent)
arms = ["sparse-scan", "sparse-index", "dense-scan", "dense-index",
        "redis-small", "redis-scan", "redis-index", "redis-empty"]
subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror"], check=True)
partial = Path("cycles.csv.tmp")
completed = set()
if partial.exists():
    with partial.open() as source:
        for row in csv.DictReader(source):
            if int(row["elapsed_ms"]) >= 30000:
                completed.add((int(row["round"]), row["arm"]))
with partial.open("a") as output, open("/tmp/opencode/gap114.lock", "a") as lock:
    if not output.tell():
        output.write("round,position,arm,targets,others,hz,cycle,elapsed_ms,fill_ticks,clear_ticks,scan,unlink\n")
    for number in range(1, 4):
        for position, arm in enumerate(arms[::-1] if number == 2 else arms, 1):
            if (number, arm) in completed:
                continue
            fcntl.flock(lock, fcntl.LOCK_EX)
            print(number, arm, flush=True)
            with server() if arm.startswith("redis-") else contextlib.nullcontext("0") as port:
                rows = subprocess.check_output([
                    "taskset", "-c", "0-5", "dotnet", "bin/Release/net10.0/Inertia.Net.Benchmarks.dll",
                    arm, "30", port,
                ], text=True, timeout=180)
            fcntl.flock(lock, fcntl.LOCK_UN)
            for row in rows.splitlines():
                output.write(f"{number},{position},{row}\n")
            output.flush()
os.replace("cycles.csv.tmp", "cycles.csv")
subprocess.run(["gzip", "-nf", "cycles.csv"], check=True)
