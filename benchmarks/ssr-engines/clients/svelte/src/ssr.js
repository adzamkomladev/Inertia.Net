// Stock sidecar entry, as for React: Inertia's render server on INERTIA_SSR_PORT, loopback only. Runs under Node or Bun.
import { createInertiaApp } from '@inertiajs/svelte'
import createServer from '@inertiajs/svelte/server'
import { render as renderSvelte } from 'svelte/server'

const pages = import.meta.glob('./pages/**/*.svelte', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.svelte`] })

createServer(async (page) => (await render)(page, renderSvelte), {
  port: Number(process.env.INERTIA_SSR_PORT ?? 13714),
  host: '127.0.0.1',
})
