// The client side of SkipUnchanged(), SendChangedRows() and o.FetchDeferredPropsEarly in Inertia.Net: call setupInertiaProps() once, before
// createInertiaApp(). It tells the server which prop values this page holds, and puts back what the server leaves out, so pages receive
// complete props. Unchanged values are given back as the same object: treat props as read-only, as Inertia itself expects.
import { http } from '@inertiajs/core'
import type { HttpRequestConfig, HttpResponse } from '@inertiajs/core'

type Held = { tag: string; value: unknown }

/** Runs of rows: `count` rows of the old list from `start`, or the next `count` sent rows when `start` is -1. */
type Changes = { from: number[]; rows: unknown[] }

declare global {
  interface Window {
    /** The deferred props that the page's inline script has already requested, by their comma-separated names. */
    __inertiaEarly?: { url: string; groups: Record<string, Promise<HttpResponse | null>> }
  }
}

export function setupInertiaProps(): void {
  if (typeof window === 'undefined') return
  const client = http.getClient()
  const held = new Map<string, Held>()

  http.setClient({
    async request(config) {
      if (!config.headers?.['X-Inertia']) return client.request(config)
      const early = await takeEarly(config)
      if (early) return restore(await http.processResponse(early), new Map(), held)

      // Responses can arrive in another order than their requests: each one is read against the values its own request named.
      const sent = new Map(held)
      const tags = [...sent].map(([name, { tag }]) => `${name}=${tag}`).join(',')
      const response = await client.request({ ...config, headers: { ...config.headers, 'X-Inertia-Held-Props': tags || 'none' } })
      if (!config.headers['X-Inertia-Partial-Component']) held.clear() // another page
      return restore(response, sent, held)
    },
  })
}

function restore(response: HttpResponse, sent: Map<string, Held>, held: Map<string, Held>): HttpResponse {
  const header = response.headers['x-inertia-prop-tags']
  if (!header) return response
  const page = JSON.parse(response.data) as { props: Record<string, unknown> }
  for (const entry of header.split(',')) {
    const [name, tags] = entry.split('=')
    const [tag, base] = tags.split(':')
    if (base) page.props[name] = applyChanges(sent.get(name)!.value as unknown[], page.props[name] as Changes)
    else if (!Object.hasOwn(page.props, name)) page.props[name] = sent.get(name)!.value
    held.set(name, { tag, value: page.props[name] })
  }
  return { ...response, data: page as unknown as string } // Inertia takes a parsed page as it is
}

function applyChanges(old: unknown[], { from, rows }: Changes): unknown[] {
  const list: unknown[] = []
  let next = 0
  for (let i = 0; i < from.length; i += 2) {
    const [start, count] = [from[i], from[i + 1]]
    for (let n = 0; n < count; n++) list.push(start < 0 ? rows[next++] : old[start + n])
  }
  return list
}

// The early response for this request. Any other Inertia request drops the ones that are left: they could be older than its answer.
async function takeEarly(config: HttpRequestConfig): Promise<HttpResponse | null> {
  const early = window.__inertiaEarly
  if (!early) return null
  const names = String(config.headers?.['X-Inertia-Partial-Data'] ?? '')
  const response = early.groups[names]
  if (!response || config.method !== 'get' || config.url !== early.url) {
    delete window.__inertiaEarly
    return null
  }
  delete early.groups[names]
  const { signal } = config
  const cancelled = new Promise<null>((resolve) => signal?.addEventListener('abort', () => resolve(null), { once: true }))
  const answer = await Promise.race([response, cancelled]) // cancelled or failed: the normal request reports it
  return answer?.status === 200 && answer.headers['x-inertia'] ? answer : null
}
