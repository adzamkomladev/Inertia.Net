import { createRequire } from 'node:module'
import path from 'node:path'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// ssr/embedded.js for QuickJS: a classic script (IIFE) that sets globalThis.renderInertiaPage. QuickJS has no Node.js or Web APIs, so
// react-dom/server points at React's legacy string renderer: the public server entries also start the streaming one (Web streams).
const reactDom = path.dirname(createRequire(import.meta.url).resolve('react-dom/package.json'))

export default defineConfig({
  publicDir: false,
  plugins: [react()],
  resolve: { alias: { 'react-dom/server': path.join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js') } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    lib: { entry: 'ClientApp/embedded.tsx', formats: ['iife'], name: 'InertiaSsr', fileName: () => 'embedded.js' },
    outDir: 'ssr',
    emptyOutDir: true,
  },
})
