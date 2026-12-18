"""Run three fresh processes per embedded engine on Linux, one at a time."""
import fcntl
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys

here = Path(__file__).resolve().parent
sweep = runpy.run_path(str(here / "worker-sweep.py"))
host, output = map(Path, sys.argv[1:])
packages = json.loads(host.with_suffix(".deps.json").read_text())["libraries"]
for name in ("Inertia.Net", "Inertia.Net.Ssr.V8", "Inertia.Net.Ssr.QuickJs"):
    if packages[name + "/1.14.0"]["type"] != "package":
        raise ValueError(name)

os.sched_setaffinity(0, {6, 7})
sweep["runner"]["verify_affinity"](0, [6, 7])
output.mkdir(exist_ok=True)
with (output / ".lock").open("a") as lock:
    fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    for rnd in range(1, 4):
        engines = ("v8", "quickjs")
        for engine in engines if rnd % 2 else reversed(engines):
            path = output / f"{rnd}-{engine}.jsonl"
            if path.exists():
                continue
            print(path, flush=True)
            partial = path.with_suffix(".partial")
            with partial.open("x") as stream, sweep["host_process"](
                    host, engine, 10, "adaptive", range(6), PROBE_SSR_PREFERRED="0",
                    PROBE_SSR_RENDER_BEHIND="0", PROBE_PROP_METRICS="0") as (base, app, _, _):
                subprocess.run(["node", here / "adaptive.mjs", base, str(app.pid),
                                str(os.sysconf("SC_CLK_TCK")), str(os.sysconf("SC_PAGE_SIZE")),
                                engine, str(rnd)], check=True, stdout=stream, timeout=360)
            partial.rename(path)
