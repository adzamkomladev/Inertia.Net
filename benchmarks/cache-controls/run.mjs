import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { appendFileSync, existsSync, readFileSync } from 'node:fs';
import { Agent, get } from 'node:http';
import { createServer } from 'node:net';
import { hostname } from 'node:os';
import { createInterface } from 'node:readline';
import { setTimeout as sleep } from 'node:timers/promises';

const [, , action, file, flag] = process.argv;
assert(['run', 'verify'].includes(action) && file && (!flag || flag === '--smoke'),
    'Usage: node run.mjs run|verify FILE [--smoke]');
const smoke = flag === '--smoke';
const seconds = smoke ? 1 : 30;
const period = 500;
const bursts = seconds * 1000 / period;
const arms = [['1.13.8', 'default'], ['1.14.0', 'default'], ['1.14.0', 'on']];
const plan = [];
for (const scenario of ['serial', 'hot', 'unique', 'recovery']) {
    const width = scenario === 'serial' ? 1 : 16;
    for (let round = 1; round <= (smoke ? 1 : 3); round++) {
        for (const [version, mode] of round % 2 ? arms : arms.toReversed()) {
            plan.push({ scenario, width, round, version, mode, seconds, period, smoke,
                offered: bursts * width, appCpus: '0-5', driverCpus: '6-7' });
        }
    }
}

const children = new Set();
for (const signal of ['SIGINT', 'SIGTERM']) process.once(signal, () => {
    for (const child of children) child.kill();
    process.exit(1);
});

async function start(args, marker) {
    const child = spawn('taskset', ['-c', '0-5', ...args], { stdio: ['ignore', 'pipe', 'inherit'] });
    children.add(child);
    child.once('exit', () => children.delete(child));
    const timer = setTimeout(() => child.kill('SIGKILL'), 30000);
    try {
        return await new Promise((resolve, reject) => {
            child.once('error', reject);
            child.once('exit', code => reject(Error(`${args[0]} exited: ${code}`)));
            createInterface({ input: child.stdout }).on('line', line => {
                if (line.includes(marker)) resolve({ pid: child.pid, url: line.split(marker)[1] });
                else if (args[0] === 'dotnet' || line.includes('Warning')) console.error(line);
            });
        });
    } finally { clearTimeout(timer); }
}

async function redisServer() {
    const socket = createServer().listen(0, '127.0.0.1');
    await once(socket, 'listening');
    const port = socket.address().port;
    socket.close();
    await once(socket, 'close');
    const { pid } = await start(['redis-server', '--bind', '127.0.0.1', '--port', String(port),
        '--save', '', '--appendonly', 'no', '--dbfilename', `empty-${port}.rdb`], 'Ready to accept connections');
    return { pid, port };
}

function send(agent, url, page = false) {
    return new Promise((resolve, reject) => {
        get(url, { agent, headers: page ? { 'X-Inertia': 'true' } : {}, signal: AbortSignal.timeout(10000) }, res => {
            let body = '';
            res.setEncoding('utf8');
            res.on('error', reject);
            res.on('data', chunk => { body += chunk; });
            res.on('end', () => resolve({ body, status: res.statusCode, inertia: res.headers['x-inertia'] }));
        }).on('error', reject);
    });
}

function distribution(values) {
    if (!values.length) return null;
    values.sort((a, b) => a - b);
    const p = n => values[Math.ceil(values.length * n / 100) - 1];
    return { n: values.length, min: values[0], p50: p(50), p95: p(95), p99: p(99), max: values.at(-1) };
}

const delta = (a, b) => Object.fromEntries(Object.keys(b).map(k => [k, b[k] - (a[k] ?? 0)]));
const payload = 'x'.repeat(2048);
async function trial(spec, agent) {
    const { scenario, width, version, mode } = spec;
    const recovery = scenario === 'recovery';
    const redis = recovery ? null : await redisServer();
    const { url } = await start(['dotnet', `out/${version}/Controls.dll`, scenario, mode, String(redis?.port)], 'READY ');
    async function stats() {
        const response = await send(agent, url + '/stats');
        assert.equal(response.status, 200);
        const data = JSON.parse(response.body);
        if (redis) assert.equal(Number(data.info.process_id), redis.pid);
        return data;
    }
    const ok = [], errors = [], lag = [];
    let bytes = 0, timed = 0, missed = 0;
    async function visit(tick, i, due) {
        const id = recovery ? tick : scenario === 'unique' ? tick * width + i : 0;
        const path = `/page?id=${id}`;
        const { body, status, inertia } = await send(agent, url + path, true);
        const end = performance.now();
        if (status === 503 && recovery) assert.equal(body, 'leader');
        else {
            assert.equal(status, 200, body.slice(0, 100));
            assert.equal(inertia, 'true');
            const page = JSON.parse(body);
            assert.equal(page.component, 'Cache');
            assert.equal(page.url, path);
            assert.equal(page.props.a, `a:${id}:${payload}`);
        }
        if (tick >= 0) {
            (status === 503 ? errors : ok).push(end - due);
            bytes += Buffer.byteLength(body);
            if (end < stop) timed++;
        }
        return Number(status === 503);
    }
    async function burst(tick, due) {
        const failures = await Promise.all(Array.from({ length: width }, (_, i) => visit(tick, i, due)));
        assert.equal(failures.reduce((a, b) => a + b), Number(recovery));
    }
    for (let i = -4; i < 0; i++) await burst(i);
    await stats();
    const a = await stats();
    const epoch = performance.now();
    const stop = epoch + seconds * 1000;
    for (let tick = 0; tick < bursts; tick++) {
        const due = epoch + tick * period;
        while (performance.now() < due) await sleep(due - performance.now());
        lag.push(performance.now() - due);
        await burst(tick, due);
        if (performance.now() >= due + period) missed++;
    }
    while (performance.now() < stop) await sleep(stop - performance.now());
    const b = await stats();
    const cpu = info => 1000 * (+info.used_cpu_sys + +info.used_cpu_user);
    const commands = info => Object.fromEntries(Object.entries(info).filter(([k]) => k.startsWith('cmdstat_')));
    return {
        spec, host: hostname(), node: process.version, ended: new Date().toISOString(),
        timed, missed, bytes, success: ok.length, errors: errors.length,
        successMs: distribution(ok), errorMs: distribution(errors), lagMs: distribution(lag),
        handlers: b.handlers - a.handlers, producers: b.producers - a.producers,
        metrics: delta(a.metrics, b.metrics), waves: b.waves,
        firstRetryMs: distribution(b.waves.map(w => Math.min(...w.gaps))),
        cpuMs: b.cpuMs - a.cpuMs, allocated: b.allocated - a.allocated,
        heap: b.heap, rss: b.rss, peakRss: b.peakRss,
        redis: redis && { version: b.info.redis_version, commands: delta(commands(a.info), commands(b.info)),
            cpuMs: cpu(b.info) - cpu(a.info), used: +b.info.used_memory, rss: +b.info.used_memory_rss,
            peak: +b.info.used_memory_peak }
    };
}

const text = existsSync(file) ? readFileSync(file, 'utf8') : '';
assert(!text || text.endsWith('\n'), 'Truncated checkpoint');
const rows = text.split('\n').slice(0, -1).map(line => JSON.parse(line));
function verify(row, index) {
    assert.deepEqual(row.spec, plan[index]);
    const { scenario, mode, offered, width } = row.spec;
    const recovery = scenario === 'recovery';
    assert.equal(row.host, rows[0].host);
    assert.equal(row.node, rows[0].node);
    assert.equal(row.bytes, rows[index - index % 3].bytes);
    assert.equal(row.timed, offered);
    assert.equal(row.missed, 0);
    assert.equal(row.handlers, offered);
    assert.equal(row.errors, recovery ? bursts : 0);
    assert.equal(row.success, offered - row.errors);
    for (const [summary, n] of [[row.successMs, row.success], [row.errorMs, row.errors], [row.lagMs, bursts]]) {
        if (!n) {
            assert.equal(summary, null);
            continue;
        }
        assert.equal(summary.n, n);
        let last = 0;
        for (const key of ['min', 'p50', 'p95', 'p99', 'max']) {
            assert(Number.isFinite(summary[key]) && summary[key] >= last && summary[key] < period);
            last = summary[key];
        }
    }
    for (const n of [row.cpuMs, row.allocated, row.heap, row.rss, row.peakRss, row.bytes])
        assert(Number.isFinite(n) && n >= 0);
    if (recovery) {
        assert.equal(row.redis, null);
        assert.equal(row.waves.length, bursts);
        row.waves.forEach(({ id, attempts, gaps }, i) => {
            assert.equal(id, i);
            assert(attempts >= 2 && attempts <= width);
            assert.equal(gaps.length, attempts - 1);
            assert(gaps.every(ms => Number.isFinite(ms) && ms >= 0));
            if (mode === 'on') {
                assert.equal(attempts, 2);
                assert(gaps[0] >= 4, 'Missing 5–25 ms backoff (1 ms timer tolerance)');
            }
        });
        assert.equal(row.producers, row.waves.reduce((n, w) => n + w.attempts, 0));
        if (row.spec.version === '1.14.0')
            assert.equal(row.metrics['inertia.cache.producer.retries'], row.producers - bursts);
        assert.deepEqual(row.firstRetryMs, distribution(row.waves.map(w => Math.min(...w.gaps))));
        } else {
        assert.equal(row.redis.version, rows[0].redis.version);
        const unique = scenario === 'unique';
        assert.equal(row.producers, unique ? offered : 0);
        const commands = row.redis.commands;
        assert.equal(commands.cmdstat_set ?? 0, row.producers);
        assert(commands.cmdstat_get >= bursts);
        if (!unique && (mode === 'default' || width === 1)) assert.equal(commands.cmdstat_get, offered);
        for (const n of [row.redis.cpuMs, row.redis.used, row.redis.rss, row.redis.peak])
            assert(Number.isFinite(n) && n >= 0);
    }
}
rows.forEach(verify);
if (action === 'run') {
    assert.match(readFileSync('/proc/self/status', 'utf8'), /Cpus_allowed_list:\s+6-7\n/);
    for (const version of new Set(arms.map(([version]) => version))) {
        const deps = JSON.parse(readFileSync(`out/${version}/Controls.deps.json`, 'utf8'));
        for (const name of ['Inertia.Net', 'Inertia.Net.Redis']) assert(deps.libraries[`${name}/${version}`]);
    }
    for (const spec of plan.slice(rows.length)) {
        console.error(`${spec.scenario} ${spec.round} ${spec.version} ${spec.mode}`);
        const agent = new Agent({ keepAlive: true, maxSockets: spec.width, maxFreeSockets: spec.width });
        try {
            const row = await trial(spec, agent);
            rows.push(row);
            try { verify(row, rows.length - 1); }
            catch (e) {
                appendFileSync(file + '.rejected.jsonl', JSON.stringify(row) + '\n');
                throw e;
            }
            appendFileSync(file, JSON.stringify(row) + '\n', { flush: true });
        } finally {
            agent.destroy();
            await Promise.all([...children].map(async child => {
                child.kill();
                await once(child, 'exit');
            }));
        }
    }
}
assert.equal(rows.length, plan.length);
console.log(`Verified ${rows.length} ${smoke ? 'diagnostic' : 'matched'} trials`);
