import { ApiError, headers, network, scoped, session } from './api.js'

type PushConfig = { registration: ServiceWorkerRegistration; partition: string; publicKey: string; keyId: string }
type Registration = {
  registration: string; keyId: string; enabled: boolean
  fingerprint?: string; canRefresh?: boolean
}
type State = 'disabled' | 'rotate' | 'enabled' | 'muted'
const checks = new Map<string, Promise<State>>()

export function pushPermission() {
  if (!globalThis.isSecureContext || !navigator.serviceWorker || !('PushManager' in globalThis) || !('Notification' in globalThis))
    return 'unsupported'
  return Notification.permission
}

function applicationKey(value: string) {
  return Uint8Array.from(atob(value.replaceAll('-', '+').replaceAll('_', '/')), character => character.charCodeAt(0))
}

export function createPush({ registration, partition, publicKey, keyId }: PushConfig) {
  const base = registration.scope
  const key = 'inertia:device:' + base
  const installation = localStorage.getItem(key) ?? crypto.randomUUID()
  localStorage.setItem(key, installation)
  const path = 'pwa/subscriptions/' + installation
  const expected = applicationKey(publicKey)
  const compatible = (sub: PushSubscription) => {
    const actual = new Uint8Array(sub.options.applicationServerKey ?? new ArrayBuffer(0))
    return actual.length === expected.length && actual.every((value, i) => value === expected[i])
  }
  async function binding(): Promise<Registration | undefined> {
    const result = await network(base, path, { headers: { 'X-Pwa-Partition': partition } })
    if (result.status === 404) return
    if (!result.ok) throw new ApiError(result.status)
    return result.json()
  }
  async function bind(sub: PushSubscription, enabled: boolean, expected?: string) {
    const info = await session(base, partition)
    if (info.publicKey !== publicKey || info.keyId !== keyId) throw new Error('Refresh the application key')
    const result = await network(base, expected ? path + '/refresh' : path, {
      method: 'PUT', headers: { ...headers(info), ...(expected ? { 'If-Match': '"' + expected + '"' } : {}) },
      body: JSON.stringify({ endpoint: sub.endpoint, ...sub.toJSON().keys, keyId, enabled }),
    })
    if (!result.ok) throw new ApiError(result.status)
    const id = (await result.json()).registration
    if (!id) throw new Error('Incomplete registration')
    return id as string
  }
  async function revoke(current?: Registration, all = false) {
    if (!all && !current) return
    const info = await session(base, partition)
    const result = await network(base, all ? 'pwa/subscriptions' : path, {
      method: 'DELETE', headers: { ...headers(info), 'X-Registration-Id': current?.registration ?? '' },
    })
    if (!result.ok) throw new ApiError(result.status)
  }
  async function reconcile(): Promise<State> {
    const current = await binding()
    if (!current) return 'disabled'
    const sub = await registration.pushManager.getSubscription()
    if (pushPermission() !== 'granted' || !sub) { await revoke(current); return 'disabled' }
    if (!compatible(sub) || current.keyId !== keyId) return 'rotate'
    if (current.fingerprint) {
      const keys = sub.toJSON().keys
      const bytes = new TextEncoder().encode([sub.endpoint, keys?.p256dh, keys?.auth].join('\n'))
      const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))
      if (btoa(String.fromCharCode(...digest)) !== current.fingerprint) {
        if (!current.canRefresh) return 'rotate'
        try { await bind(sub, current.enabled, current.registration) }
        catch (error) {
          if (!(error instanceof ApiError) || error.status !== 412) throw error
          const latest = await binding()
          return !latest ? 'disabled' : latest.enabled ? 'enabled' : 'muted'
        }
      }
    }
    return current.enabled ? 'enabled' : 'muted'
  }
  const checkKey = JSON.stringify([base, partition, installation, keyId, publicKey])
  return {
    binding,
    async enable() {
      if (pushPermission() === 'unsupported') throw new Error('Notifications unavailable')
      if (Notification.permission === 'default') await Notification.requestPermission()
      if (Notification.permission !== 'granted') throw new Error('Notifications not permitted')
      let sub = await registration.pushManager.getSubscription()
      if (sub && !compatible(sub)) {
        await revoke(await binding())
        await sub.unsubscribe()
        sub = null
      }
      sub ??= await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: expected })
      return bind(sub, true)
    },
    reconcile() {
      const active = checks.get(checkKey)
      if (active) return active
      const check = reconcile().finally(() => checks.delete(checkKey))
      checks.set(checkKey, check)
      return check
    },
    async preference(enabled: boolean) {
      const sub = await registration.pushManager.getSubscription()
      if (!sub || !compatible(sub)) throw new Error('Enroll this device first')
      return bind(sub, enabled)
    },
    async disable(all = false) {
      await revoke(all ? undefined : await binding(), all)
      const sub = await registration.pushManager.getSubscription()
      if (sub && !await sub.unsubscribe()) throw new Error('Browser unsubscribe incomplete')
      for (const notification of await registration.getNotifications()) {
        if (notification.tag.startsWith('inertia:')) notification.close()
      }
      await navigator.clearAppBadge?.()
    },
    notify: (title: string) => registration.showNotification(title, { tag: 'inertia:local' }),
  }
}

// Refresh from the authorized page. Never forward a payload or navigate a form from a message.
export function onInbox(refresh: () => void) {
  const receive = (event: MessageEvent) => {
    if (event.data?.type === 'inertia:inbox' && event.source === navigator.serviceWorker.controller) refresh()
  }
  navigator.serviceWorker?.addEventListener('message', receive)
  return () => navigator.serviceWorker?.removeEventListener('message', receive)
}

export function installPush(target: EventTarget & { readonly registration: ServiceWorkerRegistration }, { inbox = 'inbox', icon }: { inbox?: string; icon?: string } = {}) {
  const worker = target as ServiceWorkerGlobalScope
  const base = worker.registration.scope
  const destination = scoped(base, inbox)
  const windows = () => worker.clients.matchAll({ type: 'window', includeUncontrolled: true })
  const announce = async (type: string) => {
    for (const client of await windows()) if (client.url.startsWith(base)) client.postMessage({ type })
  }
  worker.addEventListener('push', event => {
    let valid = false
    try {
      const payload = event.data?.json()
      valid = payload?.v === 1 && payload.kind === 'inbox'
    } catch { /* Unknown payloads still require a visible notification. */ }
    if (valid) event.waitUntil(announce('inertia:inbox'))
    event.waitUntil(worker.registration.showNotification(valid ? 'Inbox updated' : 'New activity', {
      tag: 'inertia:inbox', icon: icon && scoped(base, icon), actions: [{ action: 'open', title: 'Open' }],
    } as NotificationOptions))
  })
  worker.addEventListener('notificationclick', event => {
    if (!event.notification.tag.startsWith('inertia:')) return
    event.notification.close()
    event.waitUntil((async () => {
      const client = (await windows()).find(item => item.url === destination)
      if (client) { client.postMessage({ type: 'inertia:inbox' }); await client.focus() }
      else await worker.clients.openWindow(destination)
    })())
  })
  worker.addEventListener('pushsubscriptionchange', event => (event as ExtendableEvent).waitUntil(announce('inertia:reconcile')))
}
