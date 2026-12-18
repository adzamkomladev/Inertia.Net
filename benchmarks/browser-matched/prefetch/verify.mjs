import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { check, duration, dwell, profiles, schedule } from './check.mjs'

export function verify(text, smoke, fingerprint) {
  const windows = schedule(smoke)
  const rows = text ? text.trimEnd().split('\n').map(line => JSON.parse(line)) : []
  if (!fingerprint) assert.equal(rows.length, windows.length, 'Incomplete run')
  for (const [i, row] of rows.entries()) {
    assert.deepEqual(row.config, windows[i])
    assert.match(row.fingerprint, /^[a-f0-9]{64}$/)
    assert.equal(row.fingerprint, fingerprint ?? rows[0].fingerprint)
    assert.deepEqual(row.settings, rows[0].settings)
    assert.equal(row.settings.smoke, smoke)
    assert.equal(row.settings.duration, duration)
    assert.equal(row.settings.dwell, dwell)
    assert.deepEqual(row.settings.profiles, profiles)
    assert.match(row.chromium, /^\d+\./)
    assert.equal(row.chromium, rows[0].chromium)
    let elapsed = 0
    for (const [j, visit] of row.visits.entries()) {
      assert(j < 3 || elapsed < duration)
      assert(Number.isFinite(visit.elapsed) && visit.elapsed > elapsed)
      elapsed = visit.elapsed
      check(row.config, visit, false)
    }
    assert(smoke ? row.visits.length === 1 : row.visits.length >= 3 && elapsed >= duration)
    if (smoke && row.config.prefetch === 'on') check(row.config, row.saver, true)
    else assert.equal(row.saver, null)
  }
  return rows
}

function median(values) {
  values.sort((a, b) => a - b)
  const i = Math.floor(values.length / 2)
  return values.length % 2 ? values[i] : (values[i - 1] + values[i]) / 2
}

function summarize(values, aggregate) {
  if (typeof values[0] === 'number') return aggregate(values)
  return Object.fromEntries(Object.keys(values[0]).map(k => [k, summarize(values.map(v => v[k]), aggregate)]))
}

if (import.meta.main) {
  const smoke = process.argv[2] === '--smoke'
  assert.equal(process.argv.length, smoke ? 4 : 3)
  const rows = verify(readFileSync(process.argv.at(-1), 'utf8'), smoke)
  if (smoke) {
    console.log(`Verified ${rows.length} windows and ${rows.filter(r => r.saver).length} saveData checks`)
  } else {
    const groups = new Map()
    for (const { config, visits } of rows) {
      const { round, ...cell } = config
      const key = JSON.stringify(cell)
      if (!groups.has(key)) groups.set(key, [])
      const metrics = visits.map(v => check(config, v, false))
      groups.get(key).push({ round, visits: visits.length, medians: summarize(metrics, median) })
    }
    for (const [key, rounds] of groups) {
      const ranges = summarize(rounds.map(r => r.medians), v => ({ min: Math.min(...v), median: median(v), max: Math.max(...v) }))
      console.log(JSON.stringify({ ...JSON.parse(key), rounds, ranges }))
    }
  }
}
