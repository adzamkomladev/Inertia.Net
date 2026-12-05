import './embedded-globals' // first: the Web APIs QuickJS lacks
import { createInertiaApp } from '@inertiajs/svelte'
import type { Component } from 'svelte'
import { render as renderSvelte } from 'svelte/server'

// The bundle QuickJS runs (Inertia.Net.Ssr.QuickJs): renderInertiaPage(json) returns the JSON text of { head, body }.
const pages = import.meta.glob<{ default: Component }>('./pages/**/*.svelte', { eager: true })
const render = createInertiaApp({ serverHead: true, resolve: (name) => pages[`./pages/${name}.svelte`] })

declare global {
  var renderInertiaPage: (json: string) => Promise<string>
}

globalThis.renderInertiaPage = async (json) => {
  const app = await render // without a DOM, createInertiaApp resolves to the server render function
  if (!app) throw new Error('createInertiaApp did not return a server render function')
  return JSON.stringify(await app(JSON.parse(json), renderSvelte))
}
