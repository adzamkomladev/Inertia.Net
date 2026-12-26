// Run against the built React sample, with a disposable SQLite directory shared across two server processes.
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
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

async function start() {
  const child = spawn('dotnet', [
    join(app, 'bin/Release/net10.0/MinimalApi.React.dll'), '--contentRoot', app, '--urls', 'http://127.0.0.1:0',
  ], {
    cwd, stdio: ['ignore', 'pipe', 'inherit'],
    env: { ...process.env, INERTIA_SSR: '', LIVE_BACKPLANE: '', Push__PublicKey: undefined },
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
  console.log('PASS concurrent processes, server restart, one durable write and receipt')
} finally {
  await stop()
  await client.dispose()
  await rm(cwd, { recursive: true, force: true })
}
