"""Measure reservations using disposable loopback databases and fresh scopes for every trial."""
import asyncio
import contextlib
import os
from pathlib import Path
import secrets
import subprocess
import sys

HERE = Path(__file__).resolve().parent
PROBE = HERE / 'bin/Release/net10.0/SharedPwa.dll'
LOOPBACK = '127.0.0.1'


def docker(*args):
    return subprocess.check_output(['docker', *args], text=True).strip()


@contextlib.contextmanager
def database(name):
    password = secrets.token_hex(18)
    image, port = ('postgres:18', '5432') if name == 'postgres' else ('redis:8.2-alpine', '6379')
    startup = ['-e', 'POSTGRES_PASSWORD=' + password] if name == 'postgres' else []
    flags = [] if name == 'postgres' else ['redis-server', '--appendonly', 'yes', '--appendfsync', 'always', '--maxmemory-policy', 'noeviction']
    container = docker('run', '-d', '-p', LOOPBACK + '::' + port, *startup, image, *flags)
    try:
        yield int(docker('port', container, port).split(':')[-1]), password, container
    finally:
        docker('rm', '-fv', container)


async def relay(reader, writer, delay):
    try:
        while data := await reader.read(65536):
            if delay:
                await asyncio.sleep(delay)
            writer.write(data)
            await writer.drain()
    except ConnectionError:
        pass
    finally:
        writer.close()


async def proxy(reader, writer, port, delay):
    upstream, downstream = await asyncio.open_connection(LOOPBACK, port)
    await asyncio.gather(relay(reader, downstream, 0), relay(upstream, writer, delay))


async def run(name, delay=0, port=0, password=''):
    env = os.environ.copy()
    if name == 'postgres':
        env['POSTGRES_URL'] = f'Host={LOOPBACK};Port={port};Username=postgres;Password={password};SSL Mode=Disable'
    if name == 'redis':
        env['REDIS_URL'] = f'{LOOPBACK}:{port},allowAdmin=true'
    process = await asyncio.create_subprocess_exec('dotnet', str(PROBE), name, str(delay), '3', env=env)
    if await process.wait():
        raise RuntimeError(name)


async def main():
    subprocess.run(['dotnet', 'build', str(HERE / 'SharedPwa.csproj'), '-c', 'Release', '-warnaserror'],
                   stdout=sys.stderr, check=True)
    print('provider,delay_ms,round,case,count,p50_ms,p95_ms,p99_ms,process_bytes_per_op,scripts_per_op,ops_per_second', flush=True)
    await run('sqlite')
    for name in ['redis', 'postgres']:
        with database(name) as (port, password, container):
            ping = ['pg_isready', '-h', LOOPBACK, '-U', 'postgres'] if name == 'postgres' else ['redis-cli', 'ping']
            for _ in range(60):
                if not subprocess.call(['docker', 'exec', container, *ping], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL):
                    break
                await asyncio.sleep(.5)
            else:
                raise TimeoutError(name)
            for delay in [0, 2]:
                async with await asyncio.start_server(
                        lambda r, w: proxy(r, w, port, delay / 1000), LOOPBACK, 0) as listener:
                    await run(name, delay, listener.sockets[0].getsockname()[1], password)


asyncio.run(main())
