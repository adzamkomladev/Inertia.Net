// One host, one adaptive pool. Only HTTP demand changes between windows.
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import http from 'node:http'
import { setTimeout as delay } from 'node:timers/promises'

const [base, pid, hz, pageSize, engine, round] = process.argv.slice(2)
assert.equal(process.version, 'v26.15.0')
const burstWidth = engine === 'v8' ? 32 : 16
const agent = new http.Agent({ keepAlive: true, maxSockets: burstWidth })
const now = () => performance.now()
const origin = now()
const log = data => console.log(JSON.stringify({ engine, round: Number(round), pid: Number(pid),
  utc: new Date().toISOString(), ms: now() - origin, ...data }))

function get(path) {
  return new Promise((resolve, reject) => {
    const request = http.get(base + path, { agent }, response => {
      const chunks = []
      response.on('data', chunk => chunks.push(chunk))
      response.on('error', reject)
      response.on('end', () => {
        assert.equal(response.statusCode, 200)
        resolve(Buffer.concat(chunks))
      })
    })
    request.on('error', reject)
    request.setTimeout(10000, () => request.destroy(new Error('request timeout')))
  })
}

const reference = await get('/todos')
assert(reference.includes('data-server-rendered'))
assert.equal(reference.toString().split('<tr').length, 27)
let verified = 1
async function load(width, running) {
  await Promise.all(Array.from({ length: width }, async () => {
    while (running()) {
      assert((await get('/todos')).equals(reference))
      verified++
    }
  }))
}

async function snapshot() {
  const from = now() - origin
  const { ssrOutcomes: counts } = JSON.parse(await get('/__metrics'))
  assert.equal(counts['rendered/ok'], verified)
  for (const key of Object.keys(counts)) {
    assert(key.startsWith('queue/') || ['rendered/ok', 'worker/grow', 'worker/constrained'].includes(key)
      || (engine === 'quickjs' && key === 'worker/replacement'), key)
  }
  return { from, to: now() - origin, verified, workers: 1 + (counts['worker/grow'] ?? 0),
    constrained: counts['worker/constrained'] ?? 0, replacements: counts['worker/replacement'] ?? 0 }
}

function sample() {
  const stat = readFileSync(`/proc/${pid}/stat`, 'utf8')
  const fields = stat.slice(stat.lastIndexOf(')') + 2).split(' ')
  return { ms: now() - origin, ticks: Number(fields[11]) + Number(fields[12]),
    mib: Number(fields[21]) * pageSize / 1048576 }
}

async function measure(before) {
  const { workers } = before
  // Keep the connections busy across the warmup/timing boundary.
  let running = true
  const traffic = load(workers, () => running)
  await delay(1000)
  const start = sample()
  const warm = verified
  let peak = start.mib
  const timer = setInterval(() => { peak = Math.max(peak, sample().mib) }, 50)
  await delay(5000)
  running = false
  clearInterval(timer)
  const end = sample()
  const completed = verified - warm
  await traffic
  const after = await snapshot()
  assert.equal(after.workers, workers)
  const seconds = (end.ms - start.ms) / 1000
  log({ type: 'window', workers, before, start, end, after, warm: warm - before.verified,
    completed, drain: verified - warm - completed, seconds, rps: completed / seconds,
    cores: (end.ticks - start.ticks) / hz / seconds, peakMiB: Math.max(peak, end.mib) })
  return after
}

let state = await snapshot()
assert.equal(state.workers, 1)
log({ type: 'initial', hz: Number(hz), burstWidth, state })
for (const target of [1, 2, 4, 6, 8, 10]) {
  while (state.workers < target) {
    const deadline = now() + 30000
    let previous = state
    let bursts = 0
    // Queue requests in waves with breathing room between them. The real
    // queue sampler, cooldown and CPU/memory headroom checks decide growth.
    while (true) {
      assert(now() < deadline, `No growth beyond ${state.workers}: ${JSON.stringify(previous)}`)
      const until = now() + 55
      await load(burstWidth, () => now() < until)
      bursts++
      const next = await snapshot()
      if (next.workers !== state.workers) {
        assert.equal(next.workers, state.workers + 1)
        log({ type: 'growth', previous, next, bursts })
        state = next
        break
      }
      previous = next
      await delay(35)
    }
  }
  state = await measure(state)
}
agent.destroy()
