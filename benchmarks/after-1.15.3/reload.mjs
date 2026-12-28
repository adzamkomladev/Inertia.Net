import { mock } from 'node:test'
import assert from 'node:assert/strict'
import { pathToFileURL } from 'node:url'

const client = pathToFileURL(process.cwd() + '/packages/client/')
const { router } = await import(new URL('node_modules/@inertiajs/core/dist/index.js', client))
const { liveReload } = await import(new URL('src/inertia-live-reload.ts', client))
mock.timers.enable({ apis: ['Date', 'setTimeout'], now: 0 })
let hits = [], start = 0
mock.method(router, 'reload', () => hits.push(Date.now() - start))
mock.method(router, 'on', () => () => {})
console.log('events,spread_ms,variable_deadline,calls,peak_per_50ms,p50_ms,p95_ms,max_ms')
for (const events of [1, 20]) {
  for (const [spread, vary] of [[0, false], [500, false], [1000, false], [500, true]]) {
    const handlers = [], stops = []
    let state = 42
    const random = () => (state = (Math.imul(state, 1664525) + 1013904223) >>> 0) / 4294967296
    hits = []
    for (let i = 0; i < 1000; i++) {
      const live = { transport: { subscribeToChannel(_, cb) { handlers.push(cb); return () => {} } } }
      const offset = Math.floor(random() * spread)
      const opts = { only: ['posts'], reset: ['posts'], maxWait: vary ? 1500 + offset : 2000, debounce: 250 + offset }
      stops.push(liveReload(live, { name: 'created', channel: { type: 'public', name: 'feed' } }, opts))
    }
    start = Date.now()
    for (let t = 0; t <= 3500; t++) {
      if (t % 100 === 0 && t / 100 < events) handlers.forEach(handle => handle({ __inertia: { event: 'created' } }))
      mock.timers.tick(1)
    }
    assert(hits.length >= 1000)
    const bins = Object.values(Object.groupBy(hits, t => Math.floor(t / 50))).map(x => x.length)
    const percentile = p => hits[Math.ceil(hits.length * p) - 1]
    console.log([events, spread, vary, hits.length, Math.max(...bins), percentile(.50), percentile(.95), hits.at(-1)].join(','))
    stops.forEach(stop => stop())
  }
}
mock.timers.reset()
mock.restoreAll()
