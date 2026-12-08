import { readFileSync } from 'node:fs'
import { runInThisContext } from 'node:vm'

runInThisContext(readFileSync(process.env.BENCH_BUNDLE, 'utf8'))
Bun.serve({
  hostname: '127.0.0.1',
  ...(process.env.BENCH_NORMAL_HEALTH === '1' && process.env.BENCH_BUN_LONG_IDLE !== '1'
    ? {}
    : { idleTimeout: 60 }),
  port: Number(process.env.INERTIA_SSR_PORT),
  async fetch(request) {
    const path = new URL(request.url).pathname
    if (path === '/health') return new Response('ok')
    if (path === '/shutdown') {
      setTimeout(() => process.exit(0), 10)
      return new Response('ok')
    }
    if (path !== '/render' || request.method !== 'POST') return new Response(null, { status: 404 })
    const result = await globalThis.renderInertiaPage(await request.text())
    return new Response(result, { headers: { 'Content-Type': 'application/json' } })
  },
})
console.log('fixture ready')
