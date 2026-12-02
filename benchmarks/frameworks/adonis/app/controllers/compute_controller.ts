import type { HttpContext } from '@adonisjs/core/http'
import { compute, computeParallel } from '#shared/compute'
import { computeN } from '#shared/data'

const params = (request: HttpContext['request']) => new URLSearchParams(request.qs() as Record<string, string>)

export default class ComputeController {
  index({ inertia, request }: HttpContext) {
    const n = computeN(params(request))
    return inertia.render('compute', { n, checksum: compute(n), parallel: false })
  }

  async parallel({ inertia, request }: HttpContext) {
    const n = computeN(params(request))
    return inertia.render('compute', { n, checksum: await computeParallel(n), parallel: true })
  }
}
