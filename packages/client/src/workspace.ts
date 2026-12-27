import { collection } from './store.js'
import { ApiError, headers, network, scoped, session } from './api.js'

type Fields = Record<string, unknown>
type Command = {
  id: string; base: string; created: number; attempts: number; retry: number; status?: number
}
export type SavedRecord = {
  key: string; schema: 1; revision: string; saved: number; data: Fields; etag: string
  draft?: Fields; draftTag?: string; pending?: Command; refreshPending?: boolean
}
export type WorkspaceOptions = {
  base: string; partition: string; view: string; writable?: boolean; maxAge?: number
  registration?: ServiceWorkerRegistration
}
type Table = { records: SavedRecord[]; retired?: boolean }
const day = 86400000
const segment = (name: string) => {
  if (!/^[a-zA-Z0-9_-]{1,128}$/.test(name)) throw new Error('Invalid offline key')
  return name
}

// A bounded set in one object-store record gives drafts, queue limits and retirement a single commit point.
export async function openWorkspace(options: WorkspaceOptions) {
  const { base, view, partition, registration, writable, maxAge = day } = options
  if (!partition || !Number.isFinite(maxAge) || maxAge <= 0) throw new Error('Expected partition and maximum age')
  const url = (key: string) => 'pwa/views/' + segment(view) + '/' + segment(key)
  const name = JSON.stringify(['inertia', scoped(base, ''), view, partition])
  const store = await collection<Table>(name, () => ({ records: [] }))
  function transaction<T>(write: boolean, action: (table: Table) => T) {
    return store.transaction(write, table => {
      if (table.retired) throw new Error('Session retired')
      return action(table)
    })
  }
  const expired = (row: SavedRecord) => Date.now() - row.saved > maxAge
  const list = () => transaction(false, table => table.records.filter(r => !expired(r) || r.draft).map(r =>
    expired(r) ? { ...r, data: {} } : r))
  const get = async (key: string) => (await list()).find(r => r.key === key)

  // A stale tab cannot replace another tab's draft or re-create work after logout.
  function replace(key: string, expected: string | undefined, row?: SavedRecord) {
    return transaction(true, table => {
      const current = table.records.find(r => r.key === key)
      if (current?.revision !== expected) throw new Error('Changed in another tab. Keep your text and reload.')
      table.records = table.records.filter(r => r.key !== key && (!expired(r) || r.draft))
      if (row) {
        if (table.records.length >= 100) throw new Error('Workspace full')
        row.revision = crypto.randomUUID()
        table.records.push(row)
      }
      return row
    })
  }

  async function refresh(key: string) {
    const before = await transaction(false, t => t.records.find(r => r.key === key))
    const response = await network(base, url(key), { headers: { 'X-Pwa-Partition': partition } })
    const etag = response.headers.get('etag')
    if (!response.ok || !etag || !response.headers.get('content-type')?.startsWith('application/json')) throw new ApiError(response.status)
    const data = await response.json()
    if (!data || typeof data !== 'object' || Array.isArray(data) || JSON.stringify(data).length > 65536) throw new Error('Invalid projection')
    return (await replace(key, before?.revision, { ...before, key, revision: '', saved: Date.now(), schema: 1,
      etag, data, refreshPending: false }))!
  }

  async function edit(row: SavedRecord, fields: Fields, submit: boolean, revise = false) {
    const current = await get(row.key)
    if (!current || current.revision !== row.revision) throw new Error('Changed in another tab. Keep your text and reload.')
    if (!writable || current.schema !== 1 || current.refreshPending ||
        (current.pending && !(revise && [409, 412, 422].includes(current.pending.status!))))
      throw new Error('Review pending work first')
    const body = JSON.stringify({ schema: 1, data: fields })
    if (new TextEncoder().encode(body).length > 32768) throw new Error('Draft too large')
    // Refreshing a snapshot must never silently rebase a draft onto a newer server revision.
    const draftTag = revise ? current.etag : current.draftTag ?? current.etag
    const pending = submit ? { id: crypto.randomUUID(), base: draftTag, created: Date.now(), attempts: 0, retry: 0 } : undefined
    const saved = await replace(row.key, row.revision, { ...current, draft: JSON.parse(body).data, draftTag, pending })
    if (pending) {
      const manager = (registration as (ServiceWorkerRegistration & { sync?: { register(tag: string): Promise<void> } }) | undefined)?.sync
      try { await manager?.register('inertia-sync') } catch { /* Foreground recovery remains available. */ }
    }
    return saved!
  }

  const retryable = (command: Command) => command.attempts < 6 &&
    Date.now() - command.created <= 7 * day && (!command.status || command.status === 408 || command.status === 429 || command.status >= 500)

  async function send(row: SavedRecord, manual: boolean) {
    const command = row.pending!
    if (row.schema !== 1 || Date.now() - command.created > 7 * day || [409, 412, 422].includes(command.status!)) return
    if ((!manual && !retryable(command)) ||
        (command.retry > Date.now() && (!manual || command.status === 429))) return
    let response: Response | undefined
    let status = 0
    try {
      const auth = await session(base, partition)
      // Another tab can discard the command or retire the workspace during the session request.
      if ((await get(row.key))?.revision !== row.revision || Date.now() - command.created > 7 * day) return
      response = await network(base, url(row.key), {
        method: 'PUT', body: JSON.stringify({ schema: 1, data: row.draft }),
        headers: { ...headers(auth), 'X-Operation-Id': command.id, 'If-Match': command.base },
      })
      status = response.status
    } catch (error) {
      if (error instanceof ApiError) status = error.status
    }
    const accepted = status === 204 && response?.headers.get('X-Operation-Id') === command.id
    if (accepted) {
      await replace(row.key, row.revision, { ...row, draft: undefined, draftTag: undefined, pending: undefined, refreshPending: true })
    } else {
      const after = response?.headers.get('retry-after')
      const delay = after ? (Number(after) * 1000 || Date.parse(after) - Date.now()) : 0
      command.status = status
      command.attempts++
      command.retry = Date.now() + Math.max(delay || 0, Math.min(300000, 1000 * 2 ** command.attempts) * (1 + Math.random()))
      await replace(row.key, row.revision, row)
    }
    if (accepted || status === 412 || status === 409) {
      try { await refresh(row.key) } catch { /* Preserve the receipt or conflict until the next refresh. */ }
    }
  }

  async function flush(manual = true) {
    if (!writable) return
    const run = async () => {
      for (const row of await list()) {
        if (row.pending) await send(row, manual)
        else if (row.refreshPending) await refresh(row.key)
      }
    }
    // Older engines fall back to atomic revision checks plus the server's receipt constraint.
    if (navigator.locks) await navigator.locks.request(name, run)
    else await run()
  }

  return {
    list, get, refresh, flush,
    async nextRetry() {
      const times = (await list()).flatMap(row => writable && row.schema === 1 && row.pending && retryable(row.pending)
        ? [row.pending.retry] : [])
      return times.length ? Math.min(...times) : undefined
    },
    saveDraft: (row: SavedRecord, data: Fields) => edit(row, data, false),
    enqueue: (row: SavedRecord, data: Fields) => edit(row, data, true),
    revise: (row: SavedRecord, data: Fields) => edit(row, data, true, true),
    discard: (row: SavedRecord) => replace(row.key, row.revision),
    purge: () => transaction(true, table => { table.records = []; table.retired = true }),
    close: store.close,
  }
}
export type Workspace = Awaited<ReturnType<typeof openWorkspace>>
export const sync = {
  flush: (workspace: Workspace) => workspace.flush(),
  watch(workspace: Workspace, changed: () => void, failed: (error: unknown) => void) {
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    const drain = async () => {
      clearTimeout(timer)
      try {
        await workspace.flush(false)
        if (controller.signal.aborted) return
        await changed()
        const next = await workspace.nextRetry()
        if (next !== undefined && !controller.signal.aborted)
          timer = setTimeout(drain, Math.max(100, Math.min(2147483647, next - Date.now())))
      } catch (error) { failed(error) }
    }
    for (const event of ['focus', 'online', 'pageshow']) window.addEventListener(event, drain, { signal: controller.signal })
    document.addEventListener('visibilitychange', () => { if (!document.hidden) void drain() }, { signal: controller.signal })
    void drain()
    return () => { controller.abort(); clearTimeout(timer) }
  },
}
