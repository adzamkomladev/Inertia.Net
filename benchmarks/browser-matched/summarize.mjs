// Give every fresh process equal weight, even when it completed more pairs.
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { createInterface } from 'node:readline'
import { clients, versions } from './fixtures.mjs'

const dimensions = {
  client: Object.keys(clients), version: versions, rendering: ['spa', 'ssr'],
  hints: ['entry', 'page', 'static'], network: ['constrained', 'unconstrained'],
}
const groups = new Map()
const smoke = process.argv[2] === '--smoke'
const args = process.argv.slice(smoke ? 3 : 2)
assert(args.length <= 1, 'Usage: node summarize.mjs [--smoke] [inventory.json] < visits.jsonl')
const inventory = args.length ? JSON.parse(readFileSync(args[0])) : null
const metrics = ['fcp', 'mounted', 'navigation']
const windows = []
for (const round of smoke ? [1] : [1, 2, 3])
  for (const client of dimensions.client)
    for (const rendering of dimensions.rendering)
      for (const hints of dimensions.hints)
        for (const network of ['unconstrained', 'constrained'])
          for (const version of round === 2 ? versions.toReversed() : versions)
            windows.push({ round, client, version, rendering, hints, network })
let current = -1
let chromium
let fingerprint
for await (const line of createInterface({ input: process.stdin })) {
  const row = JSON.parse(line)
  const config = {}
  for (const [field, values] of Object.entries(dimensions)) {
    assert(values.includes(row[field]), `Unknown ${field}: ${row[field]}`)
    config[field] = row[field]
  }
  assert(row.chromium && (chromium ??= row.chromium) === row.chromium, 'Mixed Chromium versions')
  assert(row.fingerprint && (fingerprint ??= row.fingerprint) === row.fingerprint, 'Mixed browser builds')
  assert.equal(row.manual, row.version === '1.13.8' && row.hints === 'static')
  assert([1, 2, 3].includes(row.round))
  if (row.pair === 1) current++
  assert.deepEqual({ round: row.round, ...config }, windows[current], `Unexpected window ${current + 1}`)
  const key = JSON.stringify(config)
  if (!groups.has(key)) groups.set(key, [[], [], []])
  const samples = groups.get(key)[row.round - 1]
  assert.equal(row.pair, samples.length + 1, `Missing or duplicate pair: ${key}`)
  assert(Number.isFinite(row.elapsedMs) && row.elapsedMs > (samples.at(-1)?.elapsedMs ?? 0))
  const sample = { elapsedMs: row.elapsedMs }
  const coldAssets = new Map()
  for (const cache of ['cold', 'warm']) {
    const visit = row[cache]
    assert.equal(visit.cache, cache)
    assert.deepEqual(visit.violations, [])
    assert(Number.isFinite(visit.click) && visit.click >= Math.max(visit.fcp, visit.mounted))
    for (const entry of visit.timeline) {
      assert(Number.isFinite(entry.start) && entry.start >= 0)
      assert(Number.isSafeInteger(entry.transfer) && entry.transfer >= 0)
      assert(Number.isSafeInteger(entry.encoded) && entry.encoded >= 0)
    }
    for (const field of metrics) {
      assert(Number.isFinite(visit[field]) && visit[field] >= 0)
      sample[`${cache}_${field}`] = visit[field]
    }
    for (const phase of ['initial', 'later']) {
      const entries = visit.timeline.filter(r => (r.start < visit.click) === (phase === 'initial'))
      const network = entries.filter(r => r.transfer > 0)
      const page = phase === 'initial' ? '/' : '/contacts/create'
      assert.equal(network.filter(r => r.path === page).length, 1, `Missing or repeated ${page}`)
      const assets = entries.filter(r => r.path.startsWith('/build/'))
      const paths = [...new Set(assets.map(r => r.path))].sort()
      assert(paths.length > 0, `Missing ${phase} assets`)
      if (inventory) assert.deepEqual(paths, inventory[row.client][phase].toSorted(), `Wrong ${phase} assets`)
      if (cache === 'cold') coldAssets.set(phase, paths)
      else assert.deepEqual(paths, coldAssets.get(phase), `Different warm ${phase} assets`)
      for (const path of paths) {
        assert.equal(network.filter(r => r.path === path).length, cache === 'cold' ? 1 : 0,
          `Unexpected ${cache} transfers for ${path}`)
      }
      const totals = {
        requests: entries.length, networkRequests: network.length,
        encodedBytes: network.reduce((sum, r) => sum + r.encoded, 0),
        transferBytes: network.reduce((sum, r) => sum + r.transfer, 0),
      }
      assert.deepEqual(visit[phase], totals)
      for (const [field, value] of Object.entries(totals)) sample[`${cache}_${phase}_${field}`] = value
    }
  }
  samples.push(sample)
}

function median(values) {
  values.sort((a, b) => a - b)
  const i = Math.floor(values.length / 2)
  return (values[i] + values[values.length - 1 - i]) / 2
}

assert.equal(groups.size, Object.values(dimensions).reduce((n, values) => n * values.length, 1),
  'Incomplete browser matrix')
if (smoke) {
  for (const [key, rounds] of groups) {
    assert.equal(rounds[0].length, 1, `Expected one diagnostic pair: ${key}`)
  }
  console.log(`Verified ${groups.size} smoke pairs (${2 * groups.size} visits) on Chromium ${chromium}`)
  process.exit(0)
}
const output = []
for (const [key, rounds] of groups) {
  for (const window of rounds) {
    assert(window.length >= 3 && window.at(-1).elapsedMs >= 30_000, `Short window: ${key}`)
  }
  const result = { ...JSON.parse(key), chromium, fingerprint, pairs: rounds.map(window => window.length) }
  for (const field of Object.keys(rounds[0][0])) {
    if (field === 'elapsedMs') continue
    const values = rounds.map(window => median(window.map(row => row[field])))
    result[field] = { min: Math.min(...values), median: median(values), max: Math.max(...values) }
  }
  output.push(result)
}
for (const row of output) console.log(JSON.stringify(row))
