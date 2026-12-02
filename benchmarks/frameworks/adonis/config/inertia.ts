import env from '#start/env'
import { defineConfig } from '@adonisjs/inertia'

export default defineConfig({
  // BENCH_SSR=1 renders first visits on the server: the bundle built from inertia/ssr.tsx is imported into this process.
  ssr: { enabled: env.get('BENCH_SSR') === true, entrypoint: 'inertia/ssr.tsx' },
})
