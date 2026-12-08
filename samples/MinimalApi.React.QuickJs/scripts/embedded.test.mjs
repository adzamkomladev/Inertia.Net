import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { copyFile, mkdir, mkdtemp, readFile, rm } from 'node:fs/promises'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import { createContext, runInContext } from 'node:vm'
import { registerEmbeddedRender } from '../../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-runtime.ts'

const bundle = new URL('../ssr/embedded.js', import.meta.url)
const adapter = new URL('../../../src/Inertia.Net.Templates/content/quickjs/common/ssr-embedded.mjs', import.meta.url)

const page = {
  component: 'Users/Index',
  props: {
    errors: {},
    appName: 'Inertia.Net QuickJS sample',
    users: [{ id: { $bigint: '9007199254740993' }, name: 'Ada Lovelace', email: 'ada@example.com' }],
  },
  url: '/users',
  version: '',
  preserveBigIntegers: true,
}

test('the shared helper revives BigInt markers only on opted-in pages', async () => {
  const props = { list: [{ $bigint: '-9007199254740993' }], keep: { $bigint: '20', note: 'ordinary object' } }
  const flash = { other: { $bigint: '90071992547409931314' }, malformed: { $bigint: 'abc' } }
  registerEmbeddedRender((value) => ({
    head: [],
    body: [typeof value.props.list[0], String(value.props.list[0]), String(value.props.keep), typeof value.flash.other,
      String(value.flash.other)].join(' '),
  }))

  const marker = JSON.stringify({ props, flash })
  assert.equal(JSON.parse(await globalThis.renderInertiaPage(marker)).body, 'object [object Object] [object Object] object [object Object]')
  const optedIn = JSON.stringify({ props, flash: { other: flash.other }, preserveBigIntegers: true })
  assert.equal(JSON.parse(await globalThis.renderInertiaPage(optedIn)).body, 'bigint -9007199254740993 20 bigint 90071992547409931314')
  await assert.rejects(globalThis.renderInertiaPage(JSON.stringify({ props, flash, preserveBigIntegers: true })), { name: 'InertiaPageError' })
  await assert.rejects(globalThis.renderInertiaPage('[]'), { name: 'InertiaPageError' })
})

test('the built bundle renders with browser globals absent and with the Node sidecar', { timeout: 30_000 }, async (t) => {
  const context = createContext({ pageJson: JSON.stringify(page) })
  runInContext(await readFile(bundle, 'utf8'), context, { filename: 'embedded.js' })
  assert.equal(runInContext("new URL('/users?q=1', 'https://example.test').searchParams.get('q')", context), '1')
  assert.equal(runInContext("atob(btoa('testÿ'))", context), 'testÿ')
  assert.equal(runInContext('structuredClone({ value: new Uint8Array([42]) }).value[0]', context), 42)
  assert.equal(await runInContext('new Promise(resolve => queueMicrotask(() => resolve(42)))', context), 42)
  assert.throws(() => runInContext('new FormData()', context), /requires? browser or Node SSR APIs/)
  const embedded = JSON.parse(await runInContext('renderInertiaPage(pageJson)', context))
  assert.match(embedded.body, /data-user-id="9007199254740993" data-user-id-type="bigint"/)
  assert.match(embedded.body, /"\$bigint":"9007199254740993"/)

  const directory = await mkdtemp(join(tmpdir(), 'inertia-embedded-'))
  t.after(() => rm(directory, { recursive: true, force: true }))
  const script = join(directory, 'ssr-embedded.mjs')
  await mkdir(join(directory, 'ssr'))
  await copyFile(bundle, join(directory, 'ssr', 'embedded.js'))
  await copyFile(adapter, script)

  const listener = createServer()
  listener.listen(0, '127.0.0.1')
  await once(listener, 'listening')
  const { port } = listener.address()
  await new Promise((resolve, reject) => listener.close((error) => error ? reject(error) : resolve()))

  const child = spawn(process.execPath, [script], {
    stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...process.env, INERTIA_SSR_PORT: String(port), INERTIA_SSR_MAX_PAGE_BYTES: '2048' },
    // The bridge locates its bundle relative to the script, even from another working directory.
    cwd: tmpdir(),
  })
  const closed = once(child, 'close')
  let stdout = ''
  let stderr = ''
  child.stdout.setEncoding('utf8').on('data', (data) => { stdout += data })
  child.stderr.setEncoding('utf8').on('data', (data) => { stderr += data })
  t.after(async () => {
    child.kill()
    await closed
  })
  const deadline = Date.now() + 10_000
  while (!stdout.includes('Inertia SSR server started.') && child.exitCode === null && Date.now() < deadline) {
    await new Promise(resolve => setTimeout(resolve, 25))
  }
  assert.match(stdout, /Inertia SSR server started\./, stderr)

  const endpoint = `http://127.0.0.1:${port}`
  const post = (path, body, init = {}) => fetch(`${endpoint}${path}`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body, signal: AbortSignal.timeout(5000), ...init,
  })
  assert.equal((await fetch(`${endpoint}/health`, { signal: AbortSignal.timeout(5000) })).status, 200)
  const response = await post('/render', JSON.stringify(page))
  assert.equal(response.status, 200)
  assert.deepEqual(await response.json(), embedded)
  assert.equal((await post('/render', '{')).status, 400)
  assert.equal((await post('/render', JSON.stringify({ ...page, component: 'Missing' }))).status, 500)
  assert.equal((await post('/render', ' '.repeat(2049))).status, 413)
  const stream = new ReadableStream({
    start(controller) {
      controller.enqueue(new Uint8Array(2049))
      controller.close()
    },
  })
  assert.equal((await post('/render', stream, { duplex: 'half' })).status, 413)
  assert.equal((await post('/shutdown', '{}')).status, 200)
  assert.equal((await closed)[0], 0, stderr)
})
