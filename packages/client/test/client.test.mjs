import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { capabilities, installWorker, share, updates } from '@inertia-dotnet/client/pwa'
import { createPush, installPush, pushPermission } from '@inertia-dotnet/client/push'

const origin = 'https://app.example'
globalThis.location = { origin }
const scope = origin + '/field/'

test('imports are safe before browser startup and starter helpers match the client', async () => {
  for (const name of ['props', 'live-reload', 'sse', 'signalr']) {
    await import('@inertia-dotnet/client/' + name)
    const file = 'inertia-' + name + '.ts'
    const original = new URL('../../../src/Inertia.Net.Templates/content/common/ClientApp/lib/' + file, import.meta.url)
    assert.equal(await readFile(original, 'utf8'), await readFile(new URL('../src/' + file, import.meta.url), 'utf8'))
  }
  assert.equal(pushPermission(), 'unsupported')
  assert.equal(capabilities().worker, false)
  assert.equal(await share.send({ text: 'manual' }), 'manual')
})

test('worker registration and notification targets stay inside the app', () => {
  const worker = { registration: { scope } }
  for (const path of ['https://other.invalid/', '//other.invalid/', '../other', '/field/../other', '%2foutside']) {
    assert.throws(() => installPush(worker, { inbox: path }), /in-scope/)
    assert.throws(() => installWorker(worker, { assets: [], shell: path }), /in-scope/)
  }
})

test('unknown notifications stay visible and click routing ignores payload URLs', async () => {
  const handlers = {}
  let shown, opened, focused, hint
  const windows = []
  installPush({
    registration: { scope, showNotification: async title => { shown = title } },
    clients: { matchAll: async () => windows, openWindow: async url => { opened = url } },
    addEventListener: (type, callback) => { handlers[type] = callback },
  })
  let done
  const event = { waitUntil: promise => { done = promise }, notification: { tag: 'inertia:inbox', close() {} } }
  handlers.push({ ...event, data: { json() { throw new SyntaxError() } } })
  await done
  assert.equal(shown, 'New activity')
  windows.push({ url: scope + 'inbox', postMessage(message) { hint = message.type } })
  handlers.push({ ...event, data: { json: () => ({ v: 1, kind: 'inbox', url: 'https://other.invalid/' }) } })
  await done
  assert.equal(shown, 'Inbox updated')
  assert.equal(hint, 'inertia:inbox')
  windows.pop()
  hint = undefined
  windows.push({ url: scope + 'dirty', focus() { assert.fail() } })
  handlers.notificationclick(event)
  await done
  assert.equal(opened, scope + 'inbox')
  windows.push({ url: opened, focus() { focused = true }, postMessage(message) { hint = message.type } })
  handlers.notificationclick(event)
  await done
  assert.equal(focused, true)
  assert.equal(hint, 'inertia:inbox')
})

test('enrollment requires approval and a matching session. Disable revokes before browser removal', async t => {
  const calls = []
  const publicKey = 'BAEC'
  const auth = { header: 'X-CSRF', token: 'fresh', keyId: 'v1', publicKey, partition: 'account' }
  let sub, active
  globalThis.isSecureContext = true
  globalThis.localStorage = { getItem: () => 'device', setItem() {} }
  Object.defineProperty(navigator, 'serviceWorker', { value: {} })
  globalThis.PushManager = class {}
  globalThis.Notification = { permission: 'denied' }
  t.mock.method(globalThis, 'fetch', async (url, init) => {
    assert.equal(init.redirect, 'error')
    if (url.endsWith('session')) return Response.json(auth)
    if (!init.method) return active ? Response.json(active) : new Response(null, { status: 404 })
    assert.equal(init.headers['X-CSRF'], 'fresh')
    calls.push(init.method)
    if (init.method === 'DELETE') {
      assert.equal(init.headers['X-Registration-Id'], 'first')
      active = undefined
      return new Response(null, { status: 204 })
    }
    active = { registration: 'first', keyId: 'v1', enabled: JSON.parse(init.body).enabled }
    return Response.json(active)
  })
  const push = createPush({ ...auth, registration: { scope, getNotifications: async () => [], pushManager: {
    getSubscription: async () => sub,
    subscribe: async options => {
      assert.ok(options.userVisibleOnly)
      sub = { options, endpoint: 'https://web.push.apple.com/test', toJSON: () => ({ keys: {} }),
        unsubscribe: async () => { calls.push('remove'); return true } }
      return sub
    },
  } } })
  await assert.rejects(push.enable(), /not permitted/)
  Notification.permission = 'granted'
  assert.equal(await push.enable(), 'first')
  await push.preference(false)
  assert.equal(await push.reconcile(), 'muted')
  auth.partition = 'other'
  await assert.rejects(push.disable(), /403/)
  auth.partition = 'account'
  await push.disable()
  assert.deepEqual(calls, ['PUT', 'PUT', 'DELETE', 'remove'])
})

test('reconciliation shares reads and a delayed refresh cannot undo a mute or revocation', async t => {
  const auth = { header: 'X-CSRF', token: 'fresh', keyId: 'v1', publicKey: 'BAEC', partition: 'account' }
  const sub = { options: { applicationServerKey: Uint8Array.of(4, 1, 2).buffer },
    endpoint: 'https://web.push.apple.com/test', toJSON: () => ({ keys: { p256dh: 'public', auth: 'secret' } }) }
  const registration = { scope, pushManager: { getSubscription: async () => sub } }
  const push = createPush({ ...auth, registration })
  let current = { registration: 'first', enabled: true, keyId: 'v1', canRefresh: true,
    fingerprint: Buffer.from(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(sub.endpoint + '\npublic\nsecret'))).toString('base64') }
  let reads = 0, writes = 0
  t.mock.method(globalThis, 'fetch', async (url, init) => {
    if (url.endsWith('session')) return Response.json(auth)
    if (!init.method) {
      reads++
      return current ? Response.json(current, { headers: { ETag: '"' + current.registration + '"' } }) : new Response(null, { status: 404 })
    }
    writes++
    assert.ok(url.endsWith('/refresh'))
    assert.equal(init.headers['If-Match'], '"' + current.registration + '"')
    current = writes === 1 ? { ...current, registration: 'muted', enabled: false } : undefined
    return new Response(null, { status: 412 })
  })
  assert.deepEqual(await Promise.all([push.reconcile(), push.reconcile(), createPush({ ...auth, registration }).reconcile()]),
    ['enabled', 'enabled', 'enabled'])
  assert.deepEqual([reads, writes], [1, 0])
  sub.endpoint += '-rotated'
  assert.equal(await push.reconcile(), 'muted')
  assert.equal(await push.reconcile(), 'disabled')
  assert.equal(writes, 2)
})

test('file previews require plain text and optional platform APIs degrade on unsupported engines', async () => {
  const { platform } = await import('@inertia-dotnet/client/pwa')
  assert.equal(await platform.periodic({}, true), false)
  assert.equal(await platform.index({}, 'manual'), false)
  assert.equal(platform.onLaunch(() => {}, () => {}), false)
  assert.equal(await platform.textPreview(new File(['draft'], 'draft.txt')), 'draft')
  await assert.rejects(platform.textPreview(new File(['x'], 'bad.txt', { type: 'text/html' })))
  await assert.rejects(platform.textPreview(new File(['large'], 'data.txt'), 4))
  const calls = []
  const registration = { scope, periodicSync: { register: async tag => calls.push(tag), unregister: async tag => calls.push(tag) } }
  assert.equal(await platform.periodic(registration, true), true)
  assert.equal(await platform.periodic(registration, false), true)
  assert.deepEqual(calls, ['inertia-periodicsync', 'inertia-periodicsync'])
})

test('first install is not an update and an actual waiting replacement can be activated', () => {
  const registration = new EventTarget()
  const messages = []
  registration.waiting = { postMessage: value => messages.push(value) }
  let activate
  const stop = updates(registration, action => { activate = action })
  assert.equal(activate, undefined)
  registration.active = {}
  registration.installing = new EventTarget()
  registration.dispatchEvent(new Event('updatefound'))
  registration.installing.dispatchEvent(new Event('statechange'))
  activate()
  assert.deepEqual(messages, ['inertia-activate'])
  stop()
})

test('the offline manifest limits actual downloads, including repeated paths', () => {
  const worker = { registration: { scope }, addEventListener() {} }
  const asset = { path: 'offline', type: 'text/html' }
  const install = count => installWorker(worker, { assets: Array(count).fill(asset), shell: 'offline', entries: [], revision: 'v1' })
  install(100)
  assert.throws(() => install(101), /Invalid offline manifest/)
})
