import { BaseModel, column } from '@adonisjs/lucid/orm'
import type { DateTime } from 'luxon'

// Where POST /todos writes (created_at has a database default).
export default class Submission extends BaseModel {
  static table = 'submissions'

  @column({ isPrimary: true })
  declare id: number

  @column()
  declare title: string

  @column()
  declare priority: number

  @column()
  declare assignee: string

  @column.date({ columnName: 'due_at' })
  declare dueAt: DateTime
}
