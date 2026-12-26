import { build } from 'vite'
import { createHash } from 'node:crypto'
import { readFileSync, writeFileSync } from 'node:fs'

async function bundle(entry, file) {
  await build({
    configFile: false, publicDir: false,
    build: { outDir: 'wwwroot', emptyOutDir: false,
      lib: { entry, name: 'WorkerBundle', formats: ['iife'], fileName: () => file } },
  })
}
await bundle('pwa-lib/sw.ts', 'sw.js')
const revision = createHash('sha256').update(readFileSync('wwwroot/sw.js'))
//#if (pwa == "offline")
revision.update(readFileSync('wwwroot/pwa/offline.html'))
//#endif
writeFileSync('wwwroot/sw.js', readFileSync('wwwroot/sw.js', 'utf8').replace('__REVISION__', revision.digest('hex')))
//#if (push)
await bundle('pwa-lib/alerts.ts', 'pwa/alerts.js')
//#endif
