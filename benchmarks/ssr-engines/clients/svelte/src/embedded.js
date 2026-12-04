// Embedded entry: the page JSON is a function argument; returns the {head, body} JSON string.
import { createInertiaApp } from '@inertiajs/svelte'
import { render as renderSvelte } from 'svelte/server'

const pages = import.meta.glob('./pages/**/*.svelte', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.svelte`] })

globalThis.renderInertiaPage = async (json) => JSON.stringify(await (await render)(JSON.parse(json), renderSvelte))
// Same render without the JSON envelope (head joined by newlines, a marker, the body): sizes JSON.stringify's share (--raw-output 1).
globalThis.renderInertiaPageRaw = async (json) => {
  const { head, body } = await (await render)(JSON.parse(json), renderSvelte)
  return head.join('\n') + '\n<!--inertia-body-->\n' + body
}
