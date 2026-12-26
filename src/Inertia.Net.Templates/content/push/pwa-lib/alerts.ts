import { createPush, pushPermission } from './push'
import { session } from './api'

const message = document.querySelector('[role=status]')!
const failed = () => { message.textContent = 'Check sign-in, permission and server push settings, then retry.' }
async function setup() {
  if (pushPermission() === 'unsupported') return
  const info = await session('/')
  if (!info.publicKey || !info.keyId) return failed()
  const push = createPush({ ...info, registration: await navigator.serviceWorker.ready })
  const check = async () => { message.textContent = await push.reconcile() }
  const enable = document.querySelector<HTMLButtonElement>('#enable')!
  const disable = document.querySelector<HTMLButtonElement>('#disable')!
  enable.onclick = () => push.enable().then(check).catch(failed)
  disable.onclick = () => push.disable().then(check).catch(failed)
  enable.disabled = disable.disabled = false
  window.addEventListener('focus', () => check().catch(failed))
  navigator.serviceWorker.addEventListener('message', event => {
    if (event.data?.type === 'inertia:reconcile') void check().catch(failed)
  })
  await check()
}
setup().catch(failed)
