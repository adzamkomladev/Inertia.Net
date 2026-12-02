import type { HttpContext } from '@adonisjs/core/http'
import cache from '@adonisjs/cache/services/main'
import db from '@adonisjs/lucid/services/db'
import type { AssigneeStats, Stats } from '#shared/types'

async function dashboardStats(): Promise<Stats> {
  // A plain query: Lucid would hydrate the `done` alias into the model's own boolean column instead of $extras.
  const rows = await db
    .from('todos')
    .select('assignee')
    .select(db.raw('count(*)::int AS total'), db.raw('(count(*) FILTER (WHERE done))::int AS done'), db.raw('sum(priority)::int AS priority_sum'))
    .groupBy('assignee')
    .orderBy('assignee')
  const byAssignee: AssigneeStats[] = rows.map((row) => ({
    assignee: row.assignee,
    total: row.total,
    done: row.done,
    prioritySum: row.priority_sum,
  }))
  return { total: byAssignee.reduce((s, r) => s + r.total, 0), done: byAssignee.reduce((s, r) => s + r.done, 0), byAssignee }
}

export default class DashboardController {
  async index({ inertia }: HttpContext) {
    const stats = await cache.getOrSet({ key: 'bench:dashboard', ttl: '60s', factory: dashboardStats })
    return inertia.render('dashboard', { stats })
  }
}
