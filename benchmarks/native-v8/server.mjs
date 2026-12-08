import { createServer } from 'node:http'
import { readFileSync } from 'node:fs'
import { runInThisContext } from 'node:vm'

runInThisContext(readFileSync(process.env.BENCH_BUNDLE, 'utf8'))
createServer(async (req, res) => {
  if (req.url === '/health') return res.end('ok')
  if (req.url === '/shutdown') {
    res.end('ok', () => process.exit(0))
    return
  }
  if (req.url !== '/render' || req.method !== 'POST') return res.writeHead(404).end()
  try {
    req.setEncoding('utf8')
    let page = ''
    for await (const chunk of req) page += chunk
    const result = await globalThis.renderInertiaPage(page)
    res.setHeader('Content-Type', 'application/json')
    res.end(result)
  } catch (error) {
    console.error(error)
    res.writeHead(500).end()
  }
}).listen(Number(process.env.INERTIA_SSR_PORT), '127.0.0.1', () => console.log('fixture ready'))
