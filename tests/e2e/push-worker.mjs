// Exercise the real compiled worker, with Chrome's local push simulator. No push service or credentials.
import { chromium } from '@playwright/test'
import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { setTimeout as pause } from 'node:timers/promises'

const root = new URL('../../samples/MinimalApi.React/wwwroot/', import.meta.url)
const assets = new Map()
for (const path of ['sw.js', 'pwa/field.html', 'pwa/editor.js', 'icons/192.png'])
  assets.set('/field/' + path, await readFile(new URL(path, root)))
const host = createServer((request, response) => {
  const path = request.url
  const type = path.endsWith('.js') ? 'text/javascript' : path.endsWith('.png') ? 'image/png' : 'text/html'
  response.writeHead(200, { 'Content-Type': type })
  response.end(assets.get(path) ?? '<title>Observer</title>')
})
await new Promise(resolve => host.listen(0, '127.0.0.1', resolve))
const origin = 'http://127.0.0.1:' + host.address().port
const scope = origin + '/field/'
async function until(read) {
  for (let i = 0; i < 80; i++) {
    if (await read()) return
    await pause(100)
  }
  throw new Error('Timed out waiting for ' + read)
}

let browser
try {
  browser = await chromium.launch({ channel: 'chromium' })
  const context = await browser.newContext()
  await context.grantPermissions(['notifications'], { origin })
  const observer = await context.newPage()
  await observer.goto(origin)
  const session = await context.newCDPSession(observer)
  let version
  session.on('ServiceWorker.workerVersionUpdated', ({ versions }) => {
    version = versions.find(item => item.scriptURL === scope + 'sw.js') ?? version
  })
  await session.send('ServiceWorker.enable')
  const app = await context.newPage()
  await app.goto(scope)
  await app.evaluate(async () => {
    await navigator.serviceWorker.register('./sw.js')
    await navigator.serviceWorker.ready
  })
  await app.close()
  await until(() => version?.status === 'activated')
  await session.send('ServiceWorker.stopWorker', { versionId: version.versionId })
  await until(() => version.runningStatus === 'stopped')
  for (const [data, title] of [['{', 'New activity'], ['{"v":1,"kind":"inbox","url":"https://other.invalid"}', 'Inbox updated']]) {
    await session.send('ServiceWorker.deliverPushMessage', { origin, registrationId: version.registrationId, data })
    await until(() => observer.evaluate(async ({ scope, title }) => {
      const registration = await navigator.serviceWorker.getRegistration(scope)
      return (await registration.getNotifications()).some(item => item.title === title && item.tag === 'inertia:inbox')
    }, { scope, title }))
  }
  assert.equal(context.pages().length, 1)
  console.log('PASS stopped worker, closed app, generic and inbox notifications')
} finally {
  await browser?.close()
  host.close()
}
