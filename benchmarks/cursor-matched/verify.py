"""Validate raw checkpoints, summarize trials and classify actual plans."""
import argparse
import json
import re
import statistics
from collections import defaultdict
from pathlib import Path


def matrix(smoke):
    cases = [(provider, version, mode) for provider in ('sqlite', 'postgres') for version, mode in
             [('1.13.8', 'regular'), ('1.14.0', 'regular'), ('1.14.0', 'compiled')]]
    for number in range(1, 2 if smoke else 4):
        for case in cases if number % 2 else reversed(cases):
            yield number, *case


def require(ok, message):
    if not ok:
        raise ValueError(message)


def analyze(item, postgres):
    text = '\n'.join(item['plan'])
    require('feed_seek' in text and 'Sort' not in text and 'TEMP B-TREE' not in text, text)
    if postgres:
        condition = next(line for line in item['plan'] if 'Index Cond:' in line)
        removed = re.search(r'Rows Removed by Filter: (\d+)', text)
        require(re.search(r'actual rows=26(?:\.0+)? loops=1', text) and 'Buffers:' in text, text)
        require(('Backward' in text) == (item['direction'] == 'previous'), text)
        detail = f"{'backward' if 'Backward' in text else 'forward'}, filtered={removed[1] if removed else 0}"
    else:
        require('SEARCH' in text, text)
        condition = text
        detail = 'covering' if 'COVERING' in text else 'non-covering'
    require('Tenant' in condition, text)
    if item['direction'] != 'first':
        sign = '<' if item['direction'] == 'next' else '>'
        require(re.search(r'Score"?\s*' + sign, condition), text)
    return detail


def verify(target, smoke, partial=False):
    env = json.loads((target / 'environment.json').read_text())
    seconds = 1 if smoke else 30
    require((env['seconds'], env['driver'], env['app'], env['database']) == (seconds, [6, 7], '0-5', '0-5'), 'environment')
    schedule = list(matrix(smoke))
    files = sorted(target.glob('trial-*.json'))
    require(len(files) <= len(schedule) and (partial or len(files) == len(schedule)), 'trial count')
    runs, engines, contracts = set(), {}, {}
    groups, plans = defaultdict(list), defaultdict(set)
    ids = sorted(range(0, 200000, 2), key=lambda i: (-(i // 128), i))
    for index, path in enumerate(files):
        r = json.loads(path.read_text())
        number, provider, version, mode = schedule[index]
        key = provider, version, mode
        require(path.name == f'trial-{index:02}.json' and (r['round'], r['provider'], r['adapter'], r['mode']) == schedule[index], path)
        require(r['core'] == version and r['compiled'] == (mode == 'compiled') and r['postgres'] == (provider == 'postgres'), path)
        require(r['affinity'] == 63 and r['run'] not in runs and r['runtime'].startswith('10.'), path)
        runs.add(r['run'])
        for name, value in [('runtime', r['runtime']), (provider, r['engine'])]:
            require(engines.setdefault(name, value) == value, path)
        m = r['metrics']
        n = m['count']
        require(m['elapsed'] >= seconds and n == m['sql'] and n >= 4 and n % 4 == 0, path)
        require(0 < m['p50'] <= m['p95'] <= m['p99'] <= 1000000 and m['allocated'] > 0 and m['cpuMs'] > 0, path)
        groups[key].append((n, n / m['elapsed'], m['allocated'] / n, m['cpuMs'] * 1000 / n, m['p50'], m['p95'], m['p99']))
        require(len(r['plans']) == 6, path)
        for i, item in enumerate(r['plans']):
            tenant, slot = divmod(i, 3)
            direction = ('first', 'next', 'previous')[slot]
            offset = (0, 75000, 74975)[slot]
            probe = item['probe']
            require(item['direction'] == direction and probe['Tenant'] == tenant, path)
            require(probe['Ids'] == [x + tenant for x in ids[offset:offset+25]], path)
            require(probe['Next'] and bool(probe['Previous']) == bool(slot) and bool(probe['Cursor']) == bool(slot), path)
            require(contracts.setdefault(i, probe) == probe, path)
            require('ORDER BY' in item['Sql'] and 26 in item['Parameters'].values(), path)
            plans[key, direction].add(analyze(item, r['postgres']))
    if partial:
        return
    print('SMOKE ONLY' if smoke else 'Medians [min, max]', engines)
    for key, rows in groups.items():
        print(*key)
        for label, values in zip(('pages', 'pages/s', 'B/page', 'app CPU us/page', 'p50 us', 'p95 us', 'p99 us'), zip(*rows)):
            print(f'  {label}: {statistics.median(values):.2f} [{min(values):.2f}, {max(values):.2f}]')
        for direction in ('first', 'next', 'previous'):
            print(' ', direction, 'tenant' if direction == 'first' else 'tenant + score', sorted(plans[key, direction]))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('directory', type=Path)
    parser.add_argument('--smoke', action='store_true')
    args = parser.parse_args()
    verify(args.directory, args.smoke)
