import { installWorker, offline, savedPublic, savePublic } from '../../packages/client/dist/pwa.js'
import { installPush } from '../../packages/client/dist/push.js'

installPush(self, { inbox: 'live', icon: 'icons/192.png' })
installWorker(self, {
  revision: '__REVISION__',
  shell: 'pwa/field.html',
  entries: ['', 'live'],
  recover: ['users', 'feed'],
  assets: [
    { path: 'pwa/field.html', type: 'text/html' },
    { path: 'pwa/editor.js', type: 'text/javascript' },
    { path: 'icons/192.png', type: 'image/png' },
  ],
  async periodic() {
    const path = 'pwa/manual.txt'
    if ((await savedPublic('/')).some(doc => doc.url === new URL(path, self.registration.scope).href))
      await savePublic('/', path)
  },
  async sync() {
    const { partition } = await offline.session('/')
    const work = await offline.openWorkspace({ base: '/', partition, view: 'inspections', writable: true, respectPartitionRetryAfter: true, returnSnapshot: true })
    try {
      await work.flush(false)
      if ((await work.list()).some(row => row.pending && ![401, 403, 409, 412, 419, 422].includes(row.pending.status))) {
        throw new Error('Pending work')
      }
    } finally { work.close() }
  },
})
