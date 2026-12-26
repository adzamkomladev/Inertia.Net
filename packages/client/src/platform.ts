import { scoped } from './api.js'

type BackgroundServices = ServiceWorkerRegistration & {
  periodicSync?: { register(tag: string, options: { minInterval: number }): Promise<void>; unregister(tag: string): Promise<void> }
  index?: { add(entry: { id: string; title: string; description: string; url: string; category: string; icons: { src: string }[] }): Promise<void>
    delete(id: string): Promise<void> }
}

export const platform = {
  /** Return false when the OS declined scheduling. Always provide foreground refresh. */
  async periodic(registration: ServiceWorkerRegistration, enabled: boolean) {
    const manager = (registration as BackgroundServices).periodicSync
    if (!manager) return false
    try {
      if (enabled) await manager.register('inertia-periodicsync', { minInterval: 86400000 })
      else await manager.unregister('inertia-periodicsync')
      return true
    } catch { return false }
  },
  /** Index only a public, prepared, in-scope reading page. Omit the description to remove it. */
  async index(registration: ServiceWorkerRegistration, id: string,
    document?: { title: string; description: string; path: string; icon: string }) {
    const index = (registration as BackgroundServices).index
    if (!index) return false
    try {
      if (document) await index.add({
        id, title: document.title, description: document.description, category: 'article',
        url: scoped(registration.scope, document.path), icons: [{ src: scoped(registration.scope, document.icon) }],
      })
      else await index.delete(id)
      return true
    } catch { return false }
  },
  /** Only request on a visible document after a user action. The caller owns the returned lock. */
  async keepAwake(): Promise<(EventTarget & { readonly released: boolean; release(): Promise<void> }) | undefined> {
    if (!navigator.wakeLock || document.hidden) return
    try { return await navigator.wakeLock.request('screen') } catch { return }
  },
  /** A file launch can only offer a preview. Never submit incoming data automatically. */
  onLaunch(preview: (file: File) => void, failed: (error: unknown) => void) {
    type Launch = { files?: { getFile(): Promise<File> }[] }
    const queue = (globalThis as typeof globalThis & { launchQueue?: { setConsumer(fn: (launch: Launch) => void): void } }).launchQueue
    if (!queue) return false
    queue.setConsumer(({ files }) => {
      if (!files?.length) return
      if (files.length !== 1) return failed(new Error('Choose a single file'))
      files[0].getFile().then(preview).catch(failed)
    })
    return true
  },
  async textPreview(file: File, maxBytes = 32768) {
    if (!/\.txt$/i.test(file.name) || (file.type && file.type !== 'text/plain') || file.size > maxBytes)
      throw new Error('Expected a small plain text file')
    return file.text()
  },
}
