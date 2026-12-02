import { resolvePageComponent } from '@adonisjs/inertia/helpers'
import { createInertiaApp, type ResolvedComponent } from '@inertiajs/react'
import ReactDOMServer from 'react-dom/server'

// @adonisjs/inertia imports this bundle into the server process and calls the default export with each page object.
export default function render(page: any) {
  return createInertiaApp({
    page,
    render: ReactDOMServer.renderToString,
    resolve: async (name) => {
      const resolved = await resolvePageComponent(`./pages/${name}.tsx`, import.meta.glob<{ default: ResolvedComponent }>('./pages/**/*.tsx', { eager: true }))
      return resolved.default
    },
    setup: ({ App, props }) => <App {...props} />,
  })
}
