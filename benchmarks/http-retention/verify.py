"""Rebuild expected responses and select the first fully matched schedule per scenario."""
import argparse
import csv
import hashlib
import json
import math
import sys
from functools import cache
from pathlib import Path
from statistics import median

VARIANTS = [('1.13.8', False), ('1.14.0', False), ('1.14.0', True)]
WIDTHS = {'text': 4, 'integers': 8, 'output': 6}
SLOTS = {'text': 4, 'integers': 32, 'output': 3}


@cache
def reference(case, slot):
    if case == 'output':
        value = ','.join(f'item-{i}' for i in range(1, 10001))
        slot = 0
    elif case == 'text':
        value = 'x' * (1024 * (256, 350, 512, 1024)[slot])
    else:
        value = list(range(1000 * slot, 1000 * (slot + 1)))
    page = dict(component='Probe', props=dict(errors={}, data=value), url=f'/page/{slot}',
                version='1', sharedProps=['errors'])
    if case == 'integers':
        page['preserveBigIntegers'] = True
    raw = json.dumps(page, separators=(',', ':')).encode()
    return hashlib.sha256(raw).hexdigest(), len(raw)


def verify(row, plan):
    case = plan['scenario']
    width = WIDTHS[case]
    n = plan['seconds'] * plan['hz'] * width
    assert row['plan'] == plan and row['width'] == width
    assert row['timed'] + row['drain'] == n and 0 <= row['drain'] <= n
    assert 0 <= row['missed'] <= n // width
    assert 0 <= row['p99Lag'] <= row['maxLag'] and row['driverMs'] > 0
    p50, p95, p99 = row['latency']
    assert 0 < p50 <= p95 <= p99
    assert len(row['refs']) == SLOTS[case]
    for i, ref in enumerate(row['refs']):
        assert (ref['digest'], ref['decoded']) == reference(case, i)
        if case == 'output' and i:
            assert 0 < ref['bytes'] < ref['decoded']
        else:
            assert ref['bytes'] == ref['decoded']
    fills = (3 if plan['enabled'] else 1) if case == 'output' else SLOTS[case] + 12 * width
    for stage in ['before', 'after', 'resting', 'collected']:
        snapshot = row[stage]
        assert snapshot['handlers'] == fills + (0 if stage == 'before' or case == 'output' else n)
        assert snapshot['producers'] == (32 if case == 'integers' else 0)
        assert not snapshot['serverGc']
        assert 0 < snapshot['heap'] and 0 < snapshot['rss']
    assert 0 < row['live']['arrays'] < row['live']['bytes']
    start, end = row['before'], row['after']
    metrics = dict(
        p50Ms=p50, p95Ms=p95, p99Ms=p99, maxLagMs=row['maxLag'], p99LagMs=row['p99Lag'],
        appCpuMs=end['cpu'] - start['cpu'], driverCpuMs=row['driverMs'],
        allocatedPerRequest=(end['allocated'] - start['allocated']) / n,
        gcPauseMs=end['pause'] - start['pause'], gen2=end['gen2'] - start['gen2'],
        peakRss=end['peak'], idleRss=row['resting']['rss'], idleHeap=row['resting']['heap'],
        collectedHeap=row['collected']['heap'], liveByteArrays=row['live']['arrays'],
        liveArrayBytes=row['live']['bytes'],
        bodyBytes=sum(row['refs'][i % SLOTS[case]]['bytes'] for i in range(n)),
    )
    assert all(math.isfinite(x) and x >= 0 for x in metrics.values())
    return metrics


def summarize(rows, smoke):
    rounds, seconds, idle = (1, 1, 1) if smoke else (3, 30, 10)
    assert len({r[s]['runtime'] for r in rows for s in ['before', 'after', 'resting', 'collected']}) == 1
    source = iter(rows)
    accepted = responses = rejected = 0
    for case in WIDTHS:
        for hz in [5, 2, 1]:
            matched = True
            samples = {v: [] for v in VARIANTS}
            for rnd in range(1, rounds + 1):
                for version, enabled in VARIANTS[::-1] if rnd == 2 else VARIANTS:
                    row = next(source)
                    plan = dict(scenario=case, hz=hz, seconds=seconds, idle=idle, round=rnd,
                                version=version, enabled=enabled)
                    samples[version, enabled].append(verify(row, plan))
                    matched &= row['missed'] == row['drain'] == 0
            if not matched and not smoke:
                rejected += 3 * rounds
                continue
            for (version, enabled), trials in samples.items():
                accepted += rounds
                responses += rounds * seconds * hz * WIDTHS[case]
                for name in trials[0]:
                    values = [t[name] for t in trials]
                    yield [case, version, int(enabled), hz, name, min(values), median(values), max(values)]
            break
        else:
            raise ValueError(f'No matched schedule for {case}')
    assert next(source, None) is None
    print(f'{accepted} verified trials, {responses} offered responses, {rejected} rejected trials', file=sys.stderr)


if __name__ == '__main__':
    if not __debug__:
        sys.exit('Run without -O')
    parser = argparse.ArgumentParser()
    parser.add_argument('file', type=Path)
    parser.add_argument('--smoke', action='store_true')
    args = parser.parse_args()
    records = list(map(json.loads, args.file.read_text().splitlines()))
    results = list(summarize(records, args.smoke))
    writer = csv.writer(sys.stdout, lineterminator='\n')
    writer.writerow(['scenario', 'version', 'enabled', 'hz', 'metric', 'min', 'median', 'max'])
    writer.writerows(results)
