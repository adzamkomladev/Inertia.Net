// Stock sidecar bundle to ../../dist/vue/ssr.mjs (SSR-compiled templates, every dependency inlined).
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'

export default defineConfig({
  publicDir: false,
  plugins: [vue()],
  ssr: { noExternal: true },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: { outDir: '../../dist/vue', emptyOutDir: false, rolldownOptions: { output: { entryFileNames: 'ssr.mjs' } } },
})
