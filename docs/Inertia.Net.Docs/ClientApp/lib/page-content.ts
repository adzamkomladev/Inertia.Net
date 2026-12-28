import { lazy, type ComponentType } from 'react'

export interface DocModule {
  default: ComponentType<{ components?: Record<string, unknown> }>
}

// The two SSR entries fill this registry synchronously before rendering.
export const articles: Record<string, DocModule> = {}
const loaders = import.meta.glob<DocModule>('/content/docs/**/*.mdx')
const key = (slug: string) => `/content/docs/${slug.replace(/^\/|\/$/g, '')}.mdx`

export async function preloadArticle(slug: string) {
  const name = key(slug)
  const load = loaders[name]
  if (load) articles[name] = await load()
}

export function getDocModule(slug: string) {
  const name = key(slug)
  const load = loaders[name]
  if (!articles[name] && load) {
    articles[name] = { default: lazy(load) }
  }
  return articles[name]
}
