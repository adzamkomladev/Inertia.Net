import env from '#start/env'
import { defineConfig } from '@adonisjs/lucid'

export default defineConfig({
  connection: 'pg',
  connections: {
    pg: {
      client: 'pg',
      connection: env.get('DATABASE_URL'),
      // The same pool size as the other apps (ten connections).
      pool: { min: 0, max: 10 },
    },
  },
})
