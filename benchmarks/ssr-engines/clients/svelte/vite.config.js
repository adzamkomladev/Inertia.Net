// Stock sidecar bundle to ../../dist/svelte/ssr.mjs (server-compiled components, every dependency inlined).
import { svelte } from '@sveltejs/vite-plugin-svelte'
import { defineConfig } from 'vite'

export default defineConfig({
  publicDir: false,
  plugins: [svelte()],
  ssr: { noExternal: true },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: { outDir: '../../dist/svelte', emptyOutDir: false, rolldownOptions: { output: { entryFileNames: 'ssr.mjs' } } },
})
