import { createInertiaApp } from '@inertiajs/react'
import type { Page } from '@inertiajs/core'
import type { PageObject, SsrRenderResult } from '@brachkow/hono-inertia'
import type { ComponentType } from 'react'
import { renderToString } from 'react-dom/server'

const pages = import.meta.glob<ComponentType>('./pages/**/*.tsx', { import: 'default' })

// honoInertia()'s `ssr` option hands this to inertia({ assets }): pages render in the server's own process (the adapter's default).
export default (page: PageObject): Promise<SsrRenderResult> =>
  createInertiaApp({
    page: page as Page,
    render: renderToString,
    resolve: (name) => pages[`./pages/${name}.tsx`](),
    setup: ({ App, props }) => <App {...props} />,
  })
