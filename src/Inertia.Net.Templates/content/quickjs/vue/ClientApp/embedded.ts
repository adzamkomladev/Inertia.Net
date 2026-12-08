import './embedded-globals'
import { createInertiaApp } from '@inertiajs/vue3'
import type { DefineComponent } from 'vue'
import { renderToString } from 'vue/server-renderer'
import { registerEmbeddedRender } from './embedded-runtime'

const pages = import.meta.glob<{ default: DefineComponent }>('./pages/**/*.vue', { eager: true })
const render = createInertiaApp({ serverHead: true, resolve: (name) => pages[`./pages/${name}.vue`] })

type Page = Parameters<Exclude<Awaited<typeof render>, void>>[0]
registerEmbeddedRender<Page>(async (page) => {
  const app = await render
  if (!app) throw new Error('createInertiaApp did not return a server render function')
  return app(page, renderToString)
})
