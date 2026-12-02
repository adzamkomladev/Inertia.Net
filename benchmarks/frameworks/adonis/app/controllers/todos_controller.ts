import type { HttpContext } from '@adonisjs/core/http'
import { DateTime } from 'luxon'
import db from '@adonisjs/lucid/services/db'
import Submission from '#models/submission'
import Todo from '#models/todo'
import { newTodoValidator } from '#validators/todo'
import { todosQuery } from '#shared/data'

export default class TodosController {
  async index({ inertia, request }: HttpContext) {
    const { perPage, page } = todosQuery(new URLSearchParams(request.qs() as Record<string, string>))
    const todos = await Todo.query()
      .select('id', 'title', 'done', 'priority', 'assignee', db.raw(`to_char(due_at, 'YYYY-MM-DD') AS due`))
      .orderBy([
        { column: 'created_at', order: 'desc' },
        { column: 'id', order: 'desc' },
      ])
      .limit(perPage)
      .offset((page - 1) * perPage)
    return inertia.render('todos/index', { todos: todos.map((todo) => todo.serialize()), page, perPage })
  }

  create({ inertia }: HttpContext) {
    return inertia.render('todos/new', {})
  }

  async store({ request, response }: HttpContext) {
    // A failed validation flashes its errors into the session and redirects back (Adonis's exception handler does that).
    const { title, priority, assignee, due } = await request.validateUsing(newTodoValidator)
    await Submission.create({ title, priority, assignee, dueAt: DateTime.fromJSDate(due) })
    return response.redirect().toPath('/todos/new')
  }
}
