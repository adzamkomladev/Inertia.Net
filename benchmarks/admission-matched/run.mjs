import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { appendFileSync, readFileSync } from 'node:fs';
import { Agent, get } from 'node:http';
import { hostname } from 'node:os';
import { resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { setTimeout as sleep } from 'node:timers/promises';

const [action, profile, file, ...extra] = process.argv.slice(2);
if (!['run', 'verify'].includes(action) || !['smoke', 'full'].includes(profile) || !file || extra.length)
    throw Error('Usage: node run.mjs run|verify smoke|full CHECKPOINT.jsonl');
const checkpoint = resolve(file);
process.chdir(import.meta.dirname);
const smoke = profile === 'smoke';
const config = {
    profile, host: hostname(), node: process.version, appCpus: '0-5', driverCpus: '6-7',
    seconds: smoke ? 1 : 30, idleSeconds: smoke ? 1 : 5, width: 32, hz: smoke ? 10 : 2,
};
const { width, hz, seconds, idleSeconds } = config;
const offered = width * hz * seconds;
const controls = [['1.13.8', 'default'], ['1.14.0', 'default'], ['1.14.0', 'repeat']];
const plan = [];
for (const scenario of ['mixed', 'pairs']) {
    for (let round = 1; round <= (smoke ? 1 : 3); round++) {
        for (const [version, mode] of round === 2 ? controls.toReversed() : controls)
            plan.push({ ...config, scenario, round, version, mode, offered });
    }
}

function pathFor(scenario, burst, lane) {
    if (scenario === 'pairs') return `/page/p${Math.floor(burst / 2)}-${lane}`;
    return lane % 2 ? `/page/h${lane}` : `/page/u${burst}-${lane}`;
}

function metrics(spec, { before, after, idle, collected, latencyUs, startLagUs }) {
    for (const snapshot of [before, after, idle, collected]) {
        assert.equal(snapshot.version, spec.version);
        assert.equal(snapshot.repeat, spec.mode === 'repeat');
        assert.equal(snapshot.cpus, 6);
        for (const name of ['heap', 'rss', 'allocated', 'cpuMs'])
            assert(Number.isFinite(snapshot[name]) && snapshot[name] > 0);
    }
    assert.equal(before.handlers, width * 5);
    assert.equal(before.renders, width * (before.repeat ? 2 : 1));
    for (const snapshot of [after, idle, collected]) {
        assert.equal(snapshot.handlers - before.handlers, offered);
        assert.equal(snapshot.renders, after.renders);
    }
    const renders = after.renders - before.renders;
    const hits = offered - renders;
    const mixed = spec.scenario === 'mixed';
    const expected = offered / 2 - (mixed ? width / 2 : 0);
    if (!before.repeat) assert.equal(hits, expected);
    // Admission fingerprints can collide; report the observed rate instead of fitting a point estimate.
    else if (mixed) assert(hits > 0 && hits < expected);
    else assert(hits >= 0 && hits < offered / 100);
    assert.equal(startLagUs.length, hz * seconds);
    assert(startLagUs.every(n => Number.isSafeInteger(n) && n >= 0 && n < 1e6 / hz));
    assert.equal(latencyUs.length, offered);
    assert(latencyUs.every(n => Number.isSafeInteger(n) && n > 0 && n <= 1e6 / hz));
    const sorted = latencyUs.toSorted((a, b) => a - b);
    const percentile = p => sorted[Math.ceil(offered * p) - 1] / 1000;
    assert(after.allocated > before.allocated && after.cpuMs > before.cpuMs);
    return {
        hits, renders, hitRate: hits / offered, bytesPerRequest: (after.allocated - before.allocated) / offered,
        cpuUsPerRequest: (after.cpuMs - before.cpuMs) * 1000 / offered,
        p95Ms: percentile(.95), p99Ms: percentile(.99), maxStartLagMs: Math.max(...startLagUs) / 1000,
        idleRss: idle.rss, idleHeap: idle.heap, retainedHeap: collected.heap,
    };
}

function request(agent, url) {
    return new Promise((resolve, reject) => {
        get(url, { agent, signal: AbortSignal.timeout(10000) }, res => {
            let body = '';
            res.setEncoding('utf8');
            res.on('data', chunk => { body += chunk; });
            res.on('error', reject);
            res.on('end', () => {
                if (res.statusCode !== 200) reject(Error(`${url}: ${res.statusCode} ${body.slice(0, 100)}`));
                else resolve(body);
            });
        }).on('error', reject);
    });
}

let child;
for (const signal of ['SIGINT', 'SIGTERM']) process.once(signal, () => {
    child?.kill();
    process.exit(1);
});
async function trial(spec) {
    const agent = new Agent({ keepAlive: true, maxSockets: width });
    child = spawn('taskset', ['-c', config.appCpus, 'dotnet', `out/${spec.version}/AdmissionMatched.dll`, spec.mode],
        { stdio: ['ignore', 'pipe', 'inherit'] });
    const exited = new Promise(resolve => child.once('close', resolve));
    const timeout = setTimeout(() => child.kill('SIGKILL'), 30000);
    try {
        const base = await new Promise((resolve, reject) => {
            child.once('error', reject);
            child.once('exit', code => reject(Error(`Host exited: ${code}`)));
            createInterface({ input: child.stdout }).on('line', line => {
                if (line.startsWith('READY ')) resolve(line.slice(6));
                else console.error(line);
            });
        });
        clearTimeout(timeout);
        const stats = async collect => JSON.parse(await request(agent, `${base}/stats?collect=${collect}`));
        const payload = 'x'.repeat(4096);
        const lanes = Array.from({ length: width }, (_, i) => i);
        async function visit(path, due) {
            const html = await request(agent, base + path);
            const elapsed = performance.now() - due;
            assert(html.includes(`<article>${path}:${payload}</article>`), `Invalid SSR HTML: ${path}`);
            return Math.ceil(elapsed * 1000);
        }
        await stats(false);
        // Consecutive visits avoid warm-up fingerprint collisions and fill coalescing.
        for (const i of lanes)
            for (let pass = 0; pass < 4; pass++)
                await visit(`/page/w${i}`, performance.now());
        await Promise.all(lanes.map(i => visit(`/page/w${i}`, performance.now())));
        const before = await stats(true);
        const latencyUs = [];
        const startLagUs = [];
        const start = performance.now();
        async function until(due) {
            while (performance.now() < due) await sleep(Math.max(0, due - performance.now()));
        }
        for (let burst = 0; burst < hz * seconds; burst++) {
            const due = start + burst * 1000 / hz;
            await until(due);
            startLagUs.push(Math.ceil((performance.now() - due) * 1000));
            latencyUs.push(...await Promise.all(lanes.map(i => visit(pathFor(spec.scenario, burst, i), due))));
            assert(performance.now() <= due + 1000 / hz, `Missed burst ${burst}; rejecting trial`);
        }
        await until(start + seconds * 1000);
        const after = await stats(false);
        await sleep(idleSeconds * 1000);
        const idle = await stats(false);
        const collected = await stats(true);
        const raw = { before, after, idle, collected, latencyUs, startLagUs };
        return { spec, raw, result: metrics(spec, raw) };
    } finally {
        clearTimeout(timeout);
        agent.destroy();
        child.kill();
        await exited;
        child = null;
    }
}

let text = '';
try { text = readFileSync(checkpoint, 'utf8'); }
catch (error) { if (action !== 'run' || error.code !== 'ENOENT') throw error; }
assert(!text || text.endsWith('\n'), 'Truncated checkpoint; inspect final row');
const rows = text.split('\n').slice(0, -1).map(line => JSON.parse(line));
// Verify the published trace with its recorded runtime, even on a patched host. Resume still requires an exact match.
if (action === 'verify' && rows[0]?.spec.host === 'linux-x64-6plus2') {
    for (const spec of plan) {
        spec.host = 'linux-x64-6plus2';
        spec.node = 'v26.15.0';
    }
}
for (const [i, row] of rows.entries()) {
    assert.deepEqual(row.spec, plan[i]);
    assert.deepEqual(row.result, metrics(row.spec, row.raw));
}
if (action === 'run') {
    assert.match(readFileSync('/proc/self/status', 'utf8'), /^Cpus_allowed_list:\s*6-7$/m);
    for (const spec of plan.slice(rows.length)) {
        console.error(spec.scenario, spec.round, spec.version, spec.mode);
        const row = await trial(spec);
        appendFileSync(checkpoint, JSON.stringify(row) + '\n', { flush: true });
        rows.push(row);
    }
}
assert.equal(rows.length, plan.length, 'Incomplete checkpoint');
for (const { spec: { scenario, round, version, mode }, result } of rows)
    console.log(JSON.stringify({ scenario, round, version, mode, ...result }));
