import { createInertiaApp } from '@inertiajs/vue3'
//#if (!embeddedSsr)
import createServer from '@inertiajs/vue3/server'
import { renderToString } from 'vue/server-renderer'
//#endif

//#if (embeddedSsr)
// Vite uses this entry for development SSR. The production bundle uses ClientApp/embedded.ts.
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
//#else
const app = createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)

// The SSR entry: `vite build --ssr` writes ssr/ssr.js, which starts this server (the Vite dev server renders without it).
// The port is read when the server starts, so each NodeProcess instance listens on its own INERTIA_SSR_PORT.
createServer(async (page) => (await app)!(page as never, renderToString), {
  host: '127.0.0.1',
  port: Number(process.env.INERTIA_SSR_PORT ?? 13714),
})
//#endif
