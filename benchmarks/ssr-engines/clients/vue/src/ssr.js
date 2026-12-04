// Stock sidecar entry, as for React: Inertia's render server on INERTIA_SSR_PORT, loopback only. Runs under Node or Bun.
import { createInertiaApp } from '@inertiajs/vue3'
import createServer from '@inertiajs/vue3/server'
import { renderToString } from 'vue/server-renderer'

const pages = import.meta.glob('./pages/**/*.vue', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.vue`] })

createServer(async (page) => (await render)(page, renderToString), {
  port: Number(process.env.INERTIA_SSR_PORT ?? 13714),
  host: '127.0.0.1',
})
