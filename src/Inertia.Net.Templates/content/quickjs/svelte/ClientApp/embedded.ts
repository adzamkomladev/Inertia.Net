import './embedded-globals'
import { createInertiaApp } from '@inertiajs/svelte'
import type { Component } from 'svelte'
import { render as renderSvelte } from 'svelte/server'
import { registerEmbeddedRender } from './embedded-runtime'

const pages = import.meta.glob<{ default: Component }>('./pages/**/*.svelte', { eager: true })
const render = createInertiaApp({ serverHead: true, resolve: (name) => pages[`./pages/${name}.svelte`] })

type Page = Parameters<Exclude<Awaited<typeof render>, void>>[0]
registerEmbeddedRender<Page>(async (page) => {
  const app = await render
  if (!app) throw new Error('createInertiaApp did not return a server render function')
  return app(page, renderSvelte)
})
