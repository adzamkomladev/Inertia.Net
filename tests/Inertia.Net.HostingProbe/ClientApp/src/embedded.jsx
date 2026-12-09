import '../../../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-globals'
import { registerEmbeddedRender } from '../../../../src/Inertia.Net.Templates/content/quickjs/common/ClientApp/embedded-runtime'
import { createInertiaApp } from '@inertiajs/react'
import { renderToString } from 'react-dom/server'

const pages = import.meta.glob('./pages/**/*.jsx', { eager: true })
const render = createInertiaApp({ serverHead: true, resolve: (name) => pages[`./pages/${name}.jsx`] })

registerEmbeddedRender(async (page) => (await render)(page, renderToString))
