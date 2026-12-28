import './embedded-globals'
import './lib/server-articles'
import { createInertiaApp } from '@inertiajs/react'
import type { ComponentType } from 'react'
import { renderToString } from 'react-dom/server'
import { registerEmbeddedRender } from './embedded-runtime'

// The production SSR bundle (ssr/embedded.js), rendered by QuickJS inside the ASP.NET Core process.
const pages = import.meta.glob<{ default: ComponentType }>('./pages/**/*.tsx', { eager: true })
const render = createInertiaApp({ serverHead: true, resolve: (name) => pages[`./pages/${name}.tsx`] })

type Page = Parameters<Exclude<Awaited<typeof render>, void>>[0]
registerEmbeddedRender<Page>(async (page) => {
  const app = await render
  if (!app) throw new Error('createInertiaApp did not return a server render function')
  return app(page, renderToString)
})
