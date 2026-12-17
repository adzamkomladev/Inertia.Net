import inertia from '@inertiajs/vite'
import react from '@vitejs/plugin-react'
import { createRequire } from 'node:module'
import path from 'node:path'
import { defineConfig } from 'vite'

const require = createRequire(import.meta.url)
export default defineConfig(({ command, mode }) => mode === 'embedded-ssr' ? {
  publicDir: false,
  plugins: [react()],
  resolve: { alias: {
    'react-dom/server': path.join(path.dirname(require.resolve('react-dom/package.json')), 'cjs/react-dom-server-legacy.browser.production.js'),
    'core-js': path.dirname(require.resolve('core-js/package.json')),
  } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    lib: { entry: 'ClientApp/embedded.tsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
    outDir: 'ssr', emptyOutDir: true,
  },
} : ({
  base: command === 'build' ? '/build/' : '/',
  publicDir: false,
  plugins: [react(), inertia({ ssr: { entry: 'ClientApp/ssr.tsx', sourcemap: false } })],
  server: { host: '0.0.0.0', port: 5173, strictPort: true },
  build: { outDir: 'wwwroot/build', emptyOutDir: true, manifest: true, rolldownOptions: { input: 'ClientApp/app.tsx' } },
}))
