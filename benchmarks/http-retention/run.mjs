import assert from 'node:assert/strict'
import { spawn, execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { once } from 'node:events'
import { appendFileSync, existsSync, readFileSync, rmSync } from 'node:fs'
import { get } from 'node:http'
import { createInterface } from 'node:readline'
import { setTimeout as sleep } from 'node:timers/promises'
import { brotliDecompressSync, gunzipSync } from 'node:zlib'

const smoke = process.argv[2] === '--smoke'
const file = smoke ? 'out/smoke.jsonl' : 'out/trials.jsonl'
const seconds = smoke ? 1 : 30
const idle = smoke ? 1 : 10
const versions = [['1.13.8', false], ['1.14.0', false], ['1.14.0', true]]
const hash = data => createHash('sha256').update(data).digest('hex')
const quantile = (a, q) => a.toSorted((x, y) => x - y)[Math.ceil(a.length * q) - 1]
const sizes = [256, 350, 512, 1024]
const catalog = Array.from({ length: 10000 }, (_, i) => `item-${i + 1}`).join(',')
const encodings = ['identity', 'gzip', 'br']
const log = existsSync(file) ? readFileSync(file, 'utf8') : ''
assert(!log || log.endsWith('\n'), 'truncated checkpoint')
const saved = log.split('\n').slice(0, -1).map(s => JSON.parse(s))
let cursor = 0

// Inspect live byte arrays after idle and collection, outside the measurement window.
function arrays(pid) {
  const dump = `out/heap-${pid}`
  try {
    execFileSync('dotnet-dump', ['collect', '-p', String(pid), '--type', 'Heap', '-o', dump])
    const report = execFileSync('dotnet-dump', ['analyze', dump, '-c',
      'dumpheap -live -stat -type System.Byte[]', '-c', 'exit'], { encoding: 'utf8' })
    const match = report.replaceAll(',', '').match(/^\s*\S+\s+(\d+)\s+(\d+)\s+System\.Byte\[\]\s*$/m)
    assert(match, report)
    return { arrays: +match[1], bytes: +match[2] }
  } finally {
    rmSync(dump, { force: true })
  }
}

async function trial(plan) {
  const { scenario, version, enabled, hz } = plan
  const child = spawn('taskset', ['-c', '0-5', 'dotnet', `out/${version}/Retention.dll`,
    scenario, enabled ? 'on' : 'off'], { stdio: ['ignore', 'pipe', 'inherit'] })
  const lines = createInterface({ input: child.stdout })
  try {
    let url
    for await (const line of lines) {
      if (line.startsWith('READY ')) { url = line.slice(6); break }
      console.error(line)
    }
    assert(url)
    const stats = async collect => {
      const response = await fetch(`${url}/stats?collect=${collect}`)
      assert.equal(response.status, 200)
      return response.json()
    }
    const count = { text: 4, integers: 32, output: 3 }[scenario]
    const width = { text: 4, integers: 8, output: 6 }[scenario]
    const refs = []
    async function visit(index) {
      const slot = index % count
      const id = scenario === 'output' ? 0 : slot
      const encoding = scenario === 'output' ? encodings[slot] : 'identity'
      const path = `/page/${id}`
      const begin = performance.now()
      const req = get(url + path, { headers: {
        'X-Inertia': 'true', 'X-Inertia-Version': '1', 'Accept-Encoding': encoding,
      }, signal: AbortSignal.timeout(10000) })
      const [res] = await once(req, 'response')
      assert.equal(res.statusCode, 200)
      assert.equal(res.headers['content-encoding'] ?? 'identity', encoding)
      const chunks = []
      for await (const chunk of res) chunks.push(chunk)
      const end = performance.now()
      const body = Buffer.concat(chunks)
      const decoded = encoding === 'br' ? brotliDecompressSync(body) :
        encoding === 'gzip' ? gunzipSync(body) : body
      const digest = hash(decoded)
      if (!refs[slot]) {
        const page = JSON.parse(decoded)
        assert.equal(page.component, 'Probe')
        assert.equal(page.url, path)
        assert.deepEqual(page.props.data, scenario === 'output' ? catalog :
          scenario === 'text' ? 'x'.repeat(sizes[id] * 1024) :
            Array.from({ length: 1000 }, (_, i) => id * 1000 + i))
        if (scenario === 'integers') assert.equal(page.preserveBigIntegers, true)
        refs[slot] = { digest, bytes: body.length, decoded: decoded.length }
      }
      assert.equal(digest, refs[slot].digest)
      assert.equal(body.length, refs[slot].bytes)
      return { end, duration: end - begin }
    }
    await stats(false)
    for (let i = 0; i < count; i++) await visit(i)
    const burst = i => Promise.all(Array.from({ length: width }, (_, j) => visit(i * width + j)))
    for (let i = 0; i < 12; i++) await burst(i)
    const before = await stats(true)
    assert.equal(before.serverGc, false)
    assert.equal(before.producers, scenario === 'integers' ? count : 0)
    if (scenario === 'output') assert.equal(before.handlers, enabled ? 3 : 1)
    const times = [], lag = []
    let missed = 0, drain = 0
    const driver = process.cpuUsage()
    const start = performance.now()
    for (let i = 0; i < seconds * hz; i++) {
      const due = start + i * 1000 / hz
      while (performance.now() < due) await sleep(due - performance.now())
      lag.push(performance.now() - due)
      const results = await burst(i)
      if (performance.now() > due + 1000 / hz) missed++
      for (const { end, duration } of results) {
        times.push(duration)
        if (end > start + 1000 * seconds) drain++
      }
    }
    await sleep(Math.max(0, start + seconds * 1000 - performance.now()))
    const usage = process.cpuUsage(driver)
    const after = await stats(false)
    assert.equal(after.handlers - before.handlers, scenario === 'output' ? 0 : times.length)
    assert.equal(after.producers, before.producers)
    await sleep(idle * 1000)
    const resting = await stats(false)
    const collected = await stats(true)
    return { plan, width, refs, before, after, resting, collected, live: arrays(child.pid),
      driverMs: (usage.user + usage.system) / 1000, missed, drain, timed: times.length - drain,
      maxLag: Math.max(...lag), p99Lag: quantile(lag, .99), latency: [.5, .95, .99].map(q => quantile(times, q)) }
  } finally {
    if (child.exitCode === null && child.signalCode === null) {
      const closed = once(child, 'close')
      child.kill()
      await closed
    }
  }
}

for (const scenario of ['text', 'integers', 'output']) {
  for (const hz of [5, 2, 1]) {
    const group = []
    for (let round = 1; round <= (smoke ? 1 : 3); round++) {
      for (const [version, enabled] of round === 2 ? versions.toReversed() : versions) {
        const plan = { scenario, hz, seconds, idle, round, version, enabled }
        let row = saved[cursor++]
        if (!row) {
          console.error(new Date().toISOString(), plan)
          row = await trial(plan)
          appendFileSync(file, JSON.stringify(row) + '\n')
        }
        assert.deepEqual(row.plan, plan)
        // Middleware order can change compression flush boundaries, not decoded bytes.
        if (group.length) assert.deepEqual(row.refs.map(r => r.digest), group[0].refs.map(r => r.digest))
        group.push(row)
      }
    }
    if (smoke || group.every(r => !r.missed && !r.drain)) break
    if (hz === 1) throw Error(`Unmatched group: ${scenario}`)
  }
}
assert(cursor >= saved.length)
