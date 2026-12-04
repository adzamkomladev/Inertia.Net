#!/usr/bin/env python3
# usage: drive.py <dir> <rounds> <n> [RAZOR=1]; prints server bytes allocated, CPU us and instructions per request for each path x kind.
import http.client, os, subprocess, sys, time, signal, statistics as S, json
d, rounds, n = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
env = dict(os.environ, ASPNETCORE_URLS="http://127.0.0.1:16123", **dict(a.split("=") for a in sys.argv[4:] if "=" in a))
p = subprocess.Popen([os.path.abspath(os.path.join(d, "WrapperProbe"))], env=env, cwd=d, stdout=subprocess.DEVNULL)
time.sleep(3)
c = http.client.HTTPConnection("127.0.0.1", 16123)
def get(path, hdr):
    c.request("GET", path, headers=hdr); r = c.getresponse(); b = r.read(); assert r.status == 200, (path, r.status, b[:300]); return b
def stats(): a, cpu = get("/__alloc", {}).split(); return int(a), int(cpu)
paths = [a for a in sys.argv[4:] if a.startswith("/")] or ["/min/json", "/mvc/json", "/fe/json", "/min/inertia", "/mvc/inertia", "/mvc/view", "/fe/inertia"]
kinds = {"json": {"X-Inertia": "true", "X-Inertia-Version": "1"}, "html": {}}
res = {}
for r in range(rounds):
    for path in paths:
        for kind, hdr in kinds.items():
            if path.endswith("/json") and kind == "html": continue
            for _ in range(n // 5): get(path, hdr)
            a0, c0 = stats()
            perf = subprocess.Popen(["perf", "stat", "-x,", "-e", "instructions:u", "-p", str(p.pid)], stderr=subprocess.PIPE, text=True)
            time.sleep(0.2)
            for _ in range(n): body = get(path, hdr)
            perf.send_signal(signal.SIGINT); err = perf.communicate()[1]
            a1, c1 = stats()
            ins = int(err.strip().splitlines()[-1].split(",")[0])
            res.setdefault(f"{path} {kind}", []).append(((a1 - a0) / n, (c1 - c0) / n, ins / n, len(body)))
p.send_signal(signal.SIGTERM); p.wait()
for k, v in res.items():
    print(f"{k:22} alloc/req {S.median(x[0] for x in v):8.0f} B  cpu/req {S.median(x[1] for x in v):6.1f} us [{min(x[1] for x in v):.1f}-{max(x[1] for x in v):.1f}]  instr/req {S.median(x[2] for x in v)/1000:7.0f}k [{min(x[2] for x in v)/1000:.0f}-{max(x[2] for x in v)/1000:.0f}k]  body {v[0][3]} B")
