import assert from 'node:assert/strict';
import { createInterface } from 'node:readline';

const matrix = process.argv[2];
assert([undefined, '--memory', '--shared'].includes(matrix) && process.argv.length <= 3,
    'Usage: node summarize.mjs [--memory|--shared] < trials.jsonl');
const expected = new Set();
if (matrix) {
    const stores = matrix === '--memory' ? ['memory'] : ['redis', 'local', 'cluster', 'postgres', 'outage'];
    for (const store of stores) {
        const scenarios = ['hot', 'unique', 'pairs', 'shift', 'partial'];
        if (store !== 'outage') scenarios.push('expiry', 'clear');
        if (!['outage', 'memory'].includes(store)) scenarios.push('peers');
        for (const scenario of scenarios)
            for (const width of [1, 16, 64]) expected.add(`${store}/${scenario}/${width}`);
    }
}

function audit(row) {
    const { servers, seconds, hz, width, offered, timed, missedBursts, scenario, store } = row;
    const sum = field => servers.reduce((total, server) => total + server[field], 0);
    assert.equal(row.appCpus, '0-5');
    assert.equal(row.diagnostic, false);
    assert.equal(seconds, 30);
    assert.equal(row.idle, 5);
    assert([1, 2, store === 'memory' ? 10 : 5].includes(hz) && (scenario !== 'expiry' || hz <= 2));
    assert.equal(offered, seconds * hz * width);
    assert(Number.isSafeInteger(timed) && timed > 0 && timed <= offered);
    assert(Number.isSafeInteger(missedBursts) && missedBursts >= 0 && missedBursts <= seconds * hz);
    assert.equal(row.matched, !missedBursts && timed === offered);
    assert.equal(row.rps, timed / seconds);
    assert.equal(servers.length, scenario === 'peers' ? 2 : 1);
    assert.equal(sum('handlers'), offered);
    assert.equal(sum('producers'), row.producers);
    assert.equal(sum('allocated') / offered, row.allocatedPerRequest);
    assert.equal(row.rssKiB.length, seconds);
    assert(row.rssKiB.every(sample => sample.length === servers.length &&
        sample.every(value => Number.isSafeInteger(value) && value > 0)));
    assert(row.p50Ms > 0 && row.p50Ms <= row.p95Ms && row.p95Ms <= row.p99Ms);
    assert(row.bytes > 0 && row.maxLagMs >= 0);
    for (const server of servers) {
        for (const field of ['cpuMs', 'gcPauseMs', 'idleRss', 'idleHeap', 'collectedHeap', 'collectedRss'])
            assert(Number.isFinite(server[field]) && server[field] >= 0, `Invalid ${field}`);
    }
    const errors = servers.some(s => Object.entries(s.metrics).some(([k, v]) => k.endsWith('/error') && v > 0));
    assert.equal(errors, store === 'outage');
    if (scenario === 'unique') assert.equal(row.producers, offered);
    if (scenario === 'hot' && store !== 'outage') assert.equal(row.producers, 1);
}

let machine;
const groups = new Map();
for await (const line of createInterface({ input: process.stdin })) {
    const row = JSON.parse(line);
    const { host, appCpus, store, scenario, width, seconds, idle, hz } = row;
    if (matrix) {
        assert(host && (machine ??= host) === host, 'Missing or mixed hosts');
        audit(row);
    }
    const key = JSON.stringify({ host, appCpus, store, scenario, width, seconds, idle, hz });
    if (!groups.has(key)) groups.set(key, new Map());
    const trials = groups.get(key);
    const id = `${row.round}/${row.version}`;
    if (trials.has(id)) throw Error(`Duplicate trial ${key} ${id}`);
    trials.set(id, row);
}
if (matrix) {
    for (const [key, trials] of groups) {
        const { store, scenario, width } = JSON.parse(key);
        assert(expected.delete(`${store}/${scenario}/${width}`), `Unexpected or repeated group: ${key}`);
        assert.deepEqual([...trials.keys()], [
            '1/1.13.8', '1/1.14.0', '2/1.14.0', '2/1.13.8', '3/1.13.8', '3/1.14.0',
        ], `Incomplete or out-of-order group: ${key}`);
    }
    assert.equal(expected.size, 0, `Missing groups: ${[...expected].join(', ')}`);
}
function range(values) {
    const sorted = values.sort((a, b) => a - b);
    const i = Math.floor(sorted.length / 2);
    return { min: sorted[0], median: (sorted[i] + sorted[sorted.length - 1 - i]) / 2, max: sorted.at(-1) };
}
for (const [key, trials] of groups) {
    const all = [...trials.values()];
    const rounds = new Set(all.map(r => r.round));
    for (const round of rounds) {
        const a = trials.get(`${round}/1.13.8`), b = trials.get(`${round}/1.14.0`);
        if (!a || !b || a.bytes !== b.bytes || a.offered !== b.offered)
            throw Error(`Missing or unequal pair ${key} round ${round}`);
    }
    if (all.some(r => !r.matched)) {
        console.error(`Unmatched group; lower the burst rate and repeat: ${key}`);
        process.exitCode = 1;
        continue;
    }
    for (const version of ['1.13.8', '1.14.0']) {
        const rows = all.filter(r => r.version === version);
        const summary = { ...JSON.parse(key), version, trials: rows.length,
            diagnostic: rows.length < 3 || rows.some(r => r.diagnostic),
            completions: rows.reduce((n, r) => n + r.timed, 0) };
        for (const k of ['p50Ms', 'p95Ms', 'p99Ms', 'producers', 'allocatedPerRequest', 'maxLagMs'])
            summary[k] = range(rows.map(r => r[k]));
        for (const k of ['cpuMs', 'gcPauseMs', 'idleRss', 'idleHeap', 'collectedHeap'])
            summary[k] = range(rows.map(r => r.servers.reduce((n, s) => n + s[k], 0)));
        console.log(JSON.stringify(summary));
    }
}
