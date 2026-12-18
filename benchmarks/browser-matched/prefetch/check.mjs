import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { versions } from '../fixtures.mjs'

export const inventory = JSON.parse(readFileSync(new URL('../inventory-2026-12-17.json', import.meta.url)))
export const profiles = {
  unconstrained: null,
  constrained: { offline: false, latency: 80, downloadThroughput: 1_250_000, uploadThroughput: 625_000 },
}
export const dwell = 500
export const duration = 30_000

export function schedule(smoke) {
  const windows = []
  for (let round = 1; round <= (smoke ? 1 : 3); round++)
    for (const client of Object.keys(inventory))
      for (const network of Object.keys(profiles))
        for (const version of round === 2 ? versions.toReversed() : versions)
          for (const prefetch of round === 2 ? ['on', 'off'] : ['off', 'on'])
            windows.push({ round, client, network, version, prefetch })
  return windows
}

function totals(rows) {
  const network = rows.filter(r => r.transfer > 0)
  return { requests: rows.length, networkRequests: network.length,
    encodedBytes: network.reduce((sum, r) => sum + r.encoded, 0),
    transferBytes: network.reduce((sum, r) => sum + r.transfer, 0) }
}

export function check(config, visit, saver) {
  const { client, prefetch, version } = config
  const { initial, later, hints } = inventory[client]
  const { timeline, links, click, fcp, mounted, navigation } = visit
  assert.deepEqual(visit.errors, [])
  assert.deepEqual(visit.violations, [])
  assert.equal(visit.saveData, saver)
  assert.equal(visit.script, prefetch === 'on')
  assert([click, fcp, mounted, navigation].every(t => Number.isFinite(t) && t > 0))
  assert(click >= Math.max(fcp, mounted) + dwell - 1)
  const active = prefetch === 'on' && !(saver && version === '1.14.0')
  const dependencies = version === '1.13.8' ? hints.static.filter(p => !hints.page.includes(p)) : []
  assert.deepEqual(links.toSorted(), active ? [...later, ...dependencies].sort() : [])
  const before = timeline.filter(r => r.start < click)
  const after = timeline.filter(r => r.start >= click)
  for (const r of timeline) {
    assert([r.start, r.end, r.transfer, r.encoded, r.decoded].every(n => Number.isFinite(n) && n >= 0))
    // Compression framing can expand the tiny Svelte legacy helper.
    assert(r.end >= r.start && r.encoded > 0 && r.decoded > 0)
    assert(!r.transfer || r.transfer >= r.encoded)
  }
  const paths = rows => rows.filter(r => r.transfer).map(r => r.path).sort()
  assert.deepEqual(paths(before), ['/', ...initial, ...(active ? later : [])].sort())
  assert.deepEqual(paths(after), ['/contacts/create', ...(active ? [] : later)].sort())
  assert(before.every(r => r.end <= click && ['/', ...initial, ...links].includes(r.path)))
  assert(after.every(r => ['/contacts/create', ...later].includes(r.path)))
  assert(after.some(r => r.path === later[0] && r.type === 'script'))
  if (active) assert(before.some(r => r.path === later[0] && r.type === 'link' && r.transfer))
  return { fcp, navigation, initial: totals(before), later: totals(after), total: totals(timeline) }
}
