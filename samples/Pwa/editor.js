import { badge, capabilities, platform, storage, registerPwa, offline, sync, install, updates, savePublic, readPublic, savedPublic, removePublic, share } from '../../packages/client/dist/pwa.js'
import { createPush, pushPermission } from '../../packages/client/dist/push.js'

const el = id => document.getElementById(id)
const text = (id, value) => { el(id).textContent = value }
const status = message => text('status', message)
const fail = error => status(error.message + ' Keep your text and retry.')
const click = (id, handler) => { el(id).onclick = () => Promise.resolve().then(handler).catch(fail) }
const savedAccount = 'field:session'
const manual = 'pwa/manual.txt'
const draft = el('draft')
let work, row, registration, stop, dirty = false

const supported = capabilities()
el('instructions').hidden = supported.standalone
install(prompt => {
  el('install').hidden = !prompt
  if (prompt) click('install', prompt)
})
async function prepare() {
  registration = (await registerPwa()).registration
  updates(registration, activate => {
    el('update').hidden = false
    click('update', () => {
      if (dirty || row?.pending) return status('Save and sync before updating.')
      navigator.serviceWorker.addEventListener('controllerchange', () => location.reload(), { once: true })
      activate()
    })
  })
  if (!registration.active) {
    const worker = registration.installing
    await new Promise((resolve, reject) => {
      const check = () => {
        if (registration.active || worker?.state === 'activated') resolve()
        else if (!worker || worker.state === 'redundant') reject(new Error('Offline files unavailable'))
      }
      worker?.addEventListener('statechange', check)
      check()
    })
  }
  await navigator.serviceWorker.ready
  const names = (await caches.keys()).filter(name => name.startsWith('inertia:' + registration.scope + ':assets:'))
  const files = ['/pwa/field.html', '/pwa/editor.js', '/icons/192.png']
  const complete = await Promise.all(names.map(async cacheName =>
    (await Promise.all(files.map(path => caches.match(path, { cacheName })))).every(Boolean)))
  if (!complete.some(Boolean)) throw new Error('Offline files evicted')
  text('ready', 'Offline files ready')
  if (registration.periodicSync) {
    const tags = await registration.periodicSync.getTags().catch(() => [])
    let enabled = tags.includes('inertia-periodicsync')
    const update = () => text('periodic', enabled ? 'Stop automatic refresh' : 'Refresh daily when allowed')
    el('periodic').hidden = false
    update()
    click('periodic', async () => {
      if (await platform.periodic(registration, !enabled)) enabled = !enabled
      else text('documentStatus', 'Background refresh unavailable. Use Save or refresh.')
      update()
    })
  }
}
prepare().catch(() => text('ready', 'Offline launch unavailable. Keep this page open.'))

async function show() {
  if (dirty) return
  const next = await work.get('gate')
  if (!next || dirty) return
  row = next
  const problem = row.pending?.status
  const review = [409, 412, 422].includes(problem)
  text('server', 'Saved record · ' + row.data.text + ' · ' + new Date(row.saved).toLocaleString())
  draft.value = row.draft?.text ?? row.data.text
  draft.disabled = !!row.pending && !review
  el('save').disabled = el('queue').disabled = !!row.pending
  el('revise').hidden = !review
  status(review ? (problem === 422 ? 'Needs review. Enter a nonempty note.' : 'Needs review. Compare both versions.') :
    row.pending ? 'Pending' : row.refreshPending ? 'Saved, refresh pending' : row.draft ? 'Saved on this device' : 'Synced')
}

async function action(path) {
  const options = { cache: 'no-store', redirect: 'error' }
  const token = await fetch('/pwa/start', options)
  const response = await fetch('/pwa/' + path, { ...options, method: 'POST', headers: { 'X-XSRF-TOKEN': await token.text() } })
  if (!response.ok) throw new Error('Request failed (' + response.status + ')')
  return response.status
}

async function connect(info) {
  stop?.()
  work?.close()
  work = await offline.openWorkspace({ base: '/', partition: info.partition, view: 'inspections', writable: true, registration, respectPartitionRetryAfter: true, returnSnapshot: true })
  if (!await work.get('gate')) await work.refresh('gate')
  await show()
  el('editor').hidden = false
  el('start').hidden = el('consent').hidden = true
  stop = sync.watch(work, show, fail)
  if (info.publicKey && pushPermission() !== 'unsupported') {
    const push = createPush({ ...info, registration: await navigator.serviceWorker.ready })
    navigator.serviceWorker.addEventListener('message', event => {
      if (event.data?.type === 'inertia:reconcile') void check().catch(fail)
    })
    const check = async () => text('permission', await push.reconcile())
    el('alerts').hidden = false
    click('enable', async () => { await push.enable(); await check() })
    click('disable', async () => { await push.disable(); await check() })
    click('disableAll', async () => { await push.disable(true); await check() })
    click('mute', async () => { await push.preference(false); await check() })
    click('enableSound', async () => { await push.preference(true); await check() })
    for (const id of ['send', 'later']) {
      click(id, async () => {
        const later = id === 'later'
        const queued = await action(later ? 'inbox?later=1' : 'inbox')
        text('delivery', queued !== 202 ? 'Inbox updated. No enabled device.' :
          later ? 'Alert queued. Close the app now. Delivery starts in 30 seconds.' : 'Alert queued for delivery.')
      })
    }
    window.addEventListener('focus', () => check().catch(fail))
    await check()
  }
}
async function forget(account) {
  stop?.()
  const old = await offline.openWorkspace({ base: '/', partition: account.partition, view: 'inspections' })
  try { await old.purge() } finally { old.close() }
  localStorage.removeItem(savedAccount)
}
async function restore() {
  const saved = JSON.parse(localStorage.getItem(savedAccount))
  let info
  try { info = await offline.session('/') }
  catch (error) {
    if (!saved) return
    if ([401, 403].includes(error.status) || saved.until < Date.now()) return forget(saved)
    info = saved
  }
  if (saved && saved.partition !== info.partition) await forget(saved)
  if (!saved || saved.partition !== info.partition) {
    localStorage.setItem(savedAccount, JSON.stringify({ partition: info.partition, until: Date.now() + 8 * 3600000 }))
  }
  await connect(info)
}
window.addEventListener('storage', event => { if (event.key === savedAccount) location.reload() })
draft.oninput = () => { dirty = true; status('Unsaved changes') }
click('start', async () => { await action('start'); await restore() })
for (const [id, method] of [['save', 'saveDraft'], ['queue', 'enqueue'], ['revise', 'revise']]) {
  click(id, async () => {
    await work[method](row, { text: draft.value })
    dirty = false
    await show()
    if (id !== 'save') {
      await work.flush()
      await show()
      stop?.()
      stop = sync.watch(work, show, fail)
    }
  })
}
click('sync', async () => { await work.flush(); await show() })
click('refresh', async () => { if (!dirty) { await work.refresh('gate'); await show() } })
click('discard', async () => {
  if (!confirm('Discard this local record and any queued edit?')) return
  await work.discard(row)
  location.reload()
})
click('end', async () => {
  if (!confirm('End the session and delete the saved inspection and queued changes?')) return
  await action('end')
  await badge.clear().catch(() => {})
  for (const note of await registration?.getNotifications?.().catch(() => []) ?? []) {
    if (note.tag.startsWith('inertia:')) note.close()
  }
  await forget(JSON.parse(localStorage.getItem(savedAccount)))
  location.reload()
})
click('download', async () => {
  await savePublic('/', manual)
  const [item] = await savedPublic('/')
  if (registration) await platform.index(registration, 'manual', {
    title: 'Inertia.Net', description: 'Offline manual', path: 'pwa/field.html', icon: 'icons/192.png',
  })
  text('documentStatus', item.size + ' bytes saved · ' + item.saved)
})
click('remove', async () => {
  await removePublic('/', manual)
  if (registration) await platform.index(registration, 'manual')
  text('manual', '')
  text('documentStatus', 'Removed')
})
click('read', async () => {
  const copy = await readPublic('/', manual)
  text('manual', copy ?? 'No copy available. Save the manual online.')
})
click('share', async () => {
  const url = new URL('/' + manual, location.origin).href
  const result = await share.send({ url })
  text('documentStatus', result === 'manual' ? url : result)
})
click('persist', async () => {
  const granted = await storage.persist()
  const estimate = await storage.estimate()
  const available = estimate?.quota ? Math.floor((estimate.quota - estimate.usage) / 1048576) + ' MiB estimated free.' : ''
  text('documentStatus', (granted ? 'Persistent storage granted. ' : 'Best-effort storage. ') + available)
})
let lock
el('wake').hidden = !supported.wakeLock
click('wake', async () => {
  if (lock) return lock.release()
  lock = await platform.keepAwake()
  if (!lock) return status('Screen lock unavailable.')
  text('wake', 'Allow screen sleep')
  lock.addEventListener('release', () => { lock = undefined; text('wake', 'Keep screen awake') })
})
document.addEventListener('visibilitychange', () => { if (document.hidden) void lock?.release() })
click('export', () => {
  const link = document.createElement('a')
  link.download = 'inspection.txt'
  link.href = URL.createObjectURL(new Blob([draft.value], { type: 'text/plain' }))
  link.click()
  setTimeout(() => URL.revokeObjectURL(link.href), 1000)
})
async function preview(file) {
  const contents = await platform.textPreview(file, 2000)
  if (contents.length > 500 || !row || draft.disabled) return status('Open an editable inspection and use at most 500 characters.')
  if (dirty && !confirm('Replace the unsaved text with this preview?')) return
  draft.value = contents
  dirty = true
  status('Preview only. Review before saving.')
}
el('import').onchange = event => {
  const file = event.target.files?.[0]
  if (file) void preview(file).catch(fail)
}
restore().then(() => platform.onLaunch(file => preview(file).catch(fail), fail)).catch(fail)
