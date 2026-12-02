import { BaseModel, column } from '@adonisjs/lucid/orm'

// The seeded todos of shared/schema.sql, read only. `due` is the date as text: the query selects to_char(due_at, 'YYYY-MM-DD') AS due.
export default class Todo extends BaseModel {
  static table = 'todos'

  @column({ isPrimary: true })
  declare id: number

  @column()
  declare title: string

  @column()
  declare done: boolean

  @column()
  declare priority: number

  @column()
  declare assignee: string

  @column()
  declare due: string
}
