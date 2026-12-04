# cat.py perf.data -> CPU share by category, main thread (comm dotnet), self time
import subprocess, sys, re, collections
out = subprocess.run(["perf","report","-i",sys.argv[1],"--comm","dotnet","--no-children","--sort","dso,symbol","--percent-limit","0","--stdio","-g","none"],capture_output=True,text=True).stdout
cats=collections.OrderedDict((k,0.0) for k in ["Inertia.Net","STJ writer/converters","text encode/transcode (STJ)","ASP.NET Core / headers / DI","async/Task machinery","casts/type checks","GC + allocation (coreclr)","other runtime/native","collections/other BCL"])
top=collections.defaultdict(float)
for line in out.splitlines():
    m=re.match(r"\s+([\d.]+)%\s+(\S.*?)\s{2,}(?:\[\.\]\s+)?(.*)$",line)
    if not m: continue
    pct=float(m.group(1)); dso=m.group(2); sym=m.group(3)
    s=sym
    if "Inertia.Net" in s and "Benchmarks" not in s: c="Inertia.Net"
    elif "TextEncoder" in s or "Utf8Utility" in s or "Encodings.Web" in s or "Transcod" in s: c="text encode/transcode (STJ)"
    elif "System.Text.Json" in s: c="STJ writer/converters"
    elif "AspNetCore" in s or "Microsoft.Extensions" in s or "DependencyInjection" in s or "OrdinalIgnoreCase" in s: c="ASP.NET Core / headers / DI"
    elif "CompilerServices.Async" in s or "System.Threading.Tasks" in s or "ValueTask" in s or "ExecutionContext" in s: c="async/Task machinery"
    elif "CastHelpers" in s: c="casts/type checks"
    elif "libcoreclr" in dso or "WriteBarrier" in s or "JIT_" in s or "Alloc" in s: c="GC + allocation (coreclr)"
    elif "[JIT]" in dso or ".dll" in dso: c="collections/other BCL"
    else: c="other runtime/native"
    cats[c]+=pct; top[(c,s[:120])]+=pct
tot=sum(cats.values())
for k,v in cats.items(): print(f"{v*100/tot:5.1f}%  {k}")
if len(sys.argv)>2:
    for (c,s),v in sorted(top.items(),key=lambda x:-x[1])[:int(sys.argv[2])]: print(f"   {v*100/tot:5.1f}% [{c}] {s}")
