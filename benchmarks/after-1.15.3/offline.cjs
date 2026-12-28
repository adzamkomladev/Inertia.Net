// Run from the repository root with the client built and tests/e2e dependencies installed.
const { chromium, firefox, webkit } = require(process.cwd() + '/tests/e2e/node_modules/playwright')
const { readFileSync } = require('node:fs')

async function measure(page, count, delay) {
  await page.route('http://localhost:38977/**', route => {
    const path = new URL(route.request().url()).pathname
    if (path === '/') return route.fulfill({ contentType: 'text/html', body: '<p>Ready</p>' })
    if (!/^\/[\w.-]+\.js$/.test(path)) return route.abort()
    return route.fulfill({ contentType: 'text/javascript', body: readFileSync('packages/client/dist' + path) })
  })
  await page.goto('http://localhost:38977/')
  return page.evaluate(async ({ count, delay, returnSnapshot }) => {
    const { openWorkspace } = await import('/workspace.js')
    const work = await openWorkspace({
      base: '/', view: 'notes', partition: 'test', writable: true, respectPartitionRetryAfter: true, returnSnapshot,
    })
    let sessions = 0, writes = 0, reads = 0, indexWrites = 0, entries = 0, timed = false
    const receipts = new Set()
    window.fetch = async (url, init) => {
      if (timed && delay) await new Promise(resolve => setTimeout(resolve, delay))
      if (url.endsWith('/session')) {
        sessions++
        return Response.json({ partition: 'test', token: 'fresh', header: 'X-Token' })
      }
      if (init.method === 'PUT') {
        const id = init.headers['X-Operation-Id']
        if (!id || init.headers['If-Match'] !== '"1"' || init.headers['X-Token'] !== 'fresh') throw Error('Bad command')
        writes++
        receipts.add(id)
        if (init.headers.Prefer === 'return=representation') {
          return Response.json({ schema: 1, revision: '"2"', data: { text: 'x'.repeat(4096) } },
            { headers: { 'X-Operation-Id': id, 'Preference-Applied': 'return=representation' } })
        }
        return new Response(null, { status: 204, headers: { 'X-Operation-Id': id } })
      }
      if (timed) reads++
      return Response.json({ text: 'x'.repeat(4096) }, { headers: { ETag: timed ? '"2"' : '"1"' } })
    }
    for (let i = 0; i < count; i++) await work.enqueue(await work.refresh('key' + i), { text: 'new' })
    const { put } = IDBObjectStore.prototype
    IDBObjectStore.prototype.put = function (...args) {
      if (Array.isArray(args[0]?.entries)) {
        indexWrites++
        entries += args[0].entries.length
      }
      return put.apply(this, args)
    }
    timed = true
    const start = performance.now()
    await work.flush(false)
    const elapsed = Math.round(performance.now() - start)
    const rows = await work.list()
    if (rows.length !== count || receipts.size !== count ||
        rows.some(x => x.pending || x.refreshPending || x.etag !== '"2"')) throw Error('Incomplete flush')
    work.close()
    return [sessions, writes, reads, indexWrites, entries, elapsed]
  }, { count, delay, returnSnapshot: process.env.SYNC_SNAPSHOT === '1' })
}

async function run() {
  console.log('browser,version,round,edits,delay_ms,sessions,puts,projection_gets,index_puts,index_entries,elapsed_ms')
  for (const engine of [chromium, firefox, webkit]) {
    const browser = await engine.launch()
    try {
      for (let round = 1; round <= 3; round++) {
        for (const [count, delay] of [[20, 0], [20, 25], [100, 0]]) {
          const page = await browser.newPage()
          const data = await measure(page, count, delay)
          console.log([engine.name(), browser.version(), round, count, delay, ...data].join(','))
          await page.close()
        }
      }
    } finally { await browser.close() }
  }
}

run().catch(error => { console.error(error); process.exitCode = 1 })
