import { hotFile } from '@inertia-dotnet/client/vite'
import inertia from '@inertiajs/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig(({ command, isSsrBuild }) => ({
  // Dev: assets come from the Vite origin; build: from the app's /build/ path.
  base: command === 'build' ? '/build/' : '/',
  publicDir: false,
  resolve: { dedupe: ['@inertiajs/core', '@microsoft/signalr'] },
  plugins: [react(), inertia({ ssr: { entry: 'ClientApp/ssr.tsx', host: '127.0.0.1', port: Number(process.env.INERTIA_SSR_PORT ?? 13714), sourcemap: false } }), hotFile()],
  server: { port: 5173, strictPort: true },
  build: isSsrBuild
    ? { outDir: 'ssr', emptyOutDir: true }
    : {
        outDir: 'wwwroot/build',
        emptyOutDir: true,
        manifest: true,
        rolldownOptions: { input: 'ClientApp/app.tsx' },
      },
}))
