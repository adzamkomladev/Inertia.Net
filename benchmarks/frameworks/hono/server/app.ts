// The benchmark app on Hono (benchmarks/frameworks/README.md): the same routes, data and React pages as the other apps, written with
// Hono, @brachkow/hono-inertia (the Inertia v3 adapter), Drizzle on node-postgres, ioredis and zod.
import { inertia, inertiaValidator } from '@brachkow/hono-inertia'
import { Hono } from 'hono'
import { csrf } from 'hono/csrf'
import * as assets from 'virtual:hono-inertia/assets'
import { z } from 'zod'
import { ASSIGNEES, MESSAGES } from '../ClientApp/shared/rules'
import { computeOnPool, computeSequential, home, submissionsTable, todos } from '../ClientApp/shared/server'
import { cachedDashboard } from './cache'
import { swr } from './swr'

// The rules of shared/ts/rules.ts, one message per field whatever check failed (the same schema as shared/ts/server.ts).
const newTodo = z.preprocess(
  // A body that is not a JSON object fails every field.
  (body) => (body !== null && typeof body === 'object' && !Array.isArray(body) ? body : {}),
  z.object({
    title: z.string(MESSAGES.title).trim().min(3, MESSAGES.title).max(120, MESSAGES.title),
    priority: z.int(MESSAGES.priority).min(0, MESSAGES.priority).max(4, MESSAGES.priority),
    assignee: z.enum(ASSIGNEES, MESSAGES.assignee),
    due: z.iso.date(MESSAGES.due).refine((d) => d >= '2026-01-01' && d <= '2026-12-31', MESSAGES.due),
  }),
)

// The pool shared/ts/server.ts opened (one per process, as in the other Node apps).
const db = globalThis.__benchDb!

const query = (c: { req: { url: string } }) => new URL(c.req.url).searchParams

// Tuned: pages 60 s, todo lists 10 s (stale while refreshing). Compute and the form post are never cached.
const ttl = (path: string) => (path === '/todos' ? 10 : path === '/' || path === '/dashboard' || path === '/todos/new' ? 60 : 0)

export const app = new Hono()
  // Origin check for form posts (Hono's csrf middleware, as the adapter's security guide recommends). It has no XSRF-TOKEN cookie, and it
  // only inspects form content types, so these JSON posts pass through it.
  .use(csrf())
  .use(process.env.BENCH_TUNED === '1' ? swr((r): Promise<Response> => Promise.resolve(app.fetch(r)), ttl) : async (_c, next) => next())
  .use(
    inertia({
      assets,
      // SPA mode: no server rendering, the client renders the first visit.
      ssr: process.env.BENCH_SSR === '1' ? undefined : { enabled: false },
      // Signs the cookie session that carries validation errors across the redirect back to the form.
      session: { secret: process.env.SESSION_SECRET ?? 'bench-only-session-secret-0123456789abcdef' },
    }),
  )
  .get('/', (c) => c.var.inertia.render('Home', home()))
  .get('/todos', async (c) => c.var.inertia.render('Todos', await todos(query(c))))
  .get('/dashboard', async (c) => c.var.inertia.render('Dashboard', { stats: await cachedDashboard() }))
  .get('/todos/new', (c) => c.var.inertia.render('Todos/New'))
  // Invalid: back to the form with the errors in the session. Valid: insert, then back to the form.
  .post('/todos', inertiaValidator('json', newTodo), async (c) => {
    const { title, priority, assignee, due } = c.req.valid('json')
    await db.insert(submissionsTable).values({ title, priority, assignee, dueAt: due })
    return c.redirect('/todos/new', 303)
  })
  .get('/compute', (c) => c.var.inertia.render('Compute', computeSequential(query(c))))
  .get('/compute/parallel', async (c) => c.var.inertia.render('Compute', await computeOnPool(query(c))))
