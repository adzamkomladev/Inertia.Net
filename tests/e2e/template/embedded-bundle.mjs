import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { createServer } from 'node:net'
import { setTimeout as delay } from 'node:timers/promises'

// Run from a generated app after building. The harness exercises the exact
// bundle that the scaffold sends to QuickJS or V8 through its Node adapter.
const reservation = createServer().listen(0, '127.0.0.1')
await once(reservation, 'listening')
const { port } = reservation.address()
await new Promise((resolve) => reservation.close(resolve))

const child = spawn(process.execPath, ['ssr-embedded.mjs'], {
  env: { ...process.env, INERTIA_SSR_PORT: String(port) },
  stdio: 'inherit',
})
const exited = once(child, 'exit')
const origin = `http://127.0.0.1:${port}`

try {
  let listening = false
  for (let attempt = 0; attempt < 100; attempt++) {
    assert.equal(child.exitCode, null, 'The Node adapter stopped before serving the bundle')
    const health = await fetch(`${origin}/health`, { signal: AbortSignal.timeout(500) }).catch(() => null)
    if (health?.ok) {
      await health.json()
      listening = true
      break
    }
    await delay(50)
  }
  assert.ok(listening, 'The Node adapter did not become ready')

  const message = 'The generated bundle rendered this page in Node'
  const response = await fetch(`${origin}/render`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      component: 'Home',
      props: { appName: 'Starter', auth: { user: null }, message },
      url: '/',
      version: 'template-probe',
    }),
    signal: AbortSignal.timeout(5000),
  })
  assert.equal(response.status, 200)
  const render = await response.json()
  assert.ok(Array.isArray(render.head))
  assert.match(render.body, /data-server-rendered="true"/)
  assert.ok(render.body.includes(`<p>${message}</p>`), 'The page rendered the supplied prop into markup')
  console.log('The same-bundle Node adapter rendered the scaffold Home page.')
} finally {
  child.kill()
  await exited
}
