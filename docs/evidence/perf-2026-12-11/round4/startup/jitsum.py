# Summarizes a DOTNET_JitStdOutFile + DOTNET_JitDisasmSummary=1 list: methods and IL bytes by group (namespace prefix) and tier.
# usage: python3 -I jitsum.py FILE [--diff OTHER] [--list PREFIX]
import re, sys, collections

LINE = re.compile(r'JIT compiled (.+?) \[([^,\]]+)(?:, [^\]]*?IL size=(\d+))?')

def load(path):
    out = []
    for l in open(path, encoding='utf-8', errors='replace'):
        m = LINE.search(l)
        if m:
            out.append((m.group(1), m.group(2), int(m.group(3) or 0)))
    return out

def group(name):
    # Instantiation arguments in [...] belong to the caller's group: classify by the declaring type's namespace.
    t = name.split(':')[0]
    for p, g in [('Inertia.Net', 'Inertia.Net'), ('Program', 'App'), ('Data', 'App'), ('AppJson', 'App'), ('ContentRoot', 'App'), ('Counter', 'App'),
                 ('System.Text.Json', 'STJ'), ('Microsoft.AspNetCore.DataProtection', 'DataProtection'), ('System.Security.Cryptography', 'Crypto'),
                 ('Microsoft.Extensions.DependencyInjection', 'DI'), ('Microsoft.Extensions.Options', 'Options'), ('Microsoft.Extensions.Http', 'HttpClientFactory'),
                 ('System.Net.Http', 'System.Net.Http'), ('Microsoft.Extensions.Caching', 'Caching'), ('Microsoft.Extensions.Diagnostics', 'Metrics'),
                 ('System.Diagnostics.Metrics', 'Metrics'), ('Microsoft.Extensions.Hosting', 'Hosting'), ('Microsoft.AspNetCore.Hosting', 'Hosting'),
                 ('Microsoft.AspNetCore.Routing', 'Routing'), ('Microsoft.AspNetCore.Http', 'AspNetCore.Http'), ('Microsoft.AspNetCore.Server.Kestrel', 'Kestrel'),
                 ('Microsoft.Extensions.Logging', 'Logging'), ('Microsoft.Extensions.Configuration', 'Configuration'), ('System.Linq', 'Linq'),
                 ('System.Collections', 'Collections'), ('System.Runtime.CompilerServices', 'CompilerServices'), ('System.Threading', 'Threading'),
                 ('System.Xml', 'Xml'), ('System.IO', 'IO'), ('System.Text.RegularExpressions', 'Regex'), ('System.', 'System.*'), ('Microsoft.', 'Microsoft.*')]:
        if t.startswith(p):
            return g
    return 'other'

def summarize(rows):
    c = collections.Counter(); il = collections.Counter(); tiers = collections.Counter()
    for name, tier, size in rows:
        g = group(name); c[g] += 1; il[g] += size; tiers[tier] += 1
    return c, il, tiers

rows = load(sys.argv[1])
if '--list' in sys.argv:
    p = sys.argv[sys.argv.index('--list') + 1]
    base = set(n for n, _, _ in load(sys.argv[sys.argv.index('--diff') + 1])) if '--diff' in sys.argv else set()
    for n, t, s in rows:
        if n.startswith(p) and n not in base:
            print(t, s, n)
    sys.exit()
c, il, tiers = summarize(rows)
if '--diff' in sys.argv:
    base_rows = load(sys.argv[sys.argv.index('--diff') + 1])
    base_names = set(n for n, _, _ in base_rows)
    extra = [r for r in rows if r[0] not in base_names]
    c, il, tiers = summarize(extra)
    print(f'methods not in base: {len(extra)} (total {len(rows)} vs {len(base_rows)}), IL bytes {sum(r[2] for r in extra)}')
print('tiers:', dict(tiers))
for g, n in c.most_common():
    print(f'{g:20} {n:5} methods {il[g]:7} IL bytes')
