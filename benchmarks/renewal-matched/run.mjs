import assert from 'node:assert/strict'
import { execFileSync, spawn } from 'node:child_process'
import { createHash } from 'node:crypto'
import { once } from 'node:events'
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs'
import http from 'node:http'
import os from 'node:os'
import { createInterface } from 'node:readline'
import { setTimeout as sleep } from 'node:timers/promises'

const [action, profile, dir] = process.argv.slice(2)
assert(['run', 'verify'].includes(action) && ['smoke', 'full'].includes(profile) && dir,
  'node run.mjs run|verify smoke|full OUTPUT')
const smoke = profile === 'smoke'
const targets = 512, rate = smoke ? 600 : 100, seconds = smoke ? 3 : 30
const due = smoke ? 2 : 20, idle = smoke ? 0.4 : 5
const modes = ['old', 'off', 'on']
const order = smoke ? modes : [...modes, ...modes.toReversed(), ...modes]
const version = mode => mode === 'old' ? '1.13.8' : '1.14.0'
const bin = mode => `out/${version(mode)}/bin/Renewal/release`
const hash = path => createHash('sha256').update(readFileSync(path)).digest('hex')
const source = Object.fromEntries(['run.mjs', 'Renewal.csproj', 'Program.cs', 'embedded.js', 'app.html']
  .map(file => [file, hash(file)]))
const read = file => JSON.parse(readFileSync(file))
function save(file, value) {
  writeFileSync(file + '.tmp', JSON.stringify(value) + '\n')
  renameSync(file + '.tmp', file)
}
const now = () => Number(process.hrtime.bigint()) / 1e6
const affinity = pid => readFileSync(`/proc/${pid}/status`, 'utf8').match(/Cpus_allowed_list:\s*(\S+)/)[1]
const rss = pid => Number(readFileSync(`/proc/${pid}/status`, 'utf8').match(/VmRSS:\s*(\d+)/)[1])
const ticks = pid => {
  const stat = readFileSync(`/proc/${pid}/stat`, 'utf8').split(' ')
  return Number(stat[13]) + Number(stat[14])
}
const pct = values => {
  if (!values.length) return { count: 0 }
  const sorted = values.toSorted((a, b) => a - b)
  const pick = p => sorted[Math.ceil(p * sorted.length) - 1]
  return { count: values.length, p50: pick(.5), p95: pick(.95), p99: pick(.99), max: pick(1) }
}

async function trial(mode, round, hz) {
  const host = spawn('taskset', ['-c', '0-5', 'dotnet', `${bin(mode)}/Renewal.dll`,
    mode, String(targets), String(due)], { stdio: ['ignore', 'pipe', 'inherit'] })
  const exit = once(host, 'exit')
  const agent = new http.Agent({ keepAlive: true, maxSockets: 128 })
  const result = { mode, round, pid: host.pid, driver: affinity('self') }
  try {
    const lines = createInterface({ input: host.stdout })
    const url = await new Promise((resolve, reject) => {
      const timeout = setTimeout(() => reject(Error('startup timeout')), 15000)
      lines.on('line', line => {
        if (line.startsWith('http://127.0.0.1:')) {
          clearTimeout(timeout)
          resolve(line)
        } else console.error(line)
      })
    })
    result.server = affinity(host.pid)
    assert.equal(result.server, '0-5')
    function get(path) {
      return new Promise((resolve, reject) => {
        const request = http.get(url + path, { agent }, res => {
          let text = ''
          res.setEncoding('utf8')
          res.on('data', chunk => { text += chunk })
          res.on('error', reject)
          res.on('end', () => res.statusCode === 200 ? resolve(text) : reject(Error(`HTTP ${res.statusCode}`)))
        })
        request.setTimeout(5000, () => request.destroy(Error('timeout')))
        request.on('error', reject)
      })
    }
    async function catalog(path) {
      const body = await get(path)
      if (!body.includes(`<main data-catalog="${path}"><table>`) ||
          !body.includes('Item 255</td><td>314.88</td></tr></table></main>')) throw Error('bad SSR')
    }
    const status = async () => JSON.parse(await get('/status'))
    const deadline = now() + 30000
    while ((await status()).sample.render.ok !== targets) {
      assert(now() < deadline, 'initial renders timed out')
      await sleep(50)
    }
    // Prove all startup writes survived, including on the version without diagnostics.
    for (let i = 0; i < targets; i += 8)
      await Promise.all(Array.from({ length: 8 }, (_, j) => catalog(`/target/${i + j}`)))
    for (let i = 0; i < 32; i++)
      await Promise.all(Array.from({ length: 8 }, (_, j) => catalog(`/visit/${i * 8 + j}`)))
    result.setup = await status()
    checkSetup(result)
    const samples = [], pending = new Set()
    const startRss = rss(host.pid)
    let peak = startRss
    const cpu = ticks(host.pid), driver = process.cpuUsage()
    const start = Number(await get('/arm')) / 1e6
    assert(Math.abs(now() - start) < 100, 'Linux monotonic clock mismatch or slow arm')
    result.start = start
    const timer = setInterval(() => { if (host.exitCode === null) peak = Math.max(peak, rss(host.pid)) }, 100)
    try {
      for (let i = 0; i < seconds * rate; i++) {
        const planned = start + i * 1000 / rate
        while (now() < planned) await sleep(Math.max(1, planned - now()))
        const sent = now()
        const row = { lag: sent - planned }
        samples.push(row)
        if (pending.size >= 128 || sent >= start + seconds * 1000) {
          row.error = 'driver-drop'
          continue
        }
        const request = catalog(`/visit/${i}`).then(() => { row.ms = now() - sent },
          e => { row.error = e.message }).finally(() => pending.delete(request))
        pending.add(request)
      }
      await Promise.all(pending)
      while (now() < start + seconds * 1000) await sleep(1)
    } finally { clearInterval(timer) }
    const elapsed = now() - start
    const usage = process.cpuUsage(driver)
    Object.assign(result, { samples, elapsed, startRss, peak,
      appCpu: (ticks(host.pid) - cpu) / hz, driverCpu: (usage.user + usage.system) / 1e6 })
    await sleep(idle * 1000)
    result.idleRss = rss(host.pid)
    result.end = await status()
  } finally {
    agent.destroy()
    const stop = now()
    host.kill('SIGTERM')
    const timeout = setTimeout(() => host.kill('SIGKILL'), 10000)
    try { result.exit = await exit } finally { clearTimeout(timeout) }
    result.shutdownMs = now() - stop
  }
  return result
}

function checkSetup({ setup, mode }) {
  assert.deepEqual(setup.sample.render, { ok: targets + 256, cache: targets })
  assert.equal(setup.aligned, mode === 'on' ? targets : 0)
  if (mode !== 'old') {
    assert.equal(setup.confirmed, targets)
    assert.deepEqual(setup.sample.events, { attempt: targets, stored: targets })
  }
}

function summarize(r) {
  const { samples, end: { sample }, start } = r
  const { events, render, storedAt, lagMs, queueMs } = sample
  const good = samples.filter(s => !s.error)
  const dropped = samples.filter(s => s.error === 'driver-drop').length
  const burst = samples.slice(due * rate, (due + 1) * rate).filter(s => !s.error)
  const stores = storedAt.map(t => t / 1e6 - start - due * 1000)
  const overlap = samples.filter((s, i) => {
    const sent = i * 1000 / rate + s.lag - due * 1000
    return !s.error && sent >= 0 && sent < stores.at(-1)
  })
  return { round: r.round, mode: r.mode, good: good.length, dropped,
    errors: samples.length - dropped - good.length, render, events,
    renewalDrops: events.dropped ?? 0, renewed: events.stored ?? 0,
    unsuccessfulAttempts: (events.attempt ?? 0) - (events.stored ?? 0),
    latencyMs: pct(good.map(s => s.ms)), scheduledMs: pct(good.map(s => s.ms + s.lag)),
    dueSecondMs: pct(burst.map(s => s.ms)), overlapMs: pct(overlap.map(s => s.ms)),
    driverLagMs: pct(samples.map(s => s.lag)),
    queueMs: pct(queueMs), schedulerLagMs: pct(lagMs), storeAfterDueMs: pct(stores),
    appCpuSeconds: r.appCpu, driverCpuSeconds: r.driverCpu,
    rssKiB: [r.startRss, r.peak, r.idleRss], shutdownMs: r.shutdownMs }
}

function check(r, s) {
  checkSetup(r)
  assert.equal(r.server, '0-5')
  assert.equal(r.driver, '6-7')
  assert.deepEqual(r.exit, [0, null])
  assert.equal(r.samples.length, seconds * rate)
  assert.equal(s.good, seconds * rate)
  assert(r.samples.every(x => Number.isFinite(x.ms) && x.ms > 0 && x.lag >= 0))
  assert(r.elapsed >= seconds * 1000 && r.elapsed < seconds * 1000 + 500)
  assert(s.driverLagMs.p99 < (smoke ? 50 : 10) && s.driverLagMs.max < 100, 'driver fell behind')
  assert(s.rssKiB.every(x => x > 0) && r.appCpu > 0 && r.driverCpu > 0)
  const renew = r.mode === 'on' ? targets : 0
  assert.deepEqual(s.render, { ok: s.good + renew })
  assert.deepEqual(s.events, renew ? { attempt: renew, stored: renew } : {})
  assert.equal(r.end.advanced, renew)
  assert.equal(s.schedulerLagMs.count, renew)
  assert.equal(s.storeAfterDueMs.count, renew)
  if (renew) {
    assert(s.overlapMs.count > 0)
    assert.equal(r.end.confirmed, targets)
    assert(s.storeAfterDueMs.max < (seconds - due) * 1000)
    assert(r.end.sample.storedAt.every(t => t / 1e6 >= r.start + due * 1000))
  }
}

const manifest = `${dir}/manifest.json`
if (action === 'run') {
  assert.equal(affinity('self'), '6-7')
  mkdirSync(dir, { recursive: true })
  const binaries = {}
  for (const mode of ['old', 'on']) {
    const deps = read(`${bin(mode)}/Renewal.deps.json`).libraries
    for (const name of ['Inertia.Net', 'Inertia.Net.Ssr.V8'])
      assert(deps[`${name}/${version(mode)}`])
    binaries[version(mode)] = hash(`${bin(mode)}/Renewal.dll`)
  }
  const env = { profile, source, binaries, targets, seconds, rate, due, idle, order,
    node: process.version, kernel: os.release(), host: os.hostname(), model: os.cpus()[0].model,
    runtimes: execFileSync('dotnet', ['--list-runtimes'], { encoding: 'utf8' }),
    hz: Number(execFileSync('getconf', ['CLK_TCK'])) }
  if (existsSync(manifest)) assert.deepEqual(read(manifest), env)
  else save(manifest, env)
}
const env = read(manifest)
assert.deepEqual(env.source, source)
assert.equal(env.profile, profile)
assert.equal(env.rate, rate)
assert.deepEqual(env.order, order)
const rows = []
for (const [index, mode] of order.entries()) {
  const round = 1 + Math.floor(index / 3)
  const path = `${dir}/${round}-${mode}.json`
  if (action === 'run' && !existsSync(path)) save(path, await trial(mode, round, env.hz))
  const r = read(path)
  assert.equal(r.mode, mode)
  assert.equal(r.round, round)
  const s = summarize(r)
  console.log(JSON.stringify(s))
  check(r, s)
  rows.push(s)
}
if (action === 'run') save(`${dir}/summary.json`, rows)
else assert.deepEqual(read(`${dir}/summary.json`), rows)
