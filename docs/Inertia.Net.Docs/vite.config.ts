import fs from 'node:fs'
import nav from './ClientApp/lib/generated-nav.json' with { type: 'json' }
import { createRequire } from 'node:module'
import path from 'node:path'
import inertia from '@inertiajs/vite'
import mdx from '@mdx-js/rollup'
import rehypeShiki from '@shikijs/rehype'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import rehypeSlug from 'rehype-slug'
import remarkFrontmatter from 'remark-frontmatter'
import remarkGfm from 'remark-gfm'
import remarkMdxFrontmatter from 'remark-mdx-frontmatter'
import { defineConfig, type Plugin } from 'vite'

// Inertia.Net reads the dev server origin from wwwroot/hot while the server runs.
function hotFile(): Plugin {
  const file = path.resolve(import.meta.dirname, 'wwwroot/hot')
  const remove = () => fs.rmSync(file, { force: true })
  return {
    name: 'inertia-net-hot-file',
    apply: 'serve',
    configureServer(server) {
      server.httpServer?.once('listening', () => {
        fs.mkdirSync(path.dirname(file), { recursive: true })
        fs.writeFileSync(file, server.resolvedUrls?.local[0] ?? 'http://localhost:5170')
      })
      server.httpServer?.once('close', remove)
      for (const signal of ['SIGINT', 'SIGTERM'] as const) {
        process.once(signal, () => (remove(), process.exit()))
      }
      process.once('exit', remove)
    },
  }
}

const content = () =>
  mdx({
    remarkPlugins: [remarkGfm, remarkFrontmatter, [remarkMdxFrontmatter, { name: 'frontmatter' }]],
    rehypePlugins: [
      rehypeSlug,
      [
        rehypeShiki,
        {
          themes: { light: 'github-light', dark: 'github-dark' },
          defaultColor: false,
          addLanguageClass: true,
          fallbackLanguage: 'text',
        },
      ],
    ],
  })

export default defineConfig(({ command, mode }) => {
  if (command === 'build' && mode === 'embedded-ssr') {
    // ssr/embedded.js: one classic script that QuickJS runs inside the ASP.NET Core process (no Node or Bun at run time).
    // React's legacy string renderer works without Web Streams.
    const reactDom = path.dirname(createRequire(import.meta.url).resolve('react-dom/package.json'))
    return {
      base: '/build/', // the same asset URLs as the client bundle, so hydration matches
      publicDir: false,
      plugins: [content(), react()],
      resolve: { alias: { 'react-dom/server': path.join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js') } },
      define: { 'process.env.NODE_ENV': JSON.stringify('production') },
      build: {
        lib: { entry: 'ClientApp/embedded.tsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
        outDir: 'ssr',
        emptyOutDir: true,
      },
    }
  }

  const sections = new Map(nav.pages.map(page => [
    path.resolve(import.meta.dirname, 'content/docs', page.slug + '.mdx').replaceAll('\\', '/'),
    'docs-' + page.section.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/-$/, ''),
  ]))
  return {
    base: command === 'build' ? '/build/' : '/',
    publicDir: false,
    // In development the Vite dev server renders pages with ClientApp/ssr.tsx.
    plugins: [content(), react(), tailwindcss(), inertia({ ssr: { entry: 'ClientApp/ssr.tsx' } }), hotFile()],
    server: { port: 5170, strictPort: true, origin: 'http://localhost:5170' },
    build: {
      outDir: 'wwwroot/build',
      emptyOutDir: true,
      manifest: true,
      chunkSizeWarningLimit: 1400,
      rolldownOptions: {
        input: 'ClientApp/app.tsx',
        output: {
          codeSplitting: {
            groups: [{ debugName: 'documentation sections', name: id => sections.get(id) ?? null, test: /\.mdx$/, includeDependenciesRecursively: false }],
          },
        },
      },
    },
  }
})
