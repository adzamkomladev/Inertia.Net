import { resolvePageComponent } from '@adonisjs/inertia/helpers'
import { createInertiaApp, type ResolvedComponent } from '@inertiajs/react'

// Adonis resolves pages by name from inertia/pages; Inertia hydrates the markup when the first visit was server-rendered.
createInertiaApp({
  resolve: async (name) => {
    const page = await resolvePageComponent(`./pages/${name}.tsx`, import.meta.glob<{ default: ResolvedComponent }>('./pages/**/*.tsx'))
    return page.default
  },
})
