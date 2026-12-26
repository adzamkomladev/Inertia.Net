import { scoped, session } from './api.js'
import { openWorkspace } from './workspace.js'
export { platform } from './platform.js'
export { sync, type SavedRecord, type Workspace, type WorkspaceOptions } from './workspace.js'
export { installWorker, savePublic, readPublic, removePublic, savedPublic } from './worker.js'

export const offline = { openWorkspace, session }

export function capabilities() {
  const nav = globalThis.navigator
  return {
    worker: !!nav?.serviceWorker, storage: !!globalThis.indexedDB, badge: !!nav?.setAppBadge,
    share: !!nav?.share, sync: 'SyncManager' in globalThis, periodic: 'PeriodicSyncManager' in globalThis,
    wakeLock: !!nav?.wakeLock, standalone: globalThis.matchMedia?.('(display-mode: standalone)').matches ||
      !!(nav as Navigator & { standalone?: boolean })?.standalone,
  }
}

export async function registerPwa({ base = '/', worker = 'sw.js' } = {}) {
  const scope = scoped(base, '')
  const url = scoped(base, worker)
  const existing = await navigator.serviceWorker.getRegistration(scope)
  if (existing?.scope === scope && [existing.active, existing.waiting, existing.installing].some(item => item && item.scriptURL !== url))
    throw new Error('Compose handlers with the existing service worker')
  const registration = await navigator.serviceWorker.register(url, { scope, updateViaCache: 'none' })
  return { base: scope, registration }
}

export function install(available: (prompt?: () => Promise<boolean>) => void) {
  const controller = new AbortController()
  window.addEventListener('beforeinstallprompt', event => {
    event.preventDefault()
    available(async () => {
      available()
      const choice = await (event as Event & { prompt(): Promise<{ outcome: string }> }).prompt()
      return choice.outcome === 'accepted'
    })
  }, { signal: controller.signal })
  window.addEventListener('appinstalled', () => available(), { signal: controller.signal })
  return () => controller.abort()
}

export function updates(registration: ServiceWorkerRegistration, ready: (activate: () => void) => void) {
  const controller = new AbortController()
  const check = () => {
    const waiting = registration.waiting
    if (registration.active && waiting) ready(() => waiting.postMessage('inertia-activate'))
  }
  const watch = () => registration.installing?.addEventListener('statechange', check, { signal: controller.signal })
  registration.addEventListener('updatefound', watch, { signal: controller.signal })
  watch()
  check()
  return () => controller.abort()
}

export function connectivity(changed: (hint: boolean) => void) {
  const controller = new AbortController()
  const notify = () => changed(navigator.onLine)
  for (const event of ['online', 'offline']) window.addEventListener(event, notify, { signal: controller.signal })
  notify()
  return () => controller.abort()
}

export const badge = {
  async set(unread: number) {
    if (unread > 0) await navigator.setAppBadge?.(unread)
    else await navigator.clearAppBadge?.()
  },
  async clear() { await navigator.clearAppBadge?.() },
}
export const storage = {
  estimate: () => navigator.storage?.estimate?.(),
  persist: () => navigator.storage?.persist?.() ?? Promise.resolve(false),
}
export const share = {
  async send(data: { url?: string; title?: string; text?: string; files?: File[] }) {
    if (navigator.share && (!navigator.canShare || navigator.canShare(data))) {
      try { await navigator.share(data); return 'shared' }
      catch (error) { if ((error as Error).name === 'AbortError') return 'cancelled' }
    }
    const text = data.url ?? data.text
    if (text && !data.files && navigator.clipboard) {
      try { await navigator.clipboard.writeText(text); return 'copied' } catch { /* Offer selection. */ }
    }
    return 'manual'
  },
}
