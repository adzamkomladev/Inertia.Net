import fcntl
import os
from pathlib import Path
import subprocess

os.chdir(Path(__file__).parent)
os.sched_setaffinity(0, {6, 7})
arms = ["sparse-scan", "sparse-index", "dense-scan", "dense-index"]
with open("cycles.csv.tmp", "x") as output, open("/tmp/opencode/gap114.lock", "a") as lock:
    output.write("round,position,arm,targets,others,hz,cycle,elapsed_ms,fill_ticks,clear_ticks\n")
    fcntl.flock(lock, fcntl.LOCK_EX)
    subprocess.run(["dotnet", "build", "-c", "Release", "-warnaserror"], check=True)
    for number in range(1, 4):
        for position, arm in enumerate(arms[::-1] if number == 2 else arms, 1):
            fcntl.flock(lock, fcntl.LOCK_EX)
            print(number, arm, flush=True)
            rows = subprocess.check_output([
                "taskset", "-c", "0-5", "dotnet", "bin/Release/net10.0/Inertia.Net.Benchmarks.dll",
                arm, "30",
            ], text=True, timeout=180)
            fcntl.flock(lock, fcntl.LOCK_UN)
            for row in rows.splitlines():
                output.write(f"{number},{position},{row}\n")
            output.flush()
os.replace("cycles.csv.tmp", "cycles.csv")
subprocess.run(["gzip", "-nf", "cycles.csv"], check=True)
