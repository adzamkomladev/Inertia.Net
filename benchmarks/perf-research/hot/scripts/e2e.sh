#!/usr/bin/env bash
# e2e.sh BUILD MODE NAME PATH [header...]: Kestrel server (pinned CPUs 0-1) + raw-socket load client (CPUs 2-5); prints B/request and instructions:u/request.
H=$(dirname $0); BUILD=$1; MODE=$2; NAME=$3; URLPATH=$4; shift 4
PORT=$((52000 + RANDOM % 2000))
HDRS=(); for h in "$@"; do HDRS+=(--header "$h"); done
PROBE_MODE=$MODE DOTNET_gcServer=0 ASPNETCORE_URLS=http://127.0.0.1:$PORT taskset -c 0-1 dotnet $H/$BUILD/Inertia.Net.HostingProbe.dll > /dev/null 2>&1 &
PID=$!
for i in $(seq 50); do curl -s -o /dev/null http://127.0.0.1:$PORT/healthz && break; sleep 0.2; done
SRVPID=$(pgrep -P $PID -f HostingProbe || echo $PID)
L="taskset -c 2-5 dotnet $H/hp-base/Inertia.Net.HostingProbe.dll load http://127.0.0.1:$PORT$URLPATH --connections 8"
$L --seconds 3 --warmup 2 "${HDRS[@]}" > /dev/null
A0=$(curl -s http://127.0.0.1:$PORT/__alloc)
perf stat -x, -e instructions:u -p $PID -o $H/perfstat.$$ -- sleep 9.5 &
PS=$!
OUT=$($L --seconds 8 --warmup 1 "${HDRS[@]}")
wait $PS
A1=$(curl -s http://127.0.0.1:$PORT/__alloc)
kill $PID; wait $PID 2>/dev/null
INS=$(awk -F, '/instructions/{print $1}' $H/perfstat.$$); rm -f $H/perfstat.$$
python3 - "$OUT" $A0 $A1 $INS "$BUILD" "$NAME" <<'PY'
import json,sys
r=json.loads(sys.argv[1]); a0,a1,ins=int(sys.argv[2]),int(sys.argv[3]),int(sys.argv[4])
req=r["rps"]*8
# perf window 9.5 s covers 1 s warmup + 8 s measured + slack: scale instructions by the requests served in the whole window (rps x 9)
print(f"{sys.argv[5]:11} {sys.argv[6]:22} rps={r["rps"]:>9} err={r["errors"]} B/req={(a1-a0)/(r["rps"]*9):7.0f} instr/req={ins/(r["rps"]*9):8.0f}")
PY
