// Embedded IIFE bundle to ../../dist/vue/embedded.js. An SSR build (so templates compile to string concatenation, like ssr.mjs),
// targeting webworker so no `node` export conditions are used, and emitted as one global script.
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'

export default defineConfig({
  publicDir: false,
  plugins: [vue()],
  ssr: { noExternal: true, target: 'webworker' },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    ssr: 'src/embedded.js',
    outDir: '../../dist/vue',
    emptyOutDir: false,
    rolldownOptions: { output: { format: 'iife', entryFileNames: 'embedded.js' } },
  },
})
