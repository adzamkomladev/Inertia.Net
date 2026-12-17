import assert from 'node:assert/strict'
import { appendFileSync, createReadStream } from 'node:fs'
import { createInterface } from 'node:readline'

// Keep the interrupted file intact. A partial window is never split across hosts.
export async function recover(source, destination, schedule, fingerprint, seconds) {
  const pending = []
  let completed = 0
  for await (const line of createInterface({ input: createReadStream(source) })) {
    const row = JSON.parse(line)
    const expected = schedule[completed]
    assert(expected, 'Unexpected extra window')
    assert.equal(row.fingerprint, fingerprint, 'Build or measurement settings changed')
    for (const [field, value] of Object.entries(expected)) {
      assert.equal(row[field], value, `Unexpected ${field} at window ${completed + 1}`)
    }
    assert.equal(row.pair, pending.length + 1, 'Missing or duplicate pair')
    assert(row.elapsedMs > (pending.at(-1)?.elapsedMs ?? 0) && Number.isFinite(row.elapsedMs))
    for (const cache of ['cold', 'warm']) {
      assert.equal(row[cache].cache, cache)
      assert.deepEqual(row[cache].violations, [])
    }
    pending.push(row)
    if (seconds === 0 || (pending.length >= 3 && row.elapsedMs >= seconds * 1000)) {
      appendFileSync(destination, pending.map(r => JSON.stringify(r) + '\n').join(''))
      completed++
      pending.length = 0
    }
  }
  return completed
}
