import adonisjs from '@adonisjs/vite/client'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [
    react(),
    // The SSR entry is bundled too; @adonisjs/inertia imports it into the server process (no separate SSR server).
    adonisjs({ entryPoints: ['inertia/app.tsx'], serverEntryPoints: ['inertia/ssr.tsx'], reload: ['resources/views/**/*.edge'] }),
  ],
  resolve: { alias: { '~/': `${import.meta.dirname}/inertia/` } },
})
