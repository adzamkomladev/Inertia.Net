// Run against the built React sample, with a disposable SQLite directory shared across two server processes.
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { createECDH } from 'node:crypto'
import { DatabaseSync } from 'node:sqlite'
import { setTimeout as pause } from 'node:timers/promises'
import { once } from 'node:events'
import { mkdtemp, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { createInterface } from 'node:readline'
import { request } from '@playwright/test'

const app = fileURLToPath(new URL('../../samples/MinimalApi.React/', import.meta.url))
const cwd = await mkdtemp(join(tmpdir(), 'inertia-receipts-'))
const client = await request.newContext({ maxRedirects: 0 })
const processes = new Set()
const key = createECDH('prime256v1')
key.generateKeys()

async function start() {
  const child = spawn('dotnet', [
    join(app, 'bin/Release/net10.0/MinimalApi.React.dll'), '--contentRoot', app, '--urls', 'http://127.0.0.1:0',
  ], {
    cwd, stdio: ['ignore', 'pipe', 'inherit'],
    env: {
      ...process.env, INERTIA_SSR: '', LIVE_BACKPLANE: '',
      Push__PublicKey: key.getPublicKey().toString('base64url'),
      Push__PrivateKey: Buffer.from(key.getPrivateKey('hex').padStart(64, '0'), 'hex').toString('base64url'),
      Push__Subject: 'mailto:local@example.invalid',
    },
  })
  processes.add(child)
  const timer = setTimeout(() => child.kill(), 30000)
  try {
    for await (const line of createInterface({ input: child.stdout })) {
      const match = /Now listening on: (http:\/\/127\.0\.0\.1:\d+)/.exec(line)
      if (match) return match[1]
    }
    throw new Error('Sample failed to start')
  } finally { clearTimeout(timer) }
}

async function stop() {
  await Promise.all([...processes].map(async child => {
    if (child.exitCode === null && !child.signalCode) {
      const exit = once(child, 'exit')
      child.kill()
      await exit
    }
    processes.delete(child)
  }))
}

try {
  const a = await start()
  const b = await start()
  const csrf = await (await client.get(a + '/pwa/start')).text()
  assert.equal((await client.post(a + '/pwa/start', { headers: { 'X-XSRF-TOKEN': csrf } })).status(), 204)
  const session = await (await client.get(a + '/pwa/session')).json()
  const path = '/pwa/views/inspections/gate'
  const headers = { 'X-Pwa-Partition': session.partition, [session.header]: session.token }
  const revision = async server => (await client.get(server + path, { headers })).headers().etag
  const tag = await revision(a)
  assert.equal(tag, '"1"')
  const id = crypto.randomUUID()
  const send = async (server, text) => (await client.put(server + path, {
    headers: { ...headers, 'If-Match': tag, 'X-Operation-Id': id }, data: { schema: 1, data: { text } },
  })).status()
  assert.deepEqual(await Promise.all([send(a, 'West'), send(b, 'West')]), [204, 204])
  assert.equal(await revision(b), '"2"')
  await stop()
  const c = await start()
  assert.equal(await send(c, 'West'), 204)
  assert.equal(await send(c, 'Changed'), 409)
  assert.equal(await revision(c), '"2"')
  const peer = await start()
  // The old client committed without a snapshot. A newer client retries its receipt after an intervening edit.
  assert.equal((await client.put(peer + path, {
    headers: { ...headers, 'If-Match': '"2"', 'X-Operation-Id': crypto.randomUUID() },
    data: { schema: 1, data: { text: 'East' } },
  })).status(), 204)
  const replay = await client.put(c + path, {
    headers: { ...headers, 'If-Match': tag, 'X-Operation-Id': id, Prefer: 'return=representation' },
    data: { schema: 1, data: { text: 'West' } },
  })
  assert.equal(replay.status(), 200)
  assert.equal(replay.headers()['x-operation-id'], id)
  assert.equal(replay.headers().etag, undefined)
  assert.deepEqual(await replay.json(), { schema: 1, revision: '"3"', data: { text: 'East' } })
  assert.equal(await revision(peer), '"3"')
  console.log('PASS a replay after restart returns the current authorized snapshot without reapplying the edit')
  // No devices are enrolled. A job whose binding is gone can consume a reservation but cannot reach a provider.
  const db = new DatabaseSync(join(cwd, 'inspections.db'))
  try {
    db.exec('PRAGMA busy_timeout=5000')
    // Seed both days so the check can run across UTC midnight.
    db.exec('INSERT INTO delivery_budget VALUES (unixepoch()/86400,999),(unixepoch()/86400+1,999)')
    const job = db.prepare('INSERT INTO jobs(id,owner,device,registration,expires,due) VALUES (?,?,?,?,unixepoch()+300,0)')
    for (let i = 0; i < 2; i++) job.run(crypto.randomUUID(), session.partition, crypto.randomUUID(), crypto.randomUUID())
    const attempts = () => db.prepare('SELECT attempts FROM delivery_budget WHERE day=unixepoch()/86400').get().attempts
    for (let i = 0; i < 100 && attempts() < 1000; i++) await pause(100)
    assert.equal(attempts(), 1000)
    for (const host of [c, peer]) {
      const limited = await client.post(host + '/pwa/inbox', { headers })
      assert.equal(limited.status(), 429)
      assert.ok(limited.headers()['retry-after'])
    }
    assert.equal(db.prepare('SELECT COUNT(*) AS count FROM inbox').get().count, 0)
    console.log('PASS the last daily reservation pauses delivery and new events across processes')
  } finally { db.close() }
  // The other process still has enrollment permits. SQLite must enforce the durable cap.
  const enroll = async (server, id) => (await client.put(server + '/pwa/subscriptions/' + id, {
    headers, data: { endpoint: 'https://web.push.apple.com/' + id, p256dh: session.publicKey,
      auth: 'AAAAAAAAAAAAAAAAAAAAAA', keyId: session.keyId, enabled: false },
  })).status()
  const devices = Array.from({ length: 10 }, () => crypto.randomUUID())
  for (const id of devices) assert.equal(await enroll(c, id), 200)
  assert.equal(await enroll(c, crypto.randomUUID()), 429)
  assert.equal(await enroll(peer, crypto.randomUUID()), 409)
  assert.equal(await enroll(peer, devices[0]), 200)
  const url = '/pwa/subscriptions/' + devices[0]
  const current = await client.get(c + url, { headers })
  const credential = { endpoint: 'https://web.push.apple.com/' + crypto.randomUUID(), p256dh: session.publicKey,
    auth: 'AAAAAAAAAAAAAAAAAAAAAA', keyId: session.keyId, enabled: true }
  const rotate = (server, etag) => client.put(server + url + '/refresh', { headers: { ...headers, 'If-Match': etag }, data: credential })
  const etag = current.headers().etag
  assert.ok(etag)
  assert.equal((await client.put(peer + url + '/refresh', { headers, data: credential })).status(), 412)
  const rotated = await rotate(peer, etag)
  assert.equal(rotated.status(), 200)
  assert.notEqual(rotated.headers().etag, etag)
  assert.equal((await rotate(c, etag)).status(), 412)
  assert.equal((await (await client.get(c + url, { headers })).json()).enabled, false)
  assert.equal((await client.delete(peer + url, { headers: { ...headers, 'X-Registration-Id': (await rotated.json()).registration } })).status(), 204)
  assert.equal((await rotate(c, rotated.headers().etag)).status(), 412)
  assert.equal((await client.get(c + url, { headers })).status(), 404)
  console.log('PASS credential refresh preserves mute and cannot restore a revoked registration')
  console.log('PASS local enrollment throttling and the shared SQLite installation cap')

  const old = await request.newContext({ storageState: await client.storageState(), maxRedirects: 0 })
  try {
    assert.equal((await old.get(peer + path, { headers })).status(), 200)
    assert.equal((await client.post(c + '/pwa/end', { headers })).status(), 204)
    assert.equal((await old.get(peer + '/pwa/session')).status(), 401)
    assert.equal((await old.get(peer + path, { headers })).status(), 401)
    assert.equal((await old.put(peer + path, {
      headers: { ...headers, 'If-Match': tag, 'X-Operation-Id': id }, data: { schema: 1, data: { text: 'West' } },
    })).status(), 401)
  } finally { await old.dispose() }
  console.log('PASS logout revokes the previous session across processes')
  console.log('PASS concurrent processes, server restart, one durable write per receipt')
} finally {
  await stop()
  await client.dispose()
  await rm(cwd, { recursive: true, force: true })
}
