// The dashboard's 60 s cache in Redis: the usual ioredis get/set with an expiry (the Node apps' shared dashboardStats() is the loader).
import { Redis } from 'ioredis'
import { dashboardStats } from '../ClientApp/shared/server'
import type { Stats } from '../ClientApp/shared/types'

const redis = new Redis(process.env.REDIS_URL!, { lazyConnect: false, maxRetriesPerRequest: 1 })

export async function cachedDashboard(): Promise<Stats> {
  const hit = await redis.get('bench:dashboard')
  if (hit) return JSON.parse(hit) as Stats
  const stats = await dashboardStats()
  await redis.set('bench:dashboard', JSON.stringify(stats), 'EX', 60)
  return stats
}
