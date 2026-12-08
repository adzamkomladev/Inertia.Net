import fs from 'node:fs'
//#if (embeddedSsr)
import { createRequire } from 'node:module'
//#endif
import path from 'node:path'
import inertia from '@inertiajs/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, type Plugin } from 'vite'

// Inertia.Net finds the dev server through a "hot file" (wwwroot/hot) holding its origin, like laravel-vite-plugin does.
// @inertiajs/vite does not write one, so this writes it while the dev server runs.
function hotFile(): Plugin {
  const file = path.resolve(import.meta.dirname, 'wwwroot/hot')
  const remove = () => fs.rmSync(file, { force: true })
  return {
    name: 'inertia-net-hot-file',
    apply: 'serve',
    configureServer(server) {
      server.httpServer?.once('listening', () => {
        fs.mkdirSync(path.dirname(file), { recursive: true })
        fs.writeFileSync(file, server.resolvedUrls?.local[0] ?? 'http://localhost:5173')
      })
      server.httpServer?.once('close', remove)
      for (const signal of ['SIGINT', 'SIGTERM'] as const) {
        process.once(signal, () => (remove(), process.exit()))
      }
      process.once('exit', remove)
    },
  }
}

//#if (nodeSsr)
export default defineConfig(({ command, isSsrBuild }) => ({
  // Dev: assets come from the Vite origin; build: from the app's /build/ path.
  base: command === 'build' ? '/build/' : '/',
  publicDir: false,
  // vite build --ssr writes ssr/ssr.js, a Node server for the app's SSR renders (port 13714 unless INERTIA_SSR_PORT is set).
  plugins: [
    react(),
    inertia({
      ssr: { entry: 'ClientApp/ssr.tsx', host: '127.0.0.1', port: Number(process.env.INERTIA_SSR_PORT ?? 13714), sourcemap: false },
    }),
    hotFile(),
  ],
  server: { port: 5173, strictPort: true },
  build: isSsrBuild
    ? { outDir: 'ssr', emptyOutDir: true }
    : {
        outDir: 'wwwroot/build',
        emptyOutDir: true,
        manifest: true,
        rolldownOptions: { input: 'ClientApp/app.tsx' },
      },
}))
//#elseif (embeddedSsr)
export default defineConfig(({ command, mode }) => {
  if (command === 'build' && mode === 'embedded-ssr') {
    // Both embedded engines load the same self-contained classic script.
    // React's legacy string renderer works in an environment without Web Streams.
    const reactDom = path.dirname(createRequire(import.meta.url).resolve('react-dom/package.json'))
    return {
      publicDir: false,
      plugins: [react()],
      resolve: { alias: { 'react-dom/server': path.join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js') } },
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
    server: { port: 5173, strictPort: true },
    build: {
      outDir: 'wwwroot/build',
      emptyOutDir: true,
      manifest: true,
      rolldownOptions: { input: 'ClientApp/app.tsx' },
    },
  }
})
//#else
export default defineConfig(({ command }) => ({
  // Dev: assets come from the Vite origin; build: from the app's /build/ path.
  base: command === 'build' ? '/build/' : '/',
  publicDir: false,
  plugins: [react(), inertia(), hotFile()],
  server: { port: 5173, strictPort: true },
  build: {
    outDir: 'wwwroot/build',
    emptyOutDir: true,
    manifest: true,
    rolldownOptions: { input: 'ClientApp/app.tsx' },
  },
}))
//#endif
