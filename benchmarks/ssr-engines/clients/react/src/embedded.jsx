import { createInertiaApp } from '@inertiajs/react'
import { renderToString } from 'react-dom/server'

const pages = import.meta.glob('./pages/**/*.jsx', { eager: true })
const render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.jsx`] })

// Pass the JSON as a function argument; the application bundle is the only code the host evaluates.
globalThis.renderInertiaPage = async (json) => JSON.stringify(await (await render)(JSON.parse(json), renderToString))
// Same render without the JSON envelope (head joined by newlines, a marker, the body): sizes JSON.stringify's share (--raw-output 1).
globalThis.renderInertiaPageRaw = async (json) => {
  const { head, body } = await (await render)(JSON.parse(json), renderToString)
  return head.join('\n') + '\n<!--inertia-body-->\n' + body
}
