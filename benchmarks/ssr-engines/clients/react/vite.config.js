// Stock sidecar bundle, as the hosting probe builds it (tests/Inertia.Net.HostingProbe/ClientApp/vite.config.js), to ../../dist/react/ssr.mjs.
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  publicDir: false,
  plugins: [react()],
  ssr: { noExternal: true },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
  build: { outDir: '../../dist/react', emptyOutDir: false, rolldownOptions: { output: { entryFileNames: 'ssr.mjs' } } },
})
