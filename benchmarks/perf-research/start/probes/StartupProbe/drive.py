#!/usr/bin/env python3
# Interleaved fresh-process startup probe. usage: drive.py N label=dir:mode[:ENV=V,...] ...
# Per run: spawn -> PHASES line (ApplicationStarted), first request TTFB, 100th request time, then RSS/smaps 2 s later and /__stats.
import json, os, socket, statistics, subprocess, sys, time

def req(port, path, headers=""):
    s = socket.create_connection(("127.0.0.1", port)); t = time.monotonic_ns()
    s.sendall(f"GET {path} HTTP/1.0\r\nHost: p\r\n{headers}\r\n".encode())
    first = s.recv(1); ttfb = (time.monotonic_ns() - t) / 1e6
    data = first
    while True:
        b = s.recv(65536)
        if not b: break
        data += b
    s.close(); return ttfb, data

def smaps(pid):
    d = {}
    for line in open(f"/proc/{pid}/smaps_rollup"):
        p = line.split()
        if len(p) >= 2 and p[1].isdigit(): d[p[0].rstrip(':')] = int(p[1])
    for line in open(f"/proc/{pid}/status"):
        if line.startswith(("VmRSS", "Threads", "RssAnon", "RssFile")): d[line.split(':')[0]] = int(line.split()[1])
    return d

def files(pid):
    agg = {}; cur = None
    for line in open(f"/proc/{pid}/smaps"):
        parts = line.split()
        if '-' in parts[0] and len(parts) >= 5 and not parts[0].endswith(':'):
            cur = os.path.basename(parts[5]) if len(parts) > 5 else '[anon]'
        elif parts[0] == 'Rss:':
            agg[cur] = agg.get(cur, 0) + int(parts[1])
    return agg

def cpu(pid):
    f = open(f"/proc/{pid}/stat").read().rsplit(")", 1)[1].split()
    return (int(f[11]) + int(f[12])) * 1000 / os.sysconf("SC_CLK_TCK")

def run(dir, mode, env, port, first_path, hdr):
    e = dict(os.environ, PROBE_MODE=mode, ASPNETCORE_URLS=f"http://127.0.0.1:{port}", **env)
    t0 = time.monotonic_ns(); e["PROBE_T0"] = str(t0)
    p = subprocess.Popen([os.path.abspath(os.path.join(dir, "StartupProbe"))], env=e, stdout=subprocess.PIPE, text=True, cwd=dir)
    line = p.stdout.readline(); started = (time.monotonic_ns() - t0) / 1e6; cpu_started = cpu(p.pid)
    phases = {k: v for k, v in (x.split('=') for x in line.split()[1:])}
    ttfb1, body = req(port, first_path, hdr)
    assert b"200 OK" in body[:20], body[:200]
    for _ in range(98): req(port, first_path, hdr)
    ttfb100, _ = req(port, first_path, hdr)
    time.sleep(2)
    cpu_rest = cpu(p.pid); sm = smaps(p.pid); fl = files(p.pid)
    _, st = req(port, "/__stats")
    stats = json.loads(st.split(b"\r\n\r\n", 1)[1])
    p.kill(); p.wait()
    return dict(cpu_started=cpu_started, cpu_rest=cpu_rest, started=started, ttfb1=ttfb1, ttfb100=ttfb100, phases=phases, smaps=sm, stats=stats, files=fl, pid=p.pid, bytes=len(body))

if __name__ == "__main__":
    n = int(sys.argv[1]); variants = []
    for a in sys.argv[2:]:
        label, spec = a.split("=", 1); parts = spec.split(":")
        env = dict(kv.split("=", 1) for kv in parts[2].split(",")) if len(parts) > 2 and parts[2] else {}
        variants.append((label, parts[0], parts[1], env))
    res = {v[0]: [] for v in variants}; port = 15000 + os.getpid() % 1000 * 10
    for i in range(n):
        for label, d, mode, env in variants:
            port += 1
            path = "/users"; hdr = env.pop("_HDR", "") if "_HDR" in env else ""
            res[label].append(run(d, mode, env, port, path, hdr))
    print(json.dumps(res))
