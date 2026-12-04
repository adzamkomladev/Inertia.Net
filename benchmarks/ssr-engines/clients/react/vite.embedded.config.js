// Embedded IIFE bundle (globalThis.renderInertiaPage) to ../../dist/react/embedded.js; no Node or Web APIs needed.
import { createRequire } from 'node:module'
import { dirname, join } from 'node:path'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// React 19's public browser/edge server entries also initialize the streaming renderer (Web streams, TextEncoder);
// the legacy string renderer needs neither Node nor streams.
const require = createRequire(import.meta.url)
const reactDom = dirname(require.resolve('react-dom/package.json'))

export default defineConfig({
  publicDir: false,
  plugins: [react()],
  resolve: { alias: { 'react-dom/server': join(reactDom, 'cjs/react-dom-server-legacy.browser.production.js') } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    lib: { entry: 'src/embedded.jsx', formats: ['iife'], name: 'EmbeddedSsr', fileName: () => 'embedded.js' },
    outDir: '../../dist/react',
    emptyOutDir: false,
  },
})
