//#if (pwa == "offline")
import { installWorker } from './worker'
installWorker(self, {
  revision: '__REVISION__',
  shell: 'pwa/offline.html',
  entries: ['', 'todos'],
  assets: [{ path: 'pwa/offline.html', type: 'text/html' }],
})
//#endif
//#if (push)
import { installPush } from './push'
installPush(self, { inbox: 'dashboard', icon: 'icons/192.png' })
//#endif
