import '../../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-globals'
import { createInertiaApp } from '@inertiajs/react'
import type { ComponentType } from 'react'
import { renderToString } from 'react-dom/server'
import { registerEmbeddedRender } from '../../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-runtime'

// The same bundle is loaded by embedded engines and the Node sidecar.
const pages = import.meta.glob<{ default: ComponentType }>('./pages/**/*.tsx', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.tsx`] })

registerEmbeddedRender<Parameters<Exclude<Awaited<typeof render>, void>>[0]>(async (page) => {
  const app = await render // without a DOM, createInertiaApp resolves to the server render function
  if (!app) throw new Error('createInertiaApp did not return a server render function')
  return app(page, renderToString)
})
