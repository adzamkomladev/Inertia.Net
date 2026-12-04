import json, statistics as S, sys
d = json.load(open(sys.argv[1]))
def ph(r, k, i): return float(r['phases'][k].split('/')[i])
def f(vals): vals = sorted(vals); return f"{S.median(vals):.1f} [{vals[0]:.1f}-{vals[-1]:.1f}]"
cols = [("CPU ms to started", lambda r: r['cpu_started']), ("CPU ms at rest (after 100 req)", lambda r: r['cpu_rest']), ("started ms", lambda r: r['started']), ("ttfb1 ms", lambda r: r['ttfb1']), ("ttfb100 ms", lambda r: r['ttfb100']),
        ("build->started ms", lambda r: ph(r,'started',0)-ph(r,'build',0)),
        ("services phase ms", lambda r: ph(r,'services',0)-ph(r,'builder',0)),
        ("pipeline phase ms", lambda r: ph(r,'pipeline',0)-ph(r,'build',0)),
        ("JIT@started", lambda r: ph(r,'started',1)), ("JIT@rest", lambda r: r['stats']['jitMethods']),
        ("JIT ms@rest", lambda r: r['stats']['jitMs']),
        ("RSS MB", lambda r: r['smaps']['VmRSS']/1024), ("RssAnon MB", lambda r: r['smaps']['RssAnon']/1024),
        ("RssFile MB", lambda r: r['smaps']['RssFile']/1024), ("Pss MB", lambda r: r['smaps']['Pss']/1024),
        ("PrivDirty MB", lambda r: r['smaps']['Private_Dirty']/1024),
        ("GC heap KB", lambda r: r['stats']['gcHeapSize']/1024), ("GC committed KB", lambda r: r['stats']['gcCommitted']/1024),
        ("alloc KB", lambda r: r['stats']['allocated']/1024),
        ("assemblies", lambda r: r['stats']['assemblies']), ("threads", lambda r: r['smaps']['Threads']), ("timers", lambda r: r['stats']['timers'])]
print("| metric | " + " | ".join(d) + " |"); print("|---|" + "---:|" * len(d))
for name, fn in cols: print(f"| {name} (n={len(next(iter(d.values())))}) | " + " | ".join(f([fn(r) for r in runs]) for runs in d.values()) + " |")
