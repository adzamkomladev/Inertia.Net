// Open-loop arrivals. A slow response never moves a later arrival forward.
import http from 'node:http'
import { performance } from 'node:perf_hooks'
import { setTimeout as delay } from 'node:timers/promises'

const [url, rateArg, secondsArg] = process.argv.slice(2)
const rate = Number(rateArg)
const seconds = Number(secondsArg)
const expected = Buffer.from(await (await fetch(url)).arrayBuffer())
if (!expected.includes('data-server-rendered') || expected.toString().split('<tr').length !== 27)
  throw new Error('Expected rendered 25-row page')
const agent = new http.Agent({ keepAlive: true, maxSockets: 32 })
const latency = []
const lag = []
let pending = 0, dropped = 0, completed = 0, errors = 0
const start = performance.now() + 10
const end = start + seconds * 1000
const cpu = process.cpuUsage()
for (let i = 0; i < rate * seconds; i++) {
  const due = start + i * 1000 / rate
  while (performance.now() < due) await delay(Math.max(0, due - performance.now()))
  const now = performance.now()
  lag.push(now - due)
  if (pending >= 32 || now >= end) {
    dropped++
    continue
  }
  pending++
  const request = http.get(url, { agent }, response => {
    const chunks = []
    response.on('data', chunk => chunks.push(chunk))
    response.on('error', error => { throw error })
    response.on('end', () => {
      const finish = performance.now()
      pending--
      if (response.statusCode !== 200 || !Buffer.concat(chunks).equals(expected)) {
        errors++
        return
      }
      if (finish < end) completed++
      latency.push(finish - due)
    })
  })
  request.setTimeout(10000, () => request.destroy(new Error('request timeout')))
}
while (pending || performance.now() < end) await delay(1)
const usage = process.cpuUsage(cpu)
agent.destroy()
latency.sort((a, b) => a - b)
lag.sort((a, b) => a - b)
const pct = (values, p) => values[Math.ceil(values.length * p / 100) - 1]
console.log(JSON.stringify({
  offered: rate * seconds, dropped, completed, drain: latency.length - completed, errors,
  rps: completed / seconds, p50_ms: pct(latency, 50), p95_ms: pct(latency, 95),
  p99_ms: pct(latency, 99), lag_p99_ms: pct(lag, 99),
  driver_cores: (usage.user + usage.system) / 1e6 / seconds,
}))
