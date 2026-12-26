// Call once before createInertiaApp. Held values are shared with the page, so treat props as read-only.
import { http } from '@inertiajs/core'
import type { HttpRequestConfig, HttpResponse } from '@inertiajs/core'

type Held = { tag: string; value: unknown; bytes: number }
type Changes = { from: number[]; rows: unknown[] }
type Early = {
  url: string
  component: string
  version: string
  once?: string
  controller?: AbortController
  groups: Record<string, Promise<HttpResponse | null>>
}

declare global {
  interface Window {
    __inertiaEarly?: Early
  }
}

const maxEntries = 64
const maxHeader = 4096
const maxBytes = 16 * 1024 * 1024
const tagPattern = /^([a-zA-Z0-9_$-]+)=([\w-]{16})(?::([\w-]{16}))?$/

/** Enable reuseEarly only for the standard client with no request hooks or custom variants. */
export function setupInertiaProps({ reuseEarly = false } = {}): void {
  if (typeof window === 'undefined') return
  const client = http.getClient()
  const held = new Map<string, Held>()
  let scope = ''
  let generation = 0
  let sequence = 0
  let committed = 0

  function clear() {
    generation++
    held.clear()
    window.__inertiaEarly?.controller?.abort()
    delete window.__inertiaEarly
  }
  window.addEventListener('popstate', clear)
  window.addEventListener('pagehide', clear)

  http.setClient({
    async request(config) {
      const headers = config.headers
      if (!headers?.['X-Inertia']) return client.request(config)
      const url = new URL(config.url, location.href)
      const component = headers['X-Inertia-Partial-Component']
      const key = JSON.stringify([url.pathname, component, headers['X-Inertia-Version']])
      if (url.origin !== location.origin || config.method !== 'get') {
        clear()
        return client.request(config)
      }
      if (!component || (scope && key !== scope) || headers['X-Inertia-Reset']) clear()
      scope = key
      const epoch = generation
      const id = ++sequence
      const early = reuseEarly && (await takeEarly(config))
      if (!early && window.__inertiaEarly) {
        window.__inertiaEarly.controller?.abort()
        delete window.__inertiaEarly
      }

      // Each response is interpreted against the exact snapshot its request advertised.
      const sent = new Map<string, Held>()
      const only = String(headers['X-Inertia-Partial-Data'] ?? '').split(',')
      let tags = ''
      if (!early && component)
        for (const [name, item] of held) {
          if (only[0] && !only.includes(name)) continue
          const part = (tags ? ',' : '') + name + '=' + item.tag
          if (tags.length + part.length > maxHeader) break
          tags += part
          sent.set(name, item)
        }
      const response = early
        ? await http.processResponse(early)
        : await client.request({
            ...config,
            headers: { ...headers, 'X-Inertia-Held-Props': tags || 'none' },
          })
      const header = response.headers['x-inertia-prop-tags']
      if (!header || !response.headers['x-inertia']) return response
      try {
        const page = JSON.parse(response.data)
        const updates = restore(header, page.props, sent)
        if (generation === epoch && id > committed && !config.signal?.aborted) {
          committed = id
          if (page.clearHistory || (component && page.component !== component)) clear()
          else {
            scope = JSON.stringify([url.pathname, page.component, page.version || undefined])
            for (const [name, item] of updates) {
              held.delete(name)
              if (item.bytes <= maxBytes) held.set(name, item)
            }
            let bytes = [...held.values()].reduce((sum, item) => sum + item.bytes, 0)
            for (const [name, item] of held) {
              if (held.size <= maxEntries && bytes <= maxBytes) break
              held.delete(name)
              bytes -= item.bytes
            }
          }
        }
        return { ...response, data: page }
      } catch (error) {
        if (generation !== epoch || config.signal?.aborted) throw error
        clear()
        // A single GET without negotiation asks for the complete selected props.
        return client.request(config)
      }
    },
  })
}

function restore(header: string, props: Record<string, unknown>, sent: Map<string, Held>) {
  const updates = new Map<string, Held>()
  if (header.length > maxHeader) throw new Error('Oversized prop tags')
  for (const entry of header.split(',')) {
    const match = tagPattern.exec(entry)
    if (!match || updates.size >= maxEntries) throw new Error('Invalid prop tags')
    const [, name, tag, base] = match
    if (updates.has(name)) throw new Error('Duplicate prop tag')
    const previous = sent.get(name)
    if (base || !Object.hasOwn(props, name)) {
      if (!previous || previous.tag !== (base || tag)) throw new Error('Missing prop base')
      const value = base ? applyChanges(previous.value, props[name] as Changes) : previous.value
      Object.defineProperty(props, name, { value, enumerable: true, writable: true, configurable: true })
      if (!base) {
        updates.set(name, previous)
        continue
      }
    }
    const value = props[name]
    updates.set(name, { tag, value, bytes: JSON.stringify(value).length * 2 })
  }
  return updates
}

function applyChanges(old: unknown, { from, rows }: Changes): unknown[] {
  if (!Array.isArray(old) || !Array.isArray(from) || from.length % 2 || !Array.isArray(rows)) throw new Error('Invalid row changes')
  const list: unknown[] = []
  let next = 0
  for (let i = 0; i < from.length; i += 2) {
    const [start, count] = [from[i], from[i + 1]]
    if (
      !Number.isSafeInteger(start) ||
      !Number.isSafeInteger(count) ||
      count < 1 ||
      start < -1 ||
      list.length + count > maxBytes / 8 ||
      (start === -1 ? next + count > rows.length : start + count > old.length)
    ) {
      throw new Error('Invalid row range')
    }
    for (let n = 0; n < count; n++) list.push(start < 0 ? rows[next++] : old[start + n])
  }
  if (next !== rows.length) throw new Error('Unused rows')
  return list
}

async function takeEarly(config: HttpRequestConfig): Promise<HttpResponse | null> {
  const early = window.__inertiaEarly
  const { signal, headers } = config
  if (
    !early ||
    !headers ||
    signal?.aborted ||
    config.url !== early.url ||
    Object.keys(config.params ?? {}).length ||
    (config.data && Object.keys(config.data).length)
  )
    return null
  const names = String(headers['X-Inertia-Partial-Data'] ?? '')
  const expected: Record<string, string> = {
    'Cache-Control': 'no-cache',
    'X-Inertia': 'true',
    'X-Requested-With': 'XMLHttpRequest',
    Accept: 'text/html, application/xhtml+xml',
    'X-Inertia-Partial-Component': early.component,
    'X-Inertia-Partial-Data': names,
  }
  if (early.once) expected['X-Inertia-Except-Once-Props'] = early.once
  if (early.version) expected['X-Inertia-Version'] = early.version
  if (
    !Object.hasOwn(early.groups, names) ||
    Object.keys(headers).length !== Object.keys(expected).length ||
    Object.entries(expected).some(([k, v]) => String(headers[k]) !== v)
  )
    return null

  const result = early.groups[names]
  delete early.groups[names]
  const abort = () => early.controller?.abort()
  signal?.addEventListener('abort', abort, { once: true })
  try {
    const answer = await result
    if (signal?.aborted || early.controller?.signal.aborted || answer?.status !== 200 || !answer.headers['x-inertia']) return null
    const page = JSON.parse(answer.data)
    return page.component === early.component &&
      page.version === early.version &&
      page.props &&
      typeof page.props === 'object' &&
      !Array.isArray(page.props)
      ? answer
      : null
  } catch {
    return null
  } finally {
    signal?.removeEventListener('abort', abort)
  }
}
