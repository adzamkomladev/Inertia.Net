import test from 'node:test'
import assert from 'node:assert/strict'
import { router } from '@inertiajs/core'
import { liveReload } from '../dist/inertia-live-reload.js'
import { sse } from '../dist/inertia-sse.js'
import { signalr } from '../dist/inertia-signalr.js'

test('a late SignalR subscription cannot recover a feed or report a stale connection', async () => {
  const callbacks = {}
  const first = Promise.withResolvers()
  const pending = Promise.withResolvers()
  const connection = {
    state: 'Connected', start: async () => {}, invoke: async () => true, on() {},
    onreconnecting(fn) { callbacks.down = fn },
    onreconnected(fn) { callbacks.up = fn },
    onclose() {},
  }
  const { transport } = signalr({ url: 'http://localhost/live', configure: () => ({ build: () => connection }) })
  const states = []
  const off = transport.onStatusChange(value => { states.push(value); first.resolve() })
  const channel = { type: 'public', name: 'feed' }
  const unsubscribe = transport.subscribeToChannel(channel, () => {})
  let recoveries = 0
  const stop = transport.onRejoin(channel, () => recoveries++)
  await first.promise
  callbacks.down()
  connection.invoke = () => pending.promise
  const joining = callbacks.up()
  callbacks.down()
  pending.resolve(true)
  await joining
  assert.deepEqual(states, [true, false, false])
  assert.equal(recoveries, 0)
  await callbacks.up()
  assert.deepEqual(states, [true, false, false, true])
  assert.equal(recoveries, 1)
  stop()
  unsubscribe()
  off()
})

test('recover a feed once after a gap, coalesce bursts and preserve core status listeners', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] })
  const calls = []
  const events = {}
  t.mock.method(router, 'reload', options => calls.push(options))
  t.mock.method(router, 'on', (key, callback) => { events[key] = callback; return () => delete events[key] })
  let stream
  globalThis.EventSource = class extends EventTarget {
    static CLOSED = 2
    readyState = 0
    constructor(url) { super(); this.url = url; stream = this }
    close() {}
  }
  t.after(() => { delete globalThis.EventSource })
  const live = sse()
  const states = []
  live.transport.onStatusChange(v => states.push(v))
  const stopStatus = live.transport.onStatusChange(() => {})
  const stop = liveReload(live, { name: 'post', channel: { type: 'public', name: 'feed' } },
    { only: ['posts'], reset: ['posts'], maxWait: 400, reloadOnReconnect: true })
  await Promise.resolve()
  assert.equal(stream.url, '/inertia-live?channel=public%3Afeed')
  const emit = (event, data) => stream.dispatchEvent(new MessageEvent(event, { data: JSON.stringify(data) }))
  const connect = (resumed, refused = []) => emit('connected', { socketId: 'me', resumed, refused })
  const change = socketId => emit('inertia', { channel: 'public:feed', payload: { __inertia: { event: 'post', socketId } } })
  connect(false)
  stopStatus()
  stream.onerror()
  connect(true)
  change('me')
  stream.onerror()
  connect(false, ['public:feed'])
  t.mock.timers.tick(500)
  assert.equal(calls.length, 0)
  stream.onerror()
  connect(false)
  t.mock.timers.tick(250)
  assert.deepEqual(states, [true, false, true, false, true])
  assert.deepEqual(calls, [{ only: ['posts'], reset: ['posts'], preserveErrors: true }])
  change()
  t.mock.timers.tick(200)
  change()
  t.mock.timers.tick(200)
  assert.equal(calls.length, 2)
  events.start()
  change()
  t.mock.timers.tick(500)
  assert.equal(calls.length, 2)
  events.finish()
  assert.equal(calls.length, 3)
  change()
  stop()
  t.mock.timers.tick(500)
  assert.equal(calls.length, 3)
})

test('live reload spreads isolated events without moving the maximum wait', t => {
  t.mock.timers.enable({ apis: ['setTimeout'] })
  t.mock.method(Math, 'random', () => 0.5)
  let calls = 0, emit
  t.mock.method(router, 'reload', () => calls++)
  t.mock.method(router, 'on', () => () => {})
  const live = { transport: { subscribeToChannel(_, callback) { emit = callback; return () => {} } } }
  const stop = liveReload(live, { name: 'post', channel: { type: 'public', name: 'feed' } },
    { only: ['posts'], debounce: 100, jitter: 200, maxWait: 300 })
  emit({})
  t.mock.timers.tick(199)
  assert.equal(calls, 0)
  t.mock.timers.tick(1)
  assert.equal(calls, 1)
  emit({})
  t.mock.timers.tick(150)
  emit({})
  t.mock.timers.tick(150)
  assert.equal(calls, 2)
  stop()
})
