import { svelte } from '@sveltejs/vite-plugin-svelte'
import { defineConfig } from 'vite'

// ssr/embedded.js for QuickJS: a classic script (IIFE) that sets globalThis.renderInertiaPage. An SSR build (server-compiled
// components). Export conditions "worker" without "browser" or "node", so `svelte` resolves to its server runtime.
export default defineConfig({
  publicDir: false,
  plugins: [svelte()],
  ssr: { noExternal: true, target: 'webworker', resolve: { conditions: ['worker', 'module', 'production'] } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    ssr: 'ClientApp/embedded.ts',
    outDir: 'ssr',
    emptyOutDir: true,
    rolldownOptions: { output: { format: 'iife', entryFileNames: 'embedded.js' } },
  },
})
