// Embedded IIFE bundle to ../../dist/svelte/embedded.js. An SSR build (server-compiled components, like ssr.mjs) emitted as one
// global script. Export conditions: "worker" without "browser" or "node", so `svelte` resolves to its server runtime (the
// "browser" condition would pick the client runtime and every render fails with lifecycle_outside_component).
import { svelte } from '@sveltejs/vite-plugin-svelte'
import { defineConfig } from 'vite'

export default defineConfig({
  publicDir: false,
  plugins: [svelte()],
  ssr: { noExternal: true, target: 'webworker', resolve: { conditions: ['worker', 'module', 'production'] } },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    ssr: 'src/embedded.js',
    outDir: '../../dist/svelte',
    emptyOutDir: false,
    rolldownOptions: { output: { format: 'iife', entryFileNames: 'embedded.js' } },
  },
})
