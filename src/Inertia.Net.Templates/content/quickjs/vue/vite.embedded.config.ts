import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'

// ssr/embedded.js for QuickJS: a classic script (IIFE) that sets globalThis.renderInertiaPage. An SSR build, so templates compile to
// string concatenation, targeting webworker so no Node.js export conditions are used.
export default defineConfig({
  publicDir: false,
  plugins: [vue()],
  ssr: { noExternal: true, target: 'webworker' },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: {
    ssr: 'ClientApp/embedded.ts',
    outDir: 'ssr',
    emptyOutDir: true,
    rolldownOptions: { output: { format: 'iife', entryFileNames: 'embedded.js' } },
  },
})
