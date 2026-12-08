import fs from 'node:fs'
import { createRequire } from 'node:module'
import path from 'node:path'
import inertia from '@inertiajs/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, type Plugin } from 'vite'

// Inertia.Net finds the dev server through a "hot file" (wwwroot/hot) holding its origin; @inertiajs/vite does not write one.
function hotFile(): Plugin {
  const file = path.resolve(import.meta.dirname, 'wwwroot/hot')
  const remove = () => fs.rmSync(file, { force: true })
  return {
    name: 'inertia-net-hot-file',
    apply: 'serve',
    configureServer(server) {
      server.httpServer?.once('listening', () => {
        fs.mkdirSync(path.dirname(file), { recursive: true })
        fs.writeFileSync(file, server.resolvedUrls?.local[0] ?? 'http://localhost:5176')
      })
      server.httpServer?.once('close', remove)
      for (const signal of ['SIGINT', 'SIGTERM'] as const) {
        process.once(signal, () => (remove(), process.exit()))
      }
      process.once('exit', remove)
    },
  }
}

export default defineConfig(({ command, mode }) => {
  if (command === 'build' && mode === 'embedded-ssr') {
    const require = createRequire(import.meta.url)
    const reactDom = path.dirname(require.resolve('react-dom/package.json'))
    return {
      publicDir: false,
      plugins: [react()],
      resolve: {
        alias: {
          'react-dom/server': path.join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js'),
          // The sample shares the scaffold runtime source outside its package directory.
          'core-js': path.dirname(require.resolve('core-js/package.json')),
        },
      },
      define: { 'process.env.NODE_ENV': JSON.stringify('production') },
      build: {
        lib: { entry: 'ClientApp/embedded.tsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
        outDir: 'ssr',
        emptyOutDir: true,
      },
    }
  }

  return {
    base: command === 'build' ? '/build/' : '/',
    publicDir: false,
    plugins: [react(), inertia({ ssr: { entry: 'ClientApp/ssr.tsx' } }), hotFile()],
    server: { port: 5176, strictPort: true },
    build: { outDir: 'wwwroot/build', emptyOutDir: true, manifest: true, rolldownOptions: { input: 'ClientApp/app.tsx' } },
  }
})
