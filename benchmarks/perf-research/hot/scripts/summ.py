import re,sys,collections
d=collections.defaultdict(list); b={}
for l in open(sys.argv[1]):
    m=re.match(r"(\S+) (\S+): (\d+) B/op; instr/op min (\d+) median (\d+) max (\d+)",l)
    if m: d[(m.group(2),m.group(1))].append(int(m.group(5))); b[(m.group(2),m.group(1))]=int(m.group(3))
bins=sorted({k[1] for k in d}, key=lambda x:(x not in ('bin-base','bin-A'),x))
sc=[]
for k in d:
    if k[0] not in sc: sc.append(k[0])
print("| scenario | "+" | ".join(bins)+" |"); print("|---|"+"---:|"*len(bins))
for s in sc:
    row=[]
    for bn in bins:
        v=d.get((s,bn))
        if not v: row.append("-"); continue
        base=d.get((s,'bin-base'))
        delta="" if bn=='bin-base' or not base else f" ({(sum(v)/len(v)/(sum(base)/len(base))-1)*100:+.1f}%)"
        row.append(f"{b[(s,bn)]} B; {min(v)/1000:.1f}–{max(v)/1000:.1f}k{delta}")
    print(f"| {s} | "+" | ".join(row)+" |")
