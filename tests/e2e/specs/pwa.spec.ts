import { chromium, expect, test as base, type Page } from '@playwright/test'

import { mkdtemp, readFile, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { createServer, request } from 'node:http'
import type { AddressInfo } from 'node:net'

// Playwright's offline flag can leave Firefox worker fetches online. Disconnect a real loopback origin
// so the document and its worker see the same failure, even with navigator.onLine still true.
const test = base.extend<{ link: { origin: string; down: boolean; unavailable: boolean; drop: boolean; revision: number; commits: string[] } }>({
  link: async ({ baseURL }, use) => {
    const link = { origin: '', down: false, unavailable: false, drop: false, revision: 1, commits: [] as string[] }
    const server = createServer((incoming, response) => {
      if (link.down) return incoming.destroy()
      if (link.unavailable && incoming.url === '/pwa/session') return response.writeHead(503).end()
      if (incoming.url === '/sw.js') {
        delete incoming.headers['if-none-match']
        delete incoming.headers['if-modified-since']
        delete incoming.headers['accept-encoding']
      }
      const upstream = request(baseURL + incoming.url!, { method: incoming.method, headers: incoming.headers }, result => {
        if (result.headers['x-operation-id']) {
          link.commits.push(String(result.headers['x-operation-id']))
          if (link.drop) { result.resume(); response.destroy(); return }
        }
        if (incoming.url === '/sw.js' && result.statusCode === 200) {
          let code = ''
          result.setEncoding('utf8')
          result.on('data', chunk => { code += chunk })
          result.on('end', () => {
            response.writeHead(200, { 'Content-Type': 'text/javascript', 'Cache-Control': 'no-cache' })
            response.end(code.replace(/[a-f0-9]{64}/g, 'release-' + link.revision))
          })
          return
        }
        response.writeHead(result.statusCode!, result.headers)
        result.pipe(response)
      })
      upstream.on('error', () => response.destroy())
      incoming.pipe(upstream)
    })
    await new Promise<void>(resolve => server.listen(0, '127.0.0.1', resolve))
    link.origin = 'http://127.0.0.1:' + (server.address() as AddressInfo).port
    try { await use(link) } finally { server.closeAllConnections(); server.close() }
  },
})
const editor = '/pwa/field.html'
async function start(page: Page, origin = '') {
  await page.goto(origin + editor)
  await expect(page.locator('#ready')).toHaveText('Offline files ready')
  await page.locator('#start').click()
  await expect(page.locator('#status')).toHaveText('Synced')
}

test('the offline workspace recovers across tabs and syncs once after reconnect', async ({ context, page, link }) => {
  await start(page, link.origin)
  await page.locator('#download').click()
  await expect(page.locator('#documentStatus')).toContainText('bytes saved')
  link.down = true
  await page.locator('#draft').fill('Observed offline')
  await page.locator('#save').click()
  await expect(page.locator('#status')).toHaveText('Saved on this device')
  const next = await context.newPage()
  await page.close()
  await next.goto(link.origin + '/')
  await expect(next.locator('#draft')).toHaveValue('Observed offline')
  await next.locator('#read').click()
  await expect(next.locator('#manual')).toContainText('Inertia.Net')
  await next.locator('#queue').click()
  await expect(next.locator('#status')).toHaveText('Pending')
  await next.reload()
  await expect(next.locator('#status')).toHaveText('Pending')
  link.down = false
  await next.locator('#sync').click()
  await expect(next.locator('#status')).toHaveText('Synced')
  await expect(next.locator('#server')).toContainText('Observed offline')
  const urls = await next.evaluate(async () => (await Promise.all((await caches.keys()).map(async key =>
    (await (await caches.open(key)).keys()).map(request => new URL(request.url).pathname)))).flat())
  expect(urls.sort()).toEqual(['/icons/192.png', '/pwa/editor.js', '/pwa/field.html'])
})

test('normal requests and validation are isolated from the offline fallback', async ({ page, link }) => {
  await start(page, link.origin)
  await page.locator('#draft').fill(' ')
  await page.locator('#queue').click()
  await expect(page.locator('#status')).toContainText('Needs review')
  await page.locator('#draft').fill('corrected')
  await page.locator('#revise').click()
  await expect(page.locator('#status')).toHaveText('Synced')
  link.down = true
  expect(await page.evaluate(() => fetch('/users', { headers: { 'X-Inertia': 'true' }, cache: 'no-store' }).then(() => true, () => false))).toBe(false)
  expect((await page.goto(link.origin + '/users'))?.status()).toBe(503)
  await page.getByText('Open saved work').click()
  await expect(page.locator('#draft')).toHaveValue('corrected')
})

test('offline storage failure never reports a saved draft', async ({ page }) => {
  await page.addInitScript(() => { indexedDB.open = () => { throw new Error('Storage unavailable') } })
  await page.goto(editor)
  await expect(page.locator('#ready')).toHaveText('Offline files ready')
  await expect(page.locator('#update')).toBeHidden()
  await page.locator('#start').click()
  await expect(page.locator('#status')).toContainText('Storage unavailable')
  await expect(page.locator('#editor')).toBeHidden()
})

test('a response lost after commit replays the original operation', async ({ page, link }) => {
  await start(page, link.origin)
  link.drop = true
  await page.locator('#draft').fill('Lost acknowledgement')
  await page.locator('#queue').click()
  await expect.poll(() => link.commits.length).toBeGreaterThan(0)
  await expect(page.locator('#status')).toHaveText('Pending')
  link.drop = false
  await page.locator('#sync').click()
  await expect(page.locator('#status')).toHaveText('Synced')
  expect(link.commits.length).toBeGreaterThan(1)
  expect(new Set(link.commits).size).toBe(1)
})

test('receipts are bound to content and competing writes preserve the draft', async ({ page }) => {
  await start(page)
  const result = await page.evaluate(async () => {
    const session = await (await fetch('/pwa/session')).json()
    const url = '/pwa/views/inspections/gate'
    const headers = { 'X-Pwa-Partition': session.partition, [session.header]: session.token, 'Content-Type': 'application/json' }
    const tag = async () => (await fetch(url, { headers })).headers.get('ETag')!
    const original = await tag()
    const id = crypto.randomUUID()
    const write = async (text: string) => (await fetch(url, { method: 'PUT',
      headers: { ...headers, 'If-Match': original, 'X-Operation-Id': id },
      body: JSON.stringify({ schema: 1, data: { text } }),
    })).status
    return [await write('Concurrent version'), await tag(), await write('Concurrent version'), await tag(), await write('Changed')]
  })
  expect(result).toEqual([204, '"2"', 204, '"2"', 409])
  await page.locator('#draft').fill('My inspection')
  await page.locator('#queue').click()
  await expect(page.locator('#status')).toContainText('Needs review')
  await expect(page.locator('#server')).toContainText('Concurrent version')
  await expect(page.locator('#draft')).toHaveValue('My inspection')
  await page.locator('#revise').click()
  await expect(page.locator('#status')).toHaveText('Synced')
})

test('ending a session clears the previous saved inspection', async ({ page }) => {
  await start(page)
  await page.locator('#draft').fill('Private draft')
  await page.locator('#save').click()
  await expect(page.locator('#status')).toHaveText('Saved on this device')
  page.once('dialog', dialog => dialog.accept())
  await page.locator('#end').click()
  await expect(page.locator('#start')).toBeVisible()
  await page.locator('#start').click()
  await expect(page.locator('#draft')).toHaveValue('Check the west gate')
})

async function loadWorkspace(page: Page) {
  await page.route('**/client/*.js', async route => {
    const file = new URL(route.request().url()).pathname.split('/').pop()
    await route.fulfill({ contentType: 'text/javascript', body: await readFile(new URL('../../../packages/client/dist/' + file, import.meta.url)) })
  })
  await page.goto('/pwa/start')
}

test('migration is atomic and a 304 preserves the draft and original write condition', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const options = { base: '/', partition: 'upgrade', view: 'notes', writable: true }
    const name = JSON.stringify(['inertia', location.origin + '/', options.view, options.partition])
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const open = indexedDB.open('inertia-net-offline', 1)
      open.onupgradeneeded = () => open.result.createObjectStore('work')
      open.onerror = () => reject(open.error)
      open.onsuccess = () => resolve(open.result)
    })
    const row = { key: 'a', schema: 1, revision: 'original', saved: Date.now() - 1000, data: { text: 'server' },
      etag: '"2"', draft: { text: 'unsent' }, draftTag: '"1"' }
    db.transaction('work', 'readwrite').objectStore('work').put({ records: [row] }, name)
    const read = (key: IDBValidKey) => new Promise<any>(resolve => {
      const req = db.transaction('work').objectStore('work').get(key)
      req.onsuccess = () => resolve(req.result)
    })
    const put = IDBObjectStore.prototype.put
    IDBObjectStore.prototype.put = function () { throw new Error('interrupted') }
    let aborted = false
    try { (await openWorkspace(options)).close() } catch { aborted = true }
    finally { IDBObjectStore.prototype.put = put }
    const original = await read(name)
    const work = await openWorkspace(options)
    let match
    window.fetch = async (_, init) => {
      match = new Headers(init?.headers).get('If-None-Match')
      return new Response(null, { status: 304, headers: { ETag: '"2"' } })
    }
    const updated = await work.refresh('a')
    const legacy = await read(name)
    const saved = await read([name, 'a'])
    await work.purge()
    work.close()
    const removed = await read([name, 'a'])
    db.close()
    return { aborted, original: original.records.length, match, retired: legacy.retired, removed: !removed,
      newer: updated.saved > row.saved, draft: saved.draft.text, tag: saved.draftTag, text: saved.data.text }
  })
  expect(result).toEqual({ aborted: true, original: 1, match: '"2"', retired: true, removed: true,
    newer: true, draft: 'unsent', tag: '"1"', text: 'server' })
})

test('only scoped sync refusals suspend other writes for this login', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const options = { base: '/', partition: 'one', writable: true, respectPartitionRetryAfter: true }
    let partition = 'one', requests = 0
    window.fetch = async (input, init) => {
      if (init?.method === 'PUT') {
        requests++
        const headers = new Headers({ 'Retry-After': '60' })
        if (partition === 'one') headers.set('X-Pwa-Limit', 'sync-partition')
        return new Response(null, { status: 429, headers })
      }
      if (String(input).endsWith('/session')) {
        requests++
        return Response.json({ partition, token: 'token', header: 'X-XSRF-TOKEN' })
      }
      return Response.json({}, { headers: { ETag: '"1"' } })
    }
    const run = async (view: string) => {
      const work = await openWorkspace({ ...options, partition, view })
      for (const id of ['a', 'b']) await work.enqueue(await work.refresh(id), { text: 'keep' })
      await work.flush()
      const attempts = (await work.list()).map(row => row.pending.attempts).sort()
      const delayed = (await work.nextRetry()) > Date.now()
      await work.discard(await work.get('a'))
      work.close()
      return { attempts, requests, delayed }
    }
    const first = await run('notes')
    const second = await run('tasks')
    partition = 'two'
    return [first, second, await run('tasks')]
  })
  expect(result).toEqual([
    { attempts: [0, 1], requests: 2, delayed: true },
    { attempts: [0, 0], requests: 2, delayed: true },
    { attempts: [1, 1], requests: 6, delayed: true },
  ])
})

test('an automatic flush checks a cross-view pause once before loading any due commands', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const options = { base: '/', partition: 'backoff', writable: true, respectPartitionRetryAfter: true, returnSnapshot: true }
    const a = await openWorkspace({ ...options, view: 'one' })
    const b = await openWorkspace({ ...options, view: 'two' })
    let blocked = true, puts = 0, sessions = 0
    window.fetch = async (input, init) => {
      if (String(input).endsWith('/session')) {
        sessions++
        return Response.json({ partition: 'backoff', token: 't', header: 'X-Token' })
      }
      if (init?.method !== 'PUT') return Response.json({}, { headers: { ETag: '"1"' } })
      puts++
      if (blocked) return new Response(null, { status: 429, headers: { 'Retry-After': '60', 'X-Pwa-Limit': 'sync-partition' } })
      return Response.json({ schema: 1, revision: '"2"', data: {} },
        { headers: { 'X-Operation-Id': new Headers(init.headers).get('X-Operation-Id')! } })
    }
    for (const w of [a, b]) for (let i = 0; i < 10; i++) await w.enqueue(await w.refresh('k' + i), { text: 'keep' })
    await a.flush(false)
    const original = IDBObjectStore.prototype.get
    const clock = Date.now
    let records = 0, limits = 0
    try {
      IDBObjectStore.prototype.get = function (key) {
        if (Array.isArray(key) && key.length === 2) records++
        if (Array.isArray(key) && key.length === 3) limits++
        return original.call(this, key)
      }
      await b.flush(false)
      const paused = { records, limits, puts, sessions }
      IDBObjectStore.prototype.get = original
      const next = await b.nextRetry()
      blocked = false
      Date.now = () => clock() + 61000
      await b.flush(false)
      return { paused, delayed: next > clock(), puts, sessions, pending: (await b.list()).filter(row => row.pending).length }
    } finally {
      IDBObjectStore.prototype.get = original
      Date.now = clock
      a.close()
      b.close()
    }
  })
  expect(result).toEqual({ paused: { records: 0, limits: 1, puts: 1, sessions: 1 }, delayed: true, puts: 11, sessions: 11, pending: 0 })
})

test('retry scheduling skips stored payloads until the command is due', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const work = await openWorkspace({ base: '/', partition: 'schedule', view: 'notes', writable: true })
    let puts = 0, records = 0
    window.fetch = async (input, init) => {
      if (String(input).endsWith('/session')) return Response.json({ partition: 'schedule', token: 't', header: 'X-Token' })
      if (init?.method !== 'PUT') return Response.json({ text: 'old' }, { headers: { ETag: '"1"' } })
      puts++
      return new Response(null, { status: 429, headers: { 'Retry-After': '60' } })
    }
    await work.enqueue(await work.refresh('key'), { text: 'keep' })
    await work.flush(false)
    const original = IDBObjectStore.prototype.get
    IDBObjectStore.prototype.get = function (key) {
      if (Array.isArray(key) && key.length === 2) records++
      return original.call(this, key)
    }
    try {
      const delayed = (await work.nextRetry()) > Date.now()
      await work.flush(false)
      return { delayed, records, puts }
    } finally {
      IDBObjectStore.prototype.get = original
      work.close()
    }
  })
  expect(result).toEqual({ delayed: true, records: 0, puts: 1 })
})

test('workspace byte limits preserve the prior snapshot and draft on rejection', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const work = await openWorkspace({ base: '/', partition: 'limits', view: 'notes', writable: true,
      maxSnapshotBytes: 16, maxDraftBytes: 40 })
    let text = 'ok'
    window.fetch = async () => Response.json({ text }, { headers: { ETag: '"1"' } })
    const saved = await work.saveDraft(await work.refresh('one'), { text: 'draft' })
    text = '界界界界'
    const results = await Promise.allSettled([work.refresh('one'), work.enqueue(saved, { text })])
    const current = await work.get('one')
    work.close()
    return [results.map(result => result.status), current.data.text, current.draft.text, current.revision === saved.revision]
  })
  expect(result).toEqual([['rejected', 'rejected'], 'ok', 'draft', true])
})

test('sync snapshots save one request only for a valid acknowledged projection', async ({ page }) => {
  await loadWorkspace(page)
  const result = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    const cases = []
    for (const mode of ['snapshot', 'legacy', 'invalid', 'mismatch', 'lost-refresh']) {
      const work = await openWorkspace({ base: '/', partition: mode, view: 'notes', writable: true, returnSnapshot: true })
      let reads = 0
      window.fetch = async (url, init) => {
        if (String(url).endsWith('/session')) return Response.json({ partition: mode, token: 'csrf', header: 'X-Token' })
        if (init?.method !== 'PUT') {
          if (++reads > 1 && mode === 'lost-refresh') throw Error('offline')
          return Response.json({ text: reads === 1 ? 'before' : 'refreshed' }, { headers: { ETag: '"1"' } })
        }
        const sent = new Headers(init.headers)
        const headers = { 'X-Operation-Id': mode === 'mismatch' ? 'different' : sent.get('X-Operation-Id')! }
        if (sent.get('Prefer') !== 'return=representation' || mode === 'legacy' || mode === 'lost-refresh')
          return new Response(null, { status: 204, headers })
        return Response.json({ schema: 1, revision: mode === 'invalid' ? 'weak' : '"2"', data: { text: 'server' } }, { headers })
      }
      await work.enqueue(await work.refresh('key'), { text: 'draft' })
      await work.flush(false)
      const row = await work.get('key')
      cases.push([reads, row.data.text, row.etag, !!row.pending, !!row.refreshPending])
      work.close()
    }
    return cases
  })
  expect(result).toEqual([
    [1, 'server', '"2"', false, false],
    [2, 'refreshed', '"1"', false, false],
    [2, 'refreshed', '"1"', false, false],
    [1, 'before', '"1"', true, false],
    [2, 'before', '"1"', false, true],
  ])
})

test('a paused flush checks for discard and logout before dispatch', async ({ page }) => {
  // Load the shipped modules with no service worker so only the foreground flush can write.
  await loadWorkspace(page)
  const writes = await page.evaluate(async () => {
    const module = '/client/workspace.js'
    const { openWorkspace } = await import(module)
    let count = 0
    for (const action of ['discard', 'purge']) {
      const options = { base: '/', partition: action, view: 'inspections', writable: true }
      const work = await openWorkspace(options)
      const other = await openWorkspace(options)
      let queued
      window.fetch = async (input, init) => {
        if (init?.method === 'PUT') { count++; return new Response(null, { status: 204 }) }
        if (String(input).endsWith('/session')) {
          if (action === 'purge') await other.purge()
          else await other.discard(queued)
          return Response.json({ partition: action, token: 'token', header: 'X-XSRF-TOKEN' })
        }
        return Response.json({ text: 'before' }, { headers: { ETag: '"1"' } })
      }
      queued = await work.enqueue(await work.refresh('gate'), { text: 'after' })
      try { await work.flush() } catch (error) {
        if (action !== 'purge' || !(error instanceof Error) || error.message !== 'Session retired') throw error
      }
      work.close()
      other.close()
    }
    return count
  })
  expect(writes).toBe(0)
})

test('a stale window cannot replace a newer draft', async ({ context, page, link }) => {
  await start(page, link.origin)
  const other = await context.newPage()
  await other.goto(link.origin + editor)
  await expect(other.locator('#status')).toHaveText('Synced')
  await other.locator('#draft').fill('Still editable')
  await page.locator('#draft').fill('Draft from the first tab')
  await page.locator('#save').click()
  await expect(page.locator('#status')).toHaveText('Saved on this device')
  await other.locator('#save').click()
  await expect(other.locator('#status')).toContainText('Changed in another tab')
  await expect(other.locator('#draft')).toHaveValue('Still editable')
  await page.reload()
  await expect(page.locator('#draft')).toHaveValue('Draft from the first tab')
})

test('an offline command cannot follow a new login', async ({ page, context, link }) => {
  await start(page, link.origin)
  link.down = true
  await page.locator('#draft').fill('Account A')
  await page.locator('#queue').click()
  await expect(page.locator('#status')).toHaveText('Pending')
  await context.clearCookies()
  link.down = false
  await page.reload()
  await expect(page.locator('#start')).toBeVisible()
  await page.locator('#start').click()
  await expect(page.locator('#draft')).toHaveValue('Check the west gate')
  await page.locator('#sync').click()
  expect(link.commits).toEqual([])
})

test('a failed download cannot replace an existing manual', async ({ page, link }) => {
  await start(page, link.origin)
  await page.locator('#download').click()
  await expect(page.locator('#documentStatus')).toContainText('bytes saved')
  link.down = true
  await page.locator('#download').click()
  await expect(page.locator('#status')).toContainText('Keep your text')
  await page.locator('#read').click()
  await expect(page.locator('#manual')).toContainText('Inertia.Net')
  await page.locator('#remove').click()
  await expect(page.locator('#documentStatus')).toHaveText('Removed')
  await page.locator('#read').click()
  await expect(page.locator('#manual')).toContainText('No copy available')
})

test('the package bounds new enrollments and the sample bounds events while allowing updates at capacity', async ({ page }) => {
  await start(page)
  const result = await page.evaluate(async () => {
    const info = await (await fetch('/pwa/session')).json()
    const headers = { [info.header]: info.token, 'X-Pwa-Partition': info.partition, 'Content-Type': 'application/json' }
    const ids = Array.from({ length: 11 }, () => crypto.randomUUID())
    const enroll = async (id: string) => (await fetch('/pwa/subscriptions/' + id, {
      method: 'PUT', headers, body: JSON.stringify({ endpoint: 'https://web.push.apple.com/' + id,
        p256dh: info.publicKey, auth: 'AAAAAAAAAAAAAAAAAAAAAA', keyId: info.keyId, enabled: false }),
    })).status
    const registrations = await Promise.all(ids.slice(0, 10).map(enroll))
    registrations.push(await enroll(ids[10]), await enroll(ids[0]))
    const events = []
    for (let i = 0; i < 11; i++) events.push((await fetch('/pwa/inbox', { method: 'POST', headers })).status)
    return { registrations, events }
  })
  expect(result.registrations).toEqual([...Array(10).fill(200), 429, 200])
  expect(result.events).toEqual([...Array(10).fill(204), 429])
})

test('subscription preferences, versioned revocation and ownership in SQLite', async ({ context, page, link }) => {
  await start(page, link.origin)
  const device = await page.evaluate(async () => {
    const { publicKey, keyId } = await (await fetch('/pwa/session')).json()
    return { endpoint: 'https://web.push.apple.com/' + crypto.randomUUID(), p256dh: publicKey,
      auth: 'AAAAAAAAAAAAAAAAAAAAAA', keyId, enabled: true }
  })
  const id = 'pwa/subscriptions/' + crypto.randomUUID()
  const run = (method: string, registration = '') => page.evaluate(async ({ method, registration, device, id }) => {
    const info = await (await fetch('/pwa/session')).json()
    const result = await fetch('/' + id, {
      method, headers: { [info.header]: info.token, 'X-Pwa-Partition': info.partition, 'X-Registration-Id': registration,
        'Content-Type': 'application/json' },
      body: method === 'PUT' ? JSON.stringify(device) : undefined,
    })
    return { status: result.status, ...result.status === 200 && await result.json() }
  }, { method, registration, device, id })
  const first = await run('PUT')
  expect(first.status).toBe(200)
  expect((await run('PUT')).registration).toEqual(first.registration)
  device.enabled = false
  const replacement = await run('PUT')
  expect(replacement.registration).not.toEqual(first.registration)
  expect((await run('DELETE', first.registration)).status).toBe(204)
  expect((await run('GET')).enabled).toBe(false)
  // A muted installation must never queue a real delivery, even for the delayed test alert.
  expect(await page.evaluate(async () => {
    const info = await (await fetch('/pwa/session')).json()
    return (await fetch('/pwa/inbox?later=1', { method: 'POST', headers: { [info.header]: info.token } })).status
  })).toBe(204)
  const cookies = await context.cookies()
  await context.clearCookies()
  await page.reload()
  await page.locator('#start').click()
  await expect(page.locator('#status')).toHaveText('Synced')
  expect((await run('GET')).status).toBe(404)
  expect((await run('PUT')).status).toBe(409)
  await context.clearCookies()
  await context.addCookies(cookies)
  expect((await run('DELETE', replacement.registration)).status).toBe(204)
  expect((await run('GET')).status).toBe(404)
})

test('updating the worker preserves a saved draft and unrelated caches', async ({ page, link, browserName }) => {
  test.skip(browserName !== 'chromium', 'Deterministic worker activation and rollback test on Chromium')
  await start(page, link.origin)
  await page.evaluate(() => caches.open('another-app').then(cache => cache.put('/other', new Response('unrelated'))))
  await page.locator('#draft').fill('Before update')
  await page.locator('#save').click()
  await expect(page.locator('#status')).toHaveText('Saved on this device')
  for (const revision of [2, 1]) {
    link.revision = revision
    await page.evaluate(async () => { await (await navigator.serviceWorker.ready).update() })
    await expect(page.locator('#update')).toBeVisible()
    await Promise.all([page.waitForEvent('load'), page.locator('#update').click()])
    await expect(page.locator('#draft')).toHaveValue('Before update')
    const keys = await page.evaluate(() => caches.keys())
    expect(keys.filter(key => key.includes(':assets:'))).toEqual(['inertia:' + link.origin + '/:assets:release-' + revision])
    expect(keys).toContain('another-app')
  }
})

test('manual import needs review before a write', async ({ page, link }) => {
  await start(page, link.origin)
  await page.locator('#import').setInputFiles({ name: 'work.txt', mimeType: 'text/plain', buffer: Buffer.from('Review me') })
  await expect(page.locator('#status')).toContainText('Preview only')
  await expect(page.locator('#draft')).toHaveValue('Review me')
  expect(link.commits).toEqual([])
})

test('the editor keeps online use available without a worker', async ({ page }) => {
  await page.addInitScript(() => { Object.defineProperty(navigator, 'serviceWorker', { value: undefined }) })
  await page.goto(editor)
  await expect(page.locator('#ready')).toContainText('Offline launch unavailable')
  await page.locator('#start').click()
  await expect(page.locator('#status')).toHaveText('Synced')
})

test('a session service outage preserves the unexpired draft', async ({ page, link }) => {
  await start(page, link.origin)
  await page.locator('#draft').fill('Still here')
  await page.locator('#save').click()
  await expect(page.locator('#status')).toHaveText('Saved on this device')
  link.unavailable = true
  await page.reload()
  await expect(page.locator('#draft')).toHaveValue('Still here')
  link.unavailable = false
  await page.reload()
  await expect(page.locator('#draft')).toHaveValue('Still here')
})

test('evicting the shell removes the readiness claim and leaves recovery available', async ({ page, link }) => {
  await start(page, link.origin)
  await page.evaluate(async () => {
    for (const name of await caches.keys()) await (await caches.open(name)).delete('/pwa/field.html')
  })
  await page.reload()
  await expect(page.locator('#ready')).toContainText('Offline launch unavailable')
  link.down = true
  expect((await page.goto(link.origin + '/'))?.status()).toBe(503)
  await expect(page.getByText('Retry')).toBeVisible()
})

test('cold launch offline preserves a queued inspection through two browser restarts', async ({ browserName, link }) => {
  test.skip(browserName !== 'chromium', 'Uses a local persistent Chromium profile')
  const profile = await mkdtemp(join(tmpdir(), 'field-notes-'))
  const visit = async (run: (page: Page) => Promise<void>) => {
    const context = await chromium.launchPersistentContext(profile)
    try { await run(await context.newPage()) } finally { await context.close() }
  }
  try {
    await visit(async page => {
      await start(page, link.origin)
      link.down = true
      await page.locator('#draft').fill('Cold launch')
      await page.locator('#queue').click()
      await expect(page.locator('#status')).toHaveText('Pending')
    })
    await visit(async page => {
      await page.goto(link.origin + '/')
      await expect(page.locator('#draft')).toHaveValue('Cold launch')
      await expect(page.locator('#status')).toHaveText('Pending')
    })
    await visit(async page => {
      await page.goto(link.origin + editor)
      await expect(page.locator('#status')).toHaveText('Pending')
      link.down = false
      const start = Date.now()
      await page.locator('#sync').click()
      await expect(page.locator('#status')).toHaveText('Synced')
      await expect(page.locator('#server')).toContainText('Cold launch')
      console.log('Foreground recovery in ms', Date.now() - start)
      expect(new Set(link.commits).size).toBe(1)
    })
  } finally { await rm(profile, { recursive: true, force: true }) }
})
