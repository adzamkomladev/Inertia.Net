import { spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { createInterface } from 'node:readline';
import { once } from 'node:events';
import { Agent, request } from 'node:http';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { resolve } from 'node:path';
import { hostname } from 'node:os';
import { readFileSync } from 'node:fs';

const resume = process.argv[2] === '--resume' && process.argv.length === 4;
if (!resume && process.argv.length !== 2) throw Error('Usage: node run.mjs [--resume FILE]');
const checkpoint = resume ? resolve(process.argv[3]) : null;
process.chdir(fileURLToPath(new URL('.', import.meta.url)));
const env = process.env;
function positive(value) {
    const n = Number(value);
    if (!Number.isSafeInteger(n) || n < 1) throw Error(`Expected positive integer: ${value}`);
    return n;
}
function select(value, allowed) {
    const items = value.split(',');
    for (const item of items) if (!allowed.includes(item)) throw Error(`Unknown selection: ${item}`);
    return items;
}
const stores = select(env.STORES ?? 'memory', ['memory', 'redis', 'cluster', 'local', 'postgres', 'outage']);
const scenarios = select(env.CASES ?? 'hot,unique,pairs,shift,partial,clear,expiry',
    ['hot', 'unique', 'pairs', 'shift', 'partial', 'clear', 'expiry', 'peers']);
const widths = select(env.WIDTHS ?? '1,16,64', ['1', '16', '64']).map(Number);
const seconds = positive(env.SECONDS_PER_TRIAL ?? 30);
const rounds = positive(env.ROUNDS ?? 3);
const idle = positive(env.IDLE_SECONDS ?? 5);
const versions = ['1.13.8', '1.14.0'];
const requestedHz = positive(env.BURSTS_PER_SECOND ?? 10);
const frequency = scenario => scenario === 'expiry' ? Math.min(2, requestedHz) : requestedHz;
let completed = 0;
if (checkpoint) {
    if (stores.length !== 1 || scenarios.length !== 1 || widths.length !== 1)
        throw Error('Resume requires exactly one store, scenario and width');
    const text = readFileSync(checkpoint, 'utf8');
    if (text && !text.endsWith('\n')) throw Error('Truncated checkpoint; inspect the last row');
    for (const line of text.split('\n').slice(0, -1)) {
        const row = JSON.parse(line);
        const round = Math.floor(completed / 2) + 1;
        const version = (round % 2 ? versions : versions.toReversed())[completed % 2];
        if (round > rounds || row.round !== round || row.version !== version ||
            row.host !== hostname() || row.appCpus !== env.APP_CPUS || row.store !== stores[0] ||
            row.scenario !== scenarios[0] || row.width !== widths[0] || row.hz !== frequency(scenarios[0]) ||
            row.seconds !== seconds || row.idle !== idle || row.offered !== seconds * row.hz * row.width ||
            row.diagnostic !== (seconds < 30 || rounds < 3) ||
            row.matched !== (row.missedBursts === 0 && row.timed === row.offered))
            throw Error(`Incompatible checkpoint row ${completed + 1}`);
        completed++;
    }
}
const children = new Set();
for (const signal of ['SIGINT', 'SIGTERM']) process.once(signal, () => {
    for (const child of children) child.kill();
    process.exit(1);
});
for (const store of stores) {
    const key = { redis: 'CACHE_REDIS', local: 'CACHE_REDIS', cluster: 'CACHE_CLUSTER', postgres: 'CACHE_PG' }[store];
    if (key && !env[key]) throw Error(`Set ${key} for ${store}`);
}

async function start(version, store, scope) {
    const args = ['dotnet', `out/${version}/CacheMatched.dll`, store, scope];
    if (env.APP_CPUS) args.unshift('taskset', '-c', env.APP_CPUS);
    const child = spawn(args[0], args.slice(1), { stdio: ['ignore', 'pipe', 'inherit'] });
    children.add(child);
    child.once('exit', () => children.delete(child));
    const timeout = setTimeout(() => child.kill('SIGKILL'), 30000);
    try {
        return await new Promise((resolve, reject) => {
            child.once('error', reject);
            child.once('exit', code => reject(Error(`Host exited: ${code}`)));
            createInterface({ input: child.stdout }).on('line', line => {
                if (line.startsWith('READY ')) resolve(line.slice(6));
                else console.error(line);
            });
        });
    } finally { clearTimeout(timeout); }
}

function send(agent, url, headers = {}, method = 'GET') {
    return new Promise((resolve, reject) => {
        const req = request(url, { agent, method, headers, signal: AbortSignal.timeout(15000) }, res => {
            let body = '';
            res.setEncoding('utf8');
            res.on('error', reject);
            res.on('data', chunk => { body += chunk; });
            res.on('end', () => {
                if (res.statusCode !== 200 || (headers['X-Inertia'] && res.headers['x-inertia'] !== 'true'))
                    reject(Error(`${url}: ${res.statusCode} ${body.slice(0, 100)}`));
                else resolve(body);
            });
        });
        req.on('error', reject);
        req.end();
    });
}

const delta = (after, before) => Object.fromEntries(Object.entries(after)
    .map(([k, v]) => [k, v - (before[k] ?? 0)]));
const pad = 'x'.repeat(2048);
async function trial(version, store, scenario, width, round) {
    const agent = new Agent({ keepAlive: true, maxSockets: width, maxFreeSockets: width });
    const scope = randomUUID();
    const hosts = [await start(version, store, scope)];
    if (scenario === 'peers') hosts.push(await start(version, store, scope));
    const stats = collect => Promise.all(hosts.map(async host =>
        JSON.parse(await send(agent, `${host}/stats?collect=${collect}`))));
    const commands = async () => JSON.parse(await send(agent, hosts[0] + '/commands'));
    const clear = () => send(agent, hosts[0] + '/clear', {}, 'POST');
    const expiry = scenario === 'expiry';
    const batch = scenario === 'partial';
    const hz = frequency(scenario);
    const period = 1000 / hz;
    const timings = [], lag = [], rssKiB = [];
    let bytes = 0, timed = 0, missed = 0;
    async function visit(i, tick, due, warm = false) {
        const id = warm ? -1 : scenario === 'unique' ? i : scenario === 'pairs' ? Math.floor(i / 2)
            : scenario === 'shift' ? (i % 5 === 4 ? i + 100 : Math.floor(tick / hz) % 8) : 0;
        const revision = warm ? 0 : expiry ? tick : scenario === 'clear' ? Math.floor(tick / hz) : 0;
        const names = batch ? ['a', i % 2 ? 'b' : 'c'] : ['a'];
        const headers = { 'X-Inertia': 'true' };
        if (batch) {
            headers['X-Inertia-Partial-Component'] = 'Cache';
            headers['X-Inertia-Partial-Data'] = names.join(',');
        }
        const path = `/page?id=${id}&revision=${revision}&batch=${batch}&expire=${expiry}`;
        const body = await send(agent, hosts[i % hosts.length] + path, headers);
        const end = performance.now();
        const page = JSON.parse(body);
        if (page.component !== 'Cache' || page.url !== path ||
            Object.keys(page.props).some(k => k !== 'errors' && !names.includes(k)) ||
            names.some(k => page.props[k] !== `${k}:${id}:${revision}:${pad}`))
            throw Error(`Invalidated or wrong variant: ${store} ${scenario} ${version} ${path}`);
        if (!warm) {
            bytes += Buffer.byteLength(body);
            if (end < stop) {
                ++timed;
                timings.push(end - due);
            }
        }
    }
    if (store === 'postgres') await clear();
    for (let tick = 0; tick < 10; tick++)
        await Promise.all(Array.from({ length: width }, (_, i) => visit(i + tick * width, tick, 0, true)));
    const warm = await stats(false);
    const loads = rows => rows.reduce((n, row) => n + row.producers, 0);
    if (store !== 'outage' && !expiry && loads(warm) >= width * 10)
        throw Error('No warm hits');
    const commandStart = await commands();
    const before = await stats(false);
    let lastDone;
    const startTime = performance.now(), stop = startTime + seconds * 1000;
    for (let tick = 0; tick < seconds * hz; tick++) {
        const due = startTime + tick * period;
        while (performance.now() < due) await sleep(due - performance.now());
        const delay = performance.now() - due;
        lag.push(delay);
        if (scenario === 'clear' && tick % hz === 0) await clear();
        if (expiry && tick && performance.now() - lastDone < 270)
            throw Error('Insufficient expiry gap; rerun with less contention');
        await Promise.all(Array.from({ length: width }, (_, i) => visit(tick * width + i, tick, due)));
        lastDone = performance.now();
        if (lastDone > due + period) ++missed;
        if (tick % hz === 0) rssKiB.push([...children].map(child =>
            Number(readFileSync(`/proc/${child.pid}/status`, 'utf8').match(/VmRSS:\s+(\d+)/)[1])));
    }
    if (performance.now() < stop) await sleep(stop - performance.now());
    const after = await stats(false);
    const calls = delta(await commands(), commandStart);
    const offered = seconds * hz * width;
    const producers = loads(after) - loads(before);
    const servers = after.map((row, i) => {
        const { heap, rss, peakRss, metrics, ...totals } = row;
        return { ...delta(totals, before[i]), metrics: delta(metrics, before[i].metrics),
            initialHeap: before[i].heap, initialRss: before[i].rss, heap, rss, peakRss };
    });
    const errorCount = servers.reduce((n, s) => n + Object.entries(s.metrics)
        .reduce((a, [k, v]) => a + (k.endsWith('/error') ? v : 0), 0), 0);
    if (servers.reduce((n, s) => n + s.handlers, 0) !== offered ||
        (store === 'outage' ? !errorCount : errorCount) ||
        (scenario === 'unique' && producers !== offered) ||
        (scenario === 'hot' && store !== 'outage' && producers !== 1))
        throw Error(`Unexpected cache work: ${JSON.stringify(servers)}`);
    await sleep(idle * 1000);
    const resting = await stats(false), retained = await stats(true);
    servers.forEach((s, i) => Object.assign(s, { idleHeap: resting[i].heap, idleRss: resting[i].rss,
        collectedHeap: retained[i].heap, collectedRss: retained[i].rss }));
    agent.destroy();
    timings.sort((a, b) => a - b);
    lag.sort((a, b) => a - b);
    const pct = p => timings[Math.ceil(timed * p) - 1] ?? null;
    return { host: hostname(), appCpus: env.APP_CPUS, version, store, scenario, width, round, seconds, idle,
        diagnostic: seconds < 30 || rounds < 3, hz, offered, timed, missedBursts: missed,
        matched: !missed && timed === offered, maxLagMs: lag.at(-1), rps: timed / seconds,
        p50Ms: pct(.5), p95Ms: pct(.95), p99Ms: pct(.99), producers, bytes, calls, servers, rssKiB,
        allocatedPerRequest: servers.reduce((n, s) => n + s.allocated, 0) / offered };
}

for (const store of stores) for (const scenario of scenarios) for (const width of widths) {
    if (store === 'outage' && ['clear', 'expiry', 'peers'].includes(scenario)) continue;
    if (store === 'memory' && scenario === 'peers') continue;
    for (let round = 1; round <= rounds; round++) {
        for (const version of round % 2 ? versions : versions.toReversed()) {
            if (completed > 0) {
                completed--;
                continue;
            }
            try {
                console.error({ store, scenario, width, round, version });
                console.log(JSON.stringify(await trial(version, store, scenario, width, round)));
            } finally {
                await Promise.all([...children].map(async child => {
                    if (!child.pid) return;
                    const exited = once(child, 'exit');
                    child.kill();
                    const timer = setTimeout(() => child.kill('SIGKILL'), 5000);
                    await exited;
                    clearTimeout(timer);
                }));
            }
        }
    }
}
