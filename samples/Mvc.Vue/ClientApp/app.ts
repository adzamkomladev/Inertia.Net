import { createInertiaApp } from '@inertiajs/vue3'
import { setupInertiaProps } from '@inertia-dotnet/client/props'
import { live } from './lib/live'

setupInertiaProps({ reuseEarly: true }) // for SkipUnchanged(), SendChangedRows() and o.FetchDeferredPropsEarly

// @inertiajs/vite injects the page resolver (ClientApp/pages/**), the Vue app setup, and hydrates when the page was server-rendered.
createInertiaApp({
  nonce: Array.from(document.scripts).find(script => script.src === import.meta.url)?.nonce,
  serverHead: true, // head tags set on the server with Render(...).WithHead(...)
  live,
})
