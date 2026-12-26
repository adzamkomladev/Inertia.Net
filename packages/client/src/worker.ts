import { collection } from './store.js'
import { scoped } from './api.js'

type Resource = { path: string; type: string }
type WorkerOptions = {
  revision: string; assets: Resource[]; shell: string; entries: string[]; recover?: string[]
  sync?: () => Promise<void>; periodic?: () => Promise<void>
}
const prefix = (base: string) => 'inertia:' + scoped(base, '') + ':'
const limit = 8 * 1024 * 1024

// Public static assets only. Require an exact MIME type, no cookies, no redirects and bounded decoded bytes.
async function download(base: string, asset: Resource, remaining: number) {
  const url = scoped(base, asset.path)
  const response = await fetch(url, { credentials: 'omit', cache: 'no-store', redirect: 'error' })
  const type = response.headers.get('content-type')?.split(';')[0]
  if (response.status !== 200 || response.url !== url || type !== asset.type || !response.body ||
      response.headers.has('X-Inertia') || /private|no-store/i.test(response.headers.get('cache-control') ?? '') ||
      Number(response.headers.get('content-length')) > remaining) throw new Error('Invalid public asset')
  const reader = response.body.getReader()
  const chunks: Uint8Array<ArrayBuffer>[] = []
  let size = 0
  for (;;) {
    const { value, done } = await reader.read()
    if (done) break
    size += value.byteLength
    if (size > remaining) { await reader.cancel(); throw new Error('Offline asset budget exceeded') }
    chunks.push(value.slice())
  }
  const headers = new Headers(response.headers)
  for (const name of ['content-length', 'content-encoding', 'vary']) headers.delete(name)
  headers.set('x-saved-at', new Date().toISOString())
  headers.set('x-saved-size', String(size))
  return { url, size, response: new Response(new Blob(chunks), { headers }) }
}

// Keep downloaded text with its metadata in one transaction. Cache Storage can lose a document
// between windows in a private WebKit session even when the worker still has its public assets.
type DocumentCopy = { url: string; saved: string; size: number; revision: string | null; text: string }
async function documents<T>(base: string, write: boolean, action: (rows: DocumentCopy[]) => T) {
  const store = await collection<DocumentCopy[]>(prefix(base) + 'documents', () => [])
  try { return await store.transaction(write, action) } finally { store.close() }
}
export function savedPublic(base: string) {
  return documents(base, false, rows => rows.map(({ url, saved, size, revision }) => ({ url, saved, size, revision })))
}
export function readPublic(base: string, path: string) {
  return documents(base, false, rows => rows.find(item => item.url === scoped(base, path))?.text)
}
export async function savePublic(base: string, path: string) {
  const { url, size, response } = await download(base, { path, type: 'text/plain' }, limit)
  const text = await response.text()
  await documents(base, true, rows => {
    const index = rows.findIndex(item => item.url === url)
    if (index >= 0) rows.splice(index, 1)
    if (rows.length >= 100 || rows.reduce((sum, item) => sum + item.size, size) > limit)
      throw new Error('Offline document budget exceeded')
    rows.push({ url, size, text, revision: response.headers.get('etag'), saved: new Date().toISOString() })
  })
}
export function removePublic(base: string, path: string) {
  return documents(base, true, rows => {
    const index = rows.findIndex(item => item.url === scoped(base, path))
    if (index >= 0) rows.splice(index, 1)
    return index >= 0
  })
}

export function installWorker(target: EventTarget & { readonly registration: ServiceWorkerRegistration }, options: WorkerOptions) {
  const worker = target as ServiceWorkerGlobalScope
  const base = worker.registration.scope
  const root = prefix(base) + 'assets:'
  const name = root + options.revision
  const shell = scoped(base, options.shell)
  const assets = new Set(options.assets.map(asset => scoped(base, asset.path)))
  const entries = new Set(options.entries.map(path => scoped(base, path)))
  const recovery = new Set(options.recover?.map(path => scoped(base, path)))
  if (!assets.has(shell) || options.assets.length > 100 || !options.revision) throw new Error('Invalid offline manifest')

  worker.addEventListener('install', event => event.waitUntil((async () => {
    let remaining = limit
    const complete = []
    for (const asset of options.assets) {
      const entry = await download(base, asset, remaining)
      remaining -= entry.size
      complete.push(entry)
    }
    const cache = await caches.open(name)
    for (const entry of complete) await cache.put(entry.url, entry.response)
  })()))
  worker.addEventListener('message', event => {
    if (event.data === 'inertia-activate') event.waitUntil(worker.skipWaiting())
  })
  worker.addEventListener('activate', event => event.waitUntil((async () => {
    for (const key of await caches.keys()) if (key.startsWith(root) && key !== name) await caches.delete(key)
    await worker.clients.claim()
  })()))

  worker.addEventListener('fetch', event => {
    const request = event.request
    if (request.method !== 'GET' || request.headers.has('X-Inertia') || request.headers.has('Range') ||
        !request.url.startsWith(base)) return
    const navigate = request.mode === 'navigate'
    const url = request.url
    if (assets.has(url) && url !== shell) {
      event.respondWith(caches.match(url, { cacheName: name }).then(hit => hit ?? fetch(request)))
    } else if (navigate && (entries.has(url) || recovery.has(url) || url === shell)) {
      event.respondWith(fetch(request).catch(async () => {
        if (!recovery.has(url)) {
          const saved = await caches.match(shell, { cacheName: name })
          if (saved) return saved
        }
        const safe = (value: string) => encodeURI(value).replaceAll('&', '&amp;')
        return new Response('<h1>Offline</h1><a href="' + safe(shell) + '">Open saved work</a> · <a href="' +
          safe(url) + '">Retry</a>', { status: 503, headers: { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' } })
      }))
    }
  })
  for (const [kind, callback] of [['sync', options.sync], ['periodicsync', options.periodic]] as const) {
    if (callback) worker.addEventListener(kind, event => {
      const task = event as ExtendableEvent & { tag: string }
      if (task.tag === 'inertia-' + kind) task.waitUntil(callback())
    })
  }
}
