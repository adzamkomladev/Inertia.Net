import { readFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { fileURLToPath } from 'node:url'
import { runInThisContext } from 'node:vm'

const bundle = fileURLToPath(new URL('./ssr/embedded.js', import.meta.url))
const port = Number(process.env.INERTIA_SSR_PORT ?? 13714)
const maxPageBytes = Number(process.env.INERTIA_SSR_MAX_PAGE_BYTES ?? 2 * 1024 * 1024)

if (!Number.isInteger(port) || port < 1 || port > 65535) {
  throw new RangeError('INERTIA_SSR_PORT must be a port from 1 to 65535.')
}

if (!Number.isSafeInteger(maxPageBytes) || maxPageBytes < 1) {
  throw new RangeError('INERTIA_SSR_MAX_PAGE_BYTES must be a positive integer.')
}

// Run the same trusted classic script that the embedded engine loads.
runInThisContext(readFileSync(bundle, 'utf8'), { filename: bundle })
const render = globalThis.renderInertiaPage
if (typeof render !== 'function') throw new TypeError('The SSR bundle must register renderInertiaPage.')

function json(response, status, value) {
  response.writeHead(status, { 'Content-Type': 'application/json' })
  response.end(JSON.stringify(value))
}

function tooLarge(response) {
  response.setHeader('Connection', 'close')
  json(response, 413, { error: 'The page JSON exceeds the SSR request limit.' })
}

const server = createServer(async (request, response) => {
  if (request.method === 'GET' && request.url === '/health') return json(response, 200, { status: 'OK' })
  if (request.method !== 'POST' || (request.url !== '/render' && request.url !== '/shutdown')) {
    return json(response, 404, { error: 'Not found.' })
  }
  if (request.headers['content-type']?.split(';', 1)[0].trim().toLowerCase() !== 'application/json') {
    return json(response, 415, { error: 'Expected application/json.' })
  }
  if (request.url === '/shutdown') {
    response.setHeader('Connection', 'close')
    json(response, 200, { status: 'OK' })
    server.close()
    return
  }
  if (Number(request.headers['content-length']) > maxPageBytes) return tooLarge(response)

  try {
    let length = 0
    const chunks = []
    for await (const chunk of request.iterator({ destroyOnReturn: false })) {
      length += chunk.length
      if (length > maxPageBytes) return tooLarge(response)
      chunks.push(chunk)
    }
    const bytes = chunks.length === 1 ? chunks[0] : Buffer.concat(chunks, length)
    let page
    try {
      page = new TextDecoder('utf-8', { fatal: true }).decode(bytes)
    } catch {
      return json(response, 400, { error: 'Expected a UTF-8 page JSON object.' })
    }
    const output = await render(page)
    // Bundles return the {head, body} object, or (before 1.13.3) its JSON text.
    const text = typeof output === 'string' ? output : JSON.stringify(output)
    if (typeof text !== 'string') throw new TypeError('The renderer must return a {head, body} object or its JSON text.')
    response.writeHead(200, { 'Content-Type': 'application/json' })
    response.end(text)
  } catch (error) {
    if (request.aborted || response.destroyed) return
    if (error?.name === 'InertiaPageError') return json(response, 400, { error: 'Expected a page JSON object.' })
    json(response, 500, { type: 'render', error: 'The embedded SSR bundle could not render the page.' })
  }
})

server.listen(port, '127.0.0.1', () => console.log('Inertia SSR server started.'))
