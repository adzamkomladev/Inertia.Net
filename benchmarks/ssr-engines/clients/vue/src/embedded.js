// Embedded entry: the page JSON is a function argument; returns the {head, body} JSON string.
import { createInertiaApp } from '@inertiajs/vue3'
import { renderToString } from 'vue/server-renderer'

const pages = import.meta.glob('./pages/**/*.vue', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.vue`] })

globalThis.renderInertiaPage = async (json) => JSON.stringify(await (await render)(JSON.parse(json), renderToString))
// Same render without the JSON envelope (head joined by newlines, a marker, the body): sizes JSON.stringify's share (--raw-output 1).
globalThis.renderInertiaPageRaw = async (json) => {
  const { head, body } = await (await render)(JSON.parse(json), renderToString)
  return head.join('\n') + '\n<!--inertia-body-->\n' + body
}
