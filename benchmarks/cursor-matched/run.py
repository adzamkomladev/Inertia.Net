"""One fresh .NET process and connection-local fixture per checkpoint."""
import argparse
import hashlib
import json
import os
import platform
import secrets
import subprocess
import time
from contextlib import contextmanager
from pathlib import Path

from verify import matrix, verify

ROOT = Path(__file__).resolve().parent
IMAGE = 'postgres@sha256:768da55bc59463b98ff61568830df30af8bd092a37cd58b96de65ce3ceb8b2a1'


def output(*args, **kwargs):
    return subprocess.check_output(args, text=True, **kwargs).strip()


@contextmanager
def database():
    password = secrets.token_hex(24)
    cid = output('docker', 'run', '--rm', '-d', '--cpuset-cpus=0-5', '-p', '127.0.0.1::5432',
                 '-e', 'POSTGRES_PASSWORD', IMAGE, env=dict(os.environ, POSTGRES_PASSWORD=password))
    try:
        address = output('docker', 'port', cid, '5432/tcp')
        if not address.startswith('127.0.0.1:'):
            raise RuntimeError(address)
        status = output('docker', 'exec', cid, 'cat', '/proc/1/status')
        if 'Cpus_allowed_list:\t0-5' not in status.splitlines():
            raise RuntimeError('database affinity')
        for _ in range(120):
            if subprocess.run(['docker', 'exec', cid, 'pg_isready', '-q', '-h', '127.0.0.1', '-U', 'postgres']).returncode == 0:
                break
            time.sleep(.5)
        else:
            raise RuntimeError('database startup')
        yield f'Host=127.0.0.1;Port={address.split(":")[1]};Username=postgres;Password={password};Database=postgres'
    finally:
        subprocess.run(['docker', 'rm', '-f', cid], check=True, stdout=subprocess.DEVNULL)


def save(path, data):
    temp = path.with_suffix('.tmp')
    temp.write_text(json.dumps(data, indent=2) + '\n')
    temp.replace(path)


def binary(version):
    return ROOT / 'bin' / version / 'Release/net10.0/CursorMatched.dll'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('directory', type=Path)
    parser.add_argument('--smoke', action='store_true')
    args = parser.parse_args()
    os.sched_setaffinity(0, {6, 7})
    target = args.directory
    target.mkdir(parents=True, exist_ok=True)
    seconds = 1 if args.smoke else 30
    files = [ROOT / name for name in ('Program.cs', 'CursorMatched.csproj', 'build.sh', 'run.py', 'verify.py')]
    packages = {}
    for version in ('1.13.8', '1.14.0'):
        files.extend(binary(version).parent.glob('*.dll'))
        libraries = json.loads((ROOT / 'obj' / version / 'project.assets.json').read_text())['libraries']
        for package in ('Inertia.Net', 'Inertia.Net.EntityFrameworkCore'):
            key = f'{package}/{version}'
            packages[key] = libraries[key]['sha512']
    environment = dict(seconds=seconds, platform=platform.platform(), host=platform.node(), image=IMAGE,
                       cpu=next(s for s in Path('/proc/cpuinfo').read_text().splitlines() if s.startswith('model name')),
                       driver=sorted(os.sched_getaffinity(0)), app='0-5', database='0-5', packages=packages,
                       sdk=output('dotnet', '--version', cwd=ROOT), runtimes=output('dotnet', '--list-runtimes'),
                       hashes={str(f.relative_to(ROOT)): hashlib.sha256(f.read_bytes()).hexdigest() for f in files})
    path = target / 'environment.json'
    if path.exists():
        if json.loads(path.read_text()) != environment:
            raise RuntimeError('environment changed; choose a fresh directory')
    else:
        if any(target.iterdir()):
            raise RuntimeError('expected empty directory')
        save(path, environment)
    verify(target, args.smoke, partial=True)
    with database() as connection:
        for index, (round_no, provider, version, mode) in enumerate(matrix(args.smoke)):
            path = target / f'trial-{index:02}.json'
            if path.exists():
                continue
            print(path, round_no, provider, version, mode, flush=True)
            result = json.loads(output('taskset', '-c', '0-5', 'dotnet', binary(version), provider, mode, str(seconds),
                                       env=dict(os.environ, CURSOR_DB=connection), timeout=seconds + 90))
            save(path, dict(round=round_no, provider=provider, mode=mode, **result))
            verify(target, args.smoke, partial=True)
    verify(target, args.smoke)


if __name__ == '__main__':
    main()
