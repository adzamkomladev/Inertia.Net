import fs from 'node:fs'
import path from 'node:path'
import { build, type Plugin } from 'vite'

export function hotFile(file = path.resolve('wwwroot/hot')): Plugin {
  const remove = () => fs.rmSync(file, { force: true })
  return {
    name: 'inertia-net-hot-file',
    apply: 'serve',
    configureServer(server) {
      server.httpServer?.once('listening', () => {
        fs.mkdirSync(path.dirname(file), { recursive: true })
        fs.writeFileSync(file, server.resolvedUrls?.local[0] ?? 'http://localhost:5173')
      })
      server.httpServer?.once('close', remove)
      for (const signal of ['SIGINT', 'SIGTERM'] as const) {
        process.once(signal, () => { remove(); process.exit() })
      }
      process.once('exit', remove)
    },
  }
}

/** Build a single classic worker without changing Vite's client manifest, assets or SSR output. */
export async function buildWorker(entry = 'ClientApp/sw.ts', outDir = 'wwwroot') {
  await build({
    configFile: false, publicDir: false, build: {
      outDir, emptyOutDir: false, lib: { entry, formats: ['iife'], name: 'InertiaWorker', fileName: () => 'sw.js' },
    },
  })
}
