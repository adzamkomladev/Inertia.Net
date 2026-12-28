import { articles, type DocModule } from './page-content'

// Keep eager MDX imports out of the browser's static dependency graph.
Object.assign(articles, import.meta.glob<DocModule>('/content/docs/**/*.mdx', { eager: true }))
