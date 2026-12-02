import { serve } from '@hono/node-server'
import { serveStatic } from '@hono/node-server/serve-static'
import { Hono } from 'hono'
import { app } from './app'

// The production server, which `vite build` builds into dist/server (run from the app folder: node dist/server/main.js).
const main = new Hono().use('/assets/*', serveStatic({ root: './dist/client' })).route('/', app)

serve({ fetch: main.fetch, port: Number(process.env.PORT ?? 8080) })
