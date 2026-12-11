# Splits a JitStdOutFile list (DOTNET_JitDisasmSummary=1) by the Marker.M<i> methods the probe app compiles after each phase (MARKERS=1).
# usage: python3 -I jitphases.py JIT_FILE PHASE_NAMES_COMMA [--list PHASE] [--top N]
import re, sys, collections
sys.path.insert(0, __file__.rsplit('/', 1)[0])
names = sys.argv[2].split(',')
LINE = re.compile(r'JIT compiled (.+?) \[([^,\]]+)(?:, [^\]]*?IL size=(\d+))?')
phase = 0; per = collections.defaultdict(list)
for l in open(sys.argv[1], encoding='utf-8', errors='replace'):
    m = LINE.search(l)
    if not m: continue
    name = m.group(1)
    mk = re.match(r'Marker:M(\d+)\(\)', name)
    if mk:
        phase = int(mk.group(1)) + 1; continue
    if 'Marker' in name or 'RuntimeMethodInfo' in name: pass
    per[phase].append((name, m.group(2), int(m.group(3) or 0)))
label = lambda i: names[i] if i < len(names) else f'after-{i}'
if '--list' in sys.argv:
    want = sys.argv[sys.argv.index('--list') + 1]
    top = int(sys.argv[sys.argv.index('--top') + 1]) if '--top' in sys.argv else 10**9
    i = names.index(want)
    for n, t, s in sorted(per[i], key=lambda r: -r[2])[:top]: print(t, s, n[:220])
    sys.exit()
for i in sorted(per):
    rows = per[i]
    inertia = sum(1 for r in rows if r[0].startswith('Inertia.Net'))
    print(f'{label(i):14} {len(rows):5} methods {sum(r[2] for r in rows):7} IL bytes  (Inertia.Net {inertia})')
