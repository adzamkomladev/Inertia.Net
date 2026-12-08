import { createInertiaApp } from '@inertiajs/svelte'

//#if (embeddedSsr)
// Vite uses this entry for development SSR. The production bundle uses ClientApp/embedded.ts.
//#else
// The SSR entry: @inertiajs/vite wraps this call with the SSR server bootstrap in `vite build --ssr`.
//#endif
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
