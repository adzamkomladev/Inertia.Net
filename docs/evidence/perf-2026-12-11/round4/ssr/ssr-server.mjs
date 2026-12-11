// Inertia.Net's SSR server: a drop-in for the default export of @inertiajs/core/server (createServer(render, options)).
// vite.config.ts aliases '@inertiajs/<framework>/server' to this file for `vite build --ssr` only, so the @inertiajs/vite
// bootstrap (and dev mode, which renders through the Vite dev server's /__inertia_ssr and never calls createServer) are unchanged.
// If the alias stops applying, the bundle runs the stock server and Inertia.Net reads its JSON as before.
//
// Same contract as the stock server: GET /health, /shutdown, POST /render, JSON 404 and error bodies, the
// "Inertia SSR server started." line, $bigint revival (parsePage). Differences:
//  - /render answers with the embedded engines' framing (0x00, u32 LE head length, head lines joined with \n, body), one
//    Content-Length write, instead of JSON.stringify({head, body}) (which .NET then unescapes);
//  - the page's <script data-page> JSON is the request's own bytes when the framework serialized the page unchanged
//    (INERTIA_SSR_PAGE_PASSTHROUGH=0 turns it off);
//  - keep-alive outlives .NET's 1-minute idle pool, so a pooled connection is never closed under a request;
//  - INERTIA_SSR_THREADS=n renders on n threads of one process (SO_REUSEPORT on one port) instead of cluster mode;
//  - INERTIA_SSR_PORT overrides the port baked into the bundle, so NodeProcess.Instances > 1 works.
import { createServer as createHttpServer } from 'node:http'
import { isMainThread, parentPort, Worker } from 'node:worker_threads'
import { parsePage } from '@inertiajs/core/json'
import { classifySSRError, formatConsoleError } from '@inertiajs/core/ssrErrors'

const PAGE = '__inertia_net_page__'
const PAGE_JSON = `>"${PAGE}"</script>` // what buildSSRBody writes for a page whose toJSON returns PAGE
const json = (response, status, value) => {
  response.writeHead(status, { 'Content-Type': 'application/json', Server: 'Inertia.js SSR' })
  response.end(JSON.stringify(value))
}

export default function createServer(render, options) {
  const opts = typeof options === 'number' ? { port: options } : (options ?? {})
  const port = Number(process.env.INERTIA_SSR_PORT ?? opts.port ?? 13714)
  const host = opts.host ?? '127.0.0.1'
  const formatErrors = opts.formatErrors ?? true
  const threads = Number(process.env.INERTIA_SSR_THREADS ?? 1)
  const passthrough = process.env.INERTIA_SSR_PAGE_PASSTHROUGH !== '0'
  const exit = () => (isMainThread ? process.exit() : parentPort.postMessage('shutdown'))

  const handleRender = async (request, response) => {
    const chunks = []
    for await (const chunk of request) chunks.push(chunk)
    const bytes = chunks.length === 1 ? chunks[0] : Buffer.concat(chunks)
    let page
    try {
      page = parsePage(bytes.toString('utf8'))
    } catch (e) {
      return json(response, 400, { error: `Invalid page object: ${e.message}` })
    }
    // buildSSRBody serializes the page into <script data-page>; .NET's bytes are already HTML-safe JSON of the same page, so the
    // page serializes as a marker that is swapped for the request bytes. A framework that copies the page serializes it in full.
    if (passthrough && page !== null && typeof page === 'object') Object.defineProperty(page, 'toJSON', { value: () => PAGE })
    const originalWarn = console.warn
    if (formatErrors) console.warn = () => {}
    let result
    try {
      result = await render(page)
    } catch (error) {
      if (!formatErrors) throw error
      const classified = classifySSRError(error, page?.component, page?.url)
      console.error(formatConsoleError(classified))
      return json(response, 500, classified)
    } finally {
      console.warn = originalWarn
    }
    const head = result.head.join('\n')
    const body = result.body
    const at = passthrough ? body.indexOf(PAGE_JSON) : -1
    const before = at < 0 ? body : body.slice(0, at + 1)
    const after = at < 0 ? '' : body.slice(at + PAGE_JSON.length - '</script>'.length)
    const headLength = Buffer.byteLength(head)
    const prefix = Buffer.allocUnsafe(5)
    prefix[0] = 0
    prefix.writeUInt32LE(headLength, 1)
    response.setHeader('Content-Type', 'application/octet-stream')
    response.setHeader('Content-Length', 5 + headLength + Buffer.byteLength(before) + (at < 0 ? 0 : bytes.length + Buffer.byteLength(after)))
    response.cork()
    response.write(prefix)
    response.write(head)
    if (at < 0) return response.end(before)
    response.write(before)
    response.write(bytes)
    response.end(after)
  }

  const server = createHttpServer(async (request, response) => {
    if (request.url === '/render') return handleRender(request, response)
    if (request.url === '/health') return json(response, 200, { status: 'OK', timestamp: Date.now() })
    if (request.url === '/shutdown') {
      response.on('finish', exit)
      return json(response, 200, { status: 'OK' })
    }
    json(response, 404, { status: 'NOT_FOUND', timestamp: Date.now() })
  })
  // Longer than SocketsHttpHandler's 1-minute PooledConnectionIdleTimeout: .NET closes idle connections first.
  server.keepAliveTimeout = 65_000
  server.listen({ port, host, reusePort: threads > 1 }, () => {
    if (isMainThread) console.log('Inertia SSR server started.')
  })

  if (isMainThread && threads > 1) {
    // Each thread loads the bundle again (its own isolate) and listens on the same port; the kernel spreads connections.
    for (let i = 1; i < threads; i++) {
      new Worker(process.argv[1]).on('message', (message) => message === 'shutdown' && process.exit()).on('error', (error) => {
        console.error(error)
        process.exit(1)
      })
    }
  }
  return render
}
