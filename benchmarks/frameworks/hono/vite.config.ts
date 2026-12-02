import inertia from '@inertiajs/vite'
import { honoInertia } from '@brachkow/hono-inertia/vite-plugin'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The adapter's documented Node setup (https://brachkow.github.io/hono-inertia/guide/ssr): `vite build` builds the client into
// dist/client, then the server (server/main.ts) into dist/server with the client's asset tags and the SSR render function inlined.
export default defineConfig({
  publicDir: false,
  // ssr: false, because the Hono server renders pages itself (no second Inertia SSR process).
  plugins: [react(), inertia({ ssr: false }), honoInertia({ entry: 'ClientApp/app.tsx', ssr: 'ClientApp/ssr.tsx' })],
  // The server bundle inlines its dependencies, so the image needs no node_modules, with production React.
  ssr: { noExternal: true },
  builder: {},
  build: { outDir: 'dist/client' },
  environments: {
    ssr: { define: { 'process.env.NODE_ENV': JSON.stringify('production') }, build: { outDir: 'dist/server', rollupOptions: { input: 'server/main.ts' } } },
  },
})
