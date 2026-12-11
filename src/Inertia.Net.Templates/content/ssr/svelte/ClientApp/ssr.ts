import { createInertiaApp } from '@inertiajs/svelte'
//#if (!embeddedSsr)
import createServer from '@inertiajs/svelte/server'
import { render } from 'svelte/server'
//#endif

//#if (embeddedSsr)
// Vite uses this entry for development SSR. The production bundle uses ClientApp/embedded.ts.
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
//#else
const app = createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)

// The SSR entry: `vite build --ssr` writes ssr/ssr.js, which starts this server (the Vite dev server renders without it).
// The port is read when the server starts, so each NodeProcess instance listens on its own INERTIA_SSR_PORT.
createServer(async (page) => (await app)!(page as never, render), {
  host: '127.0.0.1',
  port: Number(process.env.INERTIA_SSR_PORT ?? 13714),
})
//#endif
