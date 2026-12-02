import type { HttpContext } from '@adonisjs/core/http'
import { features } from '#shared/data'

export default class HomeController {
  index({ inertia }: HttpContext) {
    return inertia.render('home', { features })
  }
}
