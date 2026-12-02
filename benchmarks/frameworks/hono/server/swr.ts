// BENCH_TUNED=1: Hono's usual caching of a whole GET response, in the app's memory, served stale while it refreshes in the background.
// Hono's own `cache` middleware stores in the Cache API (Workers/Deno/Bun), which Node doesn't have, so this is the small Node equivalent.
// shortcut: a Map capped at MAX entries (oldest dropped), one process only; use a shared store if the app ever runs as a cluster.
import type { MiddlewareHandler } from 'hono'

type Entry = { status: number; headers: [string, string][]; body: ArrayBuffer; at: number; refreshing?: boolean }
const MAX = 500
const BYPASS = 'x-bench-refresh'
// The request headers the adapter's responses depend on: X-Inertia (page object or HTML; its Vary) and the partial-reload headers.
const VARY = ['x-inertia', 'x-inertia-partial-component', 'x-inertia-partial-data', 'x-inertia-partial-except', 'x-inertia-reset', 'x-inertia-error-bag']

const keyOf = (req: Request) => {
  const u = new URL(req.url)
  return [req.method, u.pathname, u.search, ...VARY.map((h) => req.headers.get(h) ?? '')].join('|')
}

/** ttl(path) is the seconds a GET path stays fresh, or 0 for never cached (compute, anything else). */
export function swr(fetchSelf: (r: Request) => Promise<Response>, ttl: (path: string) => number): MiddlewareHandler {
  const store = new Map<string, Entry>()
  const reply = (e: Entry, state: string) => {
    const res = new Response(e.body.slice(0), { status: e.status, headers: e.headers })
    res.headers.set('X-Bench-Cache', state)
    return res
  }
  const refresh = async (req: Request, key: string, e: Entry | undefined) => {
    if (e) e.refreshing = true
    try {
      const headers = new Headers(req.headers)
      headers.set(BYPASS, '1')
      const res = await fetchSelf(new Request(req.url, { headers }))
      if (res.status === 200 && !res.headers.has('set-cookie')) {
        store.delete(key)
        store.set(key, { status: 200, headers: [...res.headers], body: await res.arrayBuffer(), at: Date.now() })
        if (store.size > MAX) store.delete(store.keys().next().value!)
      } else if (e) e.refreshing = false
    } catch {
      if (e) e.refreshing = false
    }
  }
  return async (c, next) => {
    const seconds = c.req.method === 'GET' && !c.req.header(BYPASS) ? ttl(c.req.path) : 0
    if (!seconds) return next()
    const key = keyOf(c.req.raw)
    const hit = store.get(key)
    if (hit) {
      if (Date.now() - hit.at >= seconds * 1000 && !hit.refreshing) void refresh(c.req.raw, key, hit)
      return reply(hit, Date.now() - hit.at >= seconds * 1000 ? 'STALE' : 'HIT')
    }
    await next()
    // A miss stores what the app just answered (a 200 without a cookie, such as the session's flash).
    if (c.res.status === 200 && !c.res.headers.has('set-cookie')) {
      const copy = c.res.clone()
      store.set(key, { status: 200, headers: [...copy.headers], body: await copy.arrayBuffer(), at: Date.now() })
      if (store.size > MAX) store.delete(store.keys().next().value!)
    }
    c.res.headers.set('X-Bench-Cache', 'MISS')
  }
}
