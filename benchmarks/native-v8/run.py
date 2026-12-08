"""Run from benchmarks/native-v8 on Linux. Start a fresh .NET process per cell."""
import argparse
import csv
import json
import os
from pathlib import Path
import selectors
import shutil
import signal
import statistics
import subprocess
import sys
import time
import traceback

parser = argparse.ArgumentParser()
parser.add_argument('--fixtures', default='../../tests/Inertia.Net.Ssr.QuickJs.Tests/Fixtures')
parser.add_argument('--seconds', type=int, default=5)
parser.add_argument('--rounds', type=int, default=3)
parser.add_argument('--workers', type=int, nargs='+', default=[1, 4, 10])
parser.add_argument('--modes', nargs='+', default=['jit', 'aot'])
parser.add_argument('--frameworks', nargs='+', default=['react', 'vue', 'svelte'])
parser.add_argument('--pages', nargs='+', default=['todos-25'])
parser.add_argument('--engines', nargs='+', default=['v8', 'quickjs', 'node', 'bun', 'clearscript'])
args = parser.parse_args()
dotnet = Path(shutil.which('dotnet')).resolve()
os.environ['DOTNET_ROOT'] = str(dotnet.parent)
fxr = max((dotnet.parent / 'host/fxr').glob('*/libhostfxr.so'),
          key=lambda p: tuple(map(int, p.parent.name.split('.'))))
os.environ['BENCH_HOSTFXR'] = str(fxr)
dll = Path('bin/jit/Inertia.Net.Benchmarks.dll').resolve()
hz = os.sysconf('SC_CLK_TCK')
page_size = os.sysconf('SC_PAGE_SIZE')

def processes(pid):
    children = set()
    for path in Path(f'/proc/{pid}/task').glob('*/children'):
        try:
            children.update(map(int, path.read_text().split()))
        except FileNotFoundError:
            pass
    return [pid, *sorted(children)]

def cpu(pids):
    return sum(sum(map(int, Path(f'/proc/{pid}/stat').read_text().split()[13:15])) for pid in pids) / hz

def rss(pids):
    return sum(int(Path(f'/proc/{pid}/statm').read_text().split()[1]) for pid in pids) * page_size / 2**20

def run(engine, framework, page, workers, mode):
    flavor = {'v8': 'DIRECT', 'clearscript': 'CLEAR_ONLY'}.get(engine, 'BASIC')
    host = [Path('bench-v8').resolve() if engine == 'v8' else dotnet, dll] if mode == 'jit' else [
        Path(f'bin/{flavor}/Inertia.Net.Benchmarks').resolve()]
    if mode == 'aot' and engine == 'v8':
        host = [Path('bench-v8').resolve(), Path('bin/DIRECT/Inertia.Net.Benchmarks.so').resolve()]
    cmd = [*host, engine, framework, page, str(workers), str(args.seconds), args.fixtures, mode]
    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stdin=subprocess.PIPE,
                            start_new_session=True, bufsize=0)
    try:
        with selectors.DefaultSelector() as sel:
            sel.register(proc.stdout, selectors.EVENT_READ)
            deadline = time.monotonic() + 60 + args.seconds
            samples = []
            pids = []
            while time.monotonic() < deadline:
                if pids:
                    samples.append(rss(pids))
                if not sel.select(.05):
                    continue
                line = proc.stdout.readline().decode().strip()
                if line == 'BEGIN':
                    pids = processes(proc.pid)
                    if len(pids) != (1 + workers if engine in ('node','bun') else 1):
                        raise RuntimeError(f'Unexpected process count: {pids}')
                    start = cpu(pids)
                    samples.append(rss(pids))
                elif line.startswith('END '):
                    used = cpu(pids) - start
                    count, elapsed, p50, p99 = json.loads(line[4:])
                    if processes(proc.pid) != pids:
                        raise RuntimeError('Child process changed during measurement')
                    proc.stdin.close()
                    if proc.wait(timeout=20):
                        raise RuntimeError((cmd, proc.returncode))
                    return [int(count), round(elapsed, 3), round(count/elapsed, 1),
                            round(1000*used/count, 3), round(p50, 3), round(p99, 3),
                            round(statistics.median(samples), 1), round(max(samples), 1), len(samples)]
                elif not line and proc.poll() is not None:
                    raise RuntimeError((cmd, proc.returncode))
                elif line:
                    print(line, file=sys.stderr)
            raise TimeoutError(cmd)
    finally:
        if proc.poll() is None:
            os.killpg(proc.pid, signal.SIGKILL)
            proc.wait()

writer = csv.writer(sys.stdout, lineterminator='\n')
failed = set()
writer.writerow(['round','framework','page','workers','engine','mode','renders','seconds','renders_s',
                 'cpu_ms','p50_ms','p99_ms','median_rss_mib','peak_rss_mib','samples'])
for i in range(args.rounds):
    for framework in args.frameworks:
        for page in args.pages:
            for workers in args.workers:
                shift = i % len(args.engines)
                for engine in args.engines[shift:] + args.engines[:shift]:
                    for mode in (args.modes if i % 2 == 0 else args.modes[::-1]):
                        key = (framework, page, workers, engine, mode)
                        if key in failed:
                            continue
                        for attempt in range(2):
                            try:
                                values = run(engine, framework, page, workers, mode)
                                break
                            except Exception:
                                traceback.print_exc()
                                print('Discarded failed process:', key, i+1, attempt+1, file=sys.stderr)
                        else:
                            failed.add(key)
                            continue
                        writer.writerow([i+1, framework, page, workers, engine, mode, *values])
                        sys.stdout.flush()
if failed:
    sys.exit(f'Failed configurations: {sorted(failed)}')
