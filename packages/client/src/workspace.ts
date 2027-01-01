import { database } from './store.js'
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
  /** Optional UTF-8 budget for serialized projection data, in addition to the 65536 character limit. */
  maxSnapshotBytes?: number
  /** UTF-8 budget for the complete draft command, at most 32768 bytes. */
  maxDraftBytes?: number
  registration?: ServiceWorkerRegistration
  /** Share the built-in sync write limit with other views, tabs and workers for this login. */
  respectPartitionRetryAfter?: boolean
  /** Ask for an authorized snapshot with each successful receipt. Older servers still return 204. */
  returnSnapshot?: boolean
}
const day = 86400000
const retryable = (command: Command) => command.attempts < 6 &&
  Date.now() - command.created <= 7 * day && (!command.status || command.status === 408 || command.status === 429 || command.status >= 500)

// Keep scheduling metadata with the existing atomic index. A missing field on older entries
// means we still have to read the record. Never use the index to authorize a write.
type Entry = Pick<SavedRecord, 'key' | 'revision' | 'saved'> & {
  draft: boolean; work: boolean; retry?: { at: number; until: number } | null
}
type Index = { entries: Entry[]; retired?: boolean }
function entry(row: SavedRecord): Entry {
  const item: Entry = { key: row.key, revision: row.revision, saved: row.saved, draft: !!row.draft, work: !!(row.pending || row.refreshPending) }
  if (row.pending) item.retry = row.schema === 1 && retryable(row.pending)
    ? { at: row.pending.retry, until: row.pending.created + 7 * day } : null
  return item
}
const segment = (name: string) => {
  if (!/^[a-zA-Z0-9_-]{1,128}$/.test(name)) throw new Error('Invalid offline key')
  return name
}

// Keep revision checks, the 100-record limit and retirement atomic without cloning unrelated snapshots.
export async function openWorkspace(options: WorkspaceOptions) {
  const { base, view, partition, registration, writable, maxAge = day } = options
  if (!partition || !Number.isFinite(maxAge) || maxAge <= 0) throw new Error('Expected partition and maximum age')
  const { maxSnapshotBytes, maxDraftBytes = 32768 } = options
  if ((maxSnapshotBytes !== undefined && (!Number.isSafeInteger(maxSnapshotBytes) || maxSnapshotBytes < 1))
      || !Number.isSafeInteger(maxDraftBytes) || maxDraftBytes < 1 || maxDraftBytes > 32768)
    throw new Error('Invalid workspace byte limit')
  const url = (key: string) => 'pwa/views/' + segment(view) + '/' + segment(key)
  const name = JSON.stringify(['inertia', scoped(base, ''), view, partition])
  const db = await database()
  const indexKey = [name]
  const limitKey = ['sync-partition', scoped(base, ''), partition]
  // The built-in limiter uses a minute. Ignore stale clocks and malformed deadlines.
  function deadline(value: unknown) {
    const now = Date.now()
    return typeof value === 'number' && value > now && value <= now + day ? value : 0
  }
  const cooldown = () => db.transaction(limitKey, false, deadline)
  // Move a legacy collection and retire its old key in one commit, even with an older tab open.
  try {
    await db.transaction(name, true, (value, store) => {
      const legacy = value as { records: SavedRecord[]; retired?: boolean; migrated?: boolean } | undefined
      if (legacy?.migrated) return
      const rows = legacy?.retired ? [] : legacy?.records ?? []
      for (const row of rows) store.put(row, [name, row.key])
      store.put({ entries: rows.map(entry), retired: legacy?.retired }, indexKey)
      store.put({ records: [], retired: true, migrated: true }, name)
    })
  } catch (error) { db.close(); throw error }

  function transaction<T>(write: boolean, action: (index: Index, store: IDBObjectStore, pause: number) => T, checkLimit = false) {
    return db.transaction(indexKey, write, (value, store, limit) => {
      const index = value as Index | undefined
      if (!index || index.retired) throw new Error('Session retired')
      const result = action(index, store, limit === undefined ? 0 : deadline(limit))
      if (write) store.put(index, indexKey)
      return result
    }, checkLimit && options.respectPartitionRetryAfter ? limitKey : undefined)
  }
  const expired = (row: { saved: number }) => Date.now() - row.saved > maxAge
  function read(select: (item: Entry) => boolean, raw = false, auto = false) {
    return transaction(false, (index, store, pause) => {
      const rows: SavedRecord[] = []
      for (const item of index.entries) {
        // A missing retry entry can be a refresh or an older command. Keep those on the full path.
        if (pause && item.retry !== undefined) continue
        if (!select(item) || (!raw && expired(item) && !item.draft)) continue
        const request = store.get([name, item.key])
        request.onsuccess = () => {
          const row: SavedRecord = request.result
          rows.push(!raw && expired(row) ? { ...row, data: {} } : row)
        }
      }
      return rows
    }, auto)
  }
  const list = () => read(() => true)
  const get = async (key: string) => (await read(item => item.key === key))[0] as SavedRecord | undefined
  const jobs = (manual: boolean) => read(item => item.work && (manual || item.retry === undefined ||
    (item.retry !== null && item.retry.at <= Date.now() && item.retry.until >= Date.now())), false, !manual)

  function replace(key: string, expected: string | undefined, row?: SavedRecord) {
    return transaction(true, (index, store) => {
      const current = index.entries.find(item => item.key === key)
      if (current?.revision !== expected) throw new Error('Changed in another tab. Keep your text and reload.')
      index.entries = index.entries.filter(item => {
        if (item.key !== key && (!expired(item) || item.draft)) return true
        if (item.key !== key || !row) store.delete([name, item.key])
        return false
      })
      if (row) {
        if (index.entries.length >= 100) throw new Error('Workspace full')
        row.revision = crypto.randomUUID()
        store.put(row, [name, key])
        index.entries.push(entry(row))
      }
      return row
    })
  }

  async function refresh(key: string) {
    const [before] = await read(item => item.key === key, true)
    return revalidate(key, before)
  }

  function projection(data: unknown): data is Fields {
    if (!data || typeof data !== 'object' || Array.isArray(data)) return false
    const json = JSON.stringify(data)
    return json.length <= 65536 && (maxSnapshotBytes === undefined || new TextEncoder().encode(json).length <= maxSnapshotBytes)
  }

  async function revalidate(key: string, before?: SavedRecord) {
    const reuse = before && before.schema === 1 && !expired(before) && !before.refreshPending && before.etag
    const response = await network(base, url(key), { headers: {
      'X-Pwa-Partition': partition, ...(reuse ? { 'If-None-Match': reuse } : {}),
    } })
    const etag = response.headers.get('etag')
    if (response.status === 304 && reuse && etag === reuse)
      return (await replace(key, before.revision, { ...before, saved: Date.now() }))!
    if (!response.ok || !etag || !response.headers.get('content-type')?.startsWith('application/json')) throw new ApiError(response.status)
    const data = await response.json()
    if (!projection(data)) throw new Error('Invalid projection')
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
    if (new TextEncoder().encode(body).length > maxDraftBytes) throw new Error('Draft too large')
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

  async function send(row: SavedRecord, manual: boolean) {
    const command = row.pending!
    if (row.schema !== 1 || Date.now() - command.created > 7 * day || [409, 412, 422].includes(command.status!)) return
    if ((!manual && !retryable(command)) ||
        (command.retry > Date.now() && (!manual || command.status === 429))) return
    let pause = options.respectPartitionRetryAfter ? await cooldown() : 0
    if (pause) return pause
    let response: Response | undefined
    let status = 0
    try {
      const auth = await session(base, partition)
      // Another tab can discard the command or retire the workspace during the session request.
      const current = await transaction(false, (index, store) => {
        const valid = index.entries.some(item => item.key === row.key && item.revision === row.revision)
        const limit = options.respectPartitionRetryAfter ? store.get(limitKey) : undefined
        return { valid, limit }
      })
      pause = deadline(current.limit?.result)
      if (pause || !current.valid || Date.now() - command.created > 7 * day) return pause
      response = await network(base, url(row.key), {
        method: 'PUT', body: JSON.stringify({ schema: 1, data: row.draft }),
        headers: { ...headers(auth), 'X-Operation-Id': command.id, 'If-Match': command.base,
          ...(options.returnSnapshot ? { Prefer: 'return=representation' } : {}) },
      })
      status = response.status
    } catch (error) {
      if (error instanceof ApiError) status = error.status
    }
    const accepted = (status === 204 || (options.returnSnapshot && status === 200)) &&
      response?.headers.get('X-Operation-Id') === command.id
    let saved: SavedRecord | undefined
    if (accepted) {
      const confirmed = { ...row, draft: undefined, draftTag: undefined, pending: undefined }
      if (status === 200 && response?.headers.get('content-type')?.startsWith('application/json')) {
        const snapshot = await response.json().catch(() => undefined)
        if (snapshot?.schema === 1 && typeof snapshot.revision === 'string' &&
            /^"[!#-~]*"$/.test(snapshot.revision) && projection(snapshot.data)) {
          await replace(row.key, row.revision, { ...confirmed, saved: Date.now(), etag: snapshot.revision,
            data: snapshot.data, refreshPending: false })
          return
        }
      }
      saved = await replace(row.key, row.revision, { ...confirmed, refreshPending: true })
    } else {
      const after = response?.headers.get('retry-after')
      const delay = !after ? 0 : /^\d+$/.test(after) ? Number(after) * 1000
        : Date.parse(after) - (Date.parse(response!.headers.get('date') ?? '') || Date.now())
      if (options.respectPartitionRetryAfter && status === 429 && response?.headers.get('X-Pwa-Limit') === 'sync-partition'
          && delay > 0 && delay <= day) {
        const until = Date.now() + delay
        pause = await db.transaction(limitKey, true, (value, store) => {
          const end = Math.max(deadline(value), until)
          store.put(end, limitKey)
          return end
        })
      }
      // Missing or mismatched acknowledgements are ambiguous. Retry only with the original operation ID.
      command.status = response?.ok ? 0 : status
      command.attempts++
      command.retry = Date.now() + Math.max(delay || 0, Math.min(300000, 1000 * 2 ** command.attempts) * (1 + Math.random()))
      saved = await replace(row.key, row.revision, row)
    }
    if (accepted || status === 412 || status === 409) {
      try { await revalidate(row.key, saved) } catch { /* Preserve the receipt or conflict until the next refresh. */ }
    }
    return pause
  }

  async function flush(manual = true) {
    if (!writable) return
    const run = async () => {
      let pause = 0
      for (const row of await jobs(manual)) {
        if (row.pending) {
          if (!deadline(pause)) pause = await send(row, manual) ?? 0
        } else if (row.refreshPending) await refresh(row.key)
      }
    }
    // Older engines fall back to atomic revision checks plus the server's receipt constraint.
    if (navigator.locks) await navigator.locks.request(name, run)
    else await run()
  }

  return {
    list, get, refresh, flush,
    async nextRetry() {
      if (!writable) return undefined
      const { times, legacy, pause } = await transaction(false, (index, store, pause) => {
        const times: number[] = []
        const legacy: IDBRequest<SavedRecord>[] = []
        for (const item of index.entries) {
          if (!item.work) continue
          if (item.retry === undefined) legacy.push(store.get([name, item.key]))
          else if (item.retry && item.retry.until >= Date.now()) times.push(item.retry.at)
        }
        return { times, legacy, pause }
      }, true)
      for (const { result: row } of legacy) {
        if (row.schema === 1 && row.pending && retryable(row.pending)) times.push(row.pending.retry)
      }
      if (!times.length) return undefined
      return Math.max(Math.min(...times), pause)
    },
    saveDraft: (row: SavedRecord, data: Fields) => edit(row, data, false),
    enqueue: (row: SavedRecord, data: Fields) => edit(row, data, true),
    revise: (row: SavedRecord, data: Fields) => edit(row, data, true, true),
    discard: (row: SavedRecord) => replace(row.key, row.revision),
    purge: () => transaction(true, (index, store) => {
      for (const item of index.entries) store.delete([name, item.key])
      index.entries = []
      index.retired = true
    }),
    close: db.close,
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
