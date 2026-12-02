import { defineConfig, drivers, store } from '@adonisjs/cache'

// Redis as the cache store, as `node ace add @adonisjs/cache` sets it up. The stock config also puts an in-process layer (L1) in front
// of Redis; it is left out here so that every dashboard read is a Redis round trip, as in the other apps.
const cacheConfig = defineConfig({
  default: 'default',

  stores: {
    default: store().useL2Layer(drivers.redis({ connectionName: 'main' })),
  },
})

export default cacheConfig

declare module '@adonisjs/cache/types' {
  interface CacheStores extends InferStores<typeof cacheConfig> {}
}
