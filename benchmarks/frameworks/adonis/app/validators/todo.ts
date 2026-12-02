import vine from '@vinejs/vine'
import type { FieldContext, MessagesProviderContact } from '@vinejs/vine/types'
import { ASSIGNEES, MESSAGES } from '#shared/rules'

// The rules of inertia/shared/rules.ts, with one message per field whichever rule failed, so every app answers with the same text.
class FieldMessages implements MessagesProviderContact {
  getMessage(rawMessage: string, _rule: string, field: FieldContext) {
    return MESSAGES[field.name as keyof typeof MESSAGES] ?? rawMessage
  }
}

export const newTodoValidator = vine.create({
  title: vine.string().trim().minLength(3).maxLength(120),
  priority: vine.number().withoutDecimals().min(0).max(4),
  assignee: vine.enum(ASSIGNEES),
  due: vine.date({ formats: ['YYYY-MM-DD'] }).afterOrEqual('2026-01-01').beforeOrEqual('2026-12-31'),
})
newTodoValidator.messagesProvider = new FieldMessages()
