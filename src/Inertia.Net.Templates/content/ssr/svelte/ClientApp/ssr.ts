import { createInertiaApp } from '@inertiajs/svelte'

// The SSR entry: @inertiajs/vite wraps this call with the SSR server bootstrap in `vite build --ssr`.
createInertiaApp({ serverHead: true }) // head tags set on the server with Render(...).WithHead(...)
