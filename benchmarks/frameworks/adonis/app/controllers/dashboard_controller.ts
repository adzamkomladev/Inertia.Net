import type { HttpContext } from '@adonisjs/core/http'
import cache from '@adonisjs/cache/services/main'
import db from '@adonisjs/lucid/services/db'
import Todo from '#models/todo'
import type { AssigneeStats, Stats } from '#shared/types'

async function dashboardStats(): Promise<Stats> {
  const rows = await Todo.query()
    .select('assignee')
    .select(db.raw('count(*)::int AS total'), db.raw('(count(*) FILTER (WHERE done))::int AS done'), db.raw('sum(priority)::int AS priority_sum'))
    .groupBy('assignee')
    .orderBy('assignee')
  const byAssignee: AssigneeStats[] = rows.map((row) => ({
    assignee: row.assignee,
    total: row.$extras.total,
    done: row.$extras.done,
    prioritySum: row.$extras.priority_sum,
  }))
  return { total: byAssignee.reduce((s, r) => s + r.total, 0), done: byAssignee.reduce((s, r) => s + r.done, 0), byAssignee }
}

export default class DashboardController {
  async index({ inertia }: HttpContext) {
    const stats = await cache.getOrSet({ key: 'bench:dashboard', ttl: '60s', factory: dashboardStats })
    return inertia.render('dashboard', { stats })
  }
}
