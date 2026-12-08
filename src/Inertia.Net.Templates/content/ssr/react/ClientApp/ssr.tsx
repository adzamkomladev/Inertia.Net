import { createInertiaApp } from '@inertiajs/react'

//#if (embeddedSsr)
// Vite uses this entry for development SSR. The production bundle uses ClientApp/embedded.tsx.
//#else
// The SSR entry: @inertiajs/vite wraps this call with the SSR server bootstrap in `vite build --ssr`.
//#endif
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
