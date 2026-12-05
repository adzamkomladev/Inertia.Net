import { createInertiaApp } from '@inertiajs/svelte'

//#if (quickJsSsr)
// Development only: while Vite runs, Inertia.Net renders pages through this entry. Otherwise QuickJS renders ssr/embedded.js.
//#else
// The SSR entry: @inertiajs/vite wraps this call with the SSR server bootstrap in `vite build --ssr`.
//#endif
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
