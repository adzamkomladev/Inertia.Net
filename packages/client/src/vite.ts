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

/** Estimate additional uncompressed JS and CSS bytes per reachable dynamic import after a Vite build. */
export function prefetchReport({ outDir = 'wwwroot/build', loaded, maxBytes = Infinity }: {
  outDir?: string; loaded?: string[]; maxBytes?: number
} = {}) {
  const root = fs.realpathSync(outDir)
  const manifest: import('vite').Manifest = JSON.parse(fs.readFileSync(path.join(root, '.vite/manifest.json'), 'utf8'))
  const entries = loaded ?? Object.keys(manifest).filter(key => manifest[key].isEntry)
  const sizes = new Map<string, number>()
  function size(file: string) {
    if (!sizes.has(file)) {
      const asset = path.resolve(root, file)
      if (!asset.startsWith(root + path.sep) || !fs.realpathSync(asset).startsWith(root + path.sep))
        throw new Error('Asset outside Vite output directory: ' + file)
      sizes.set(file, fs.statSync(asset).size)
    }
    return sizes.get(file)!
  }

  const candidates = new Set<string>()
  function graph(roots: string[]) {
    const files = new Set<string>()
    const pending = new Set(roots)
    for (const key of pending) {
      if (!Object.hasOwn(manifest, key)) throw new Error('Unknown Vite manifest entry: ' + key)
      const chunk = manifest[key]
      files.add(chunk.file)
      for (const file of chunk.css ?? []) files.add(file)
      for (const dependency of chunk.imports ?? []) pending.add(dependency)
      for (const page of chunk.dynamicImports ?? []) candidates.add(page)
    }
    return files
  }
  const present = graph(entries)
  const report = []
  // Iterating the set also discovers nested lazy pages, without charging them to their parent.
  for (const entry of candidates) {
    const files = [...graph([entry])].filter(file => !present.has(file))
    const bytes = files.reduce((total, file) => total + size(file), 0)
    if (files.length && bytes <= maxBytes) report.push({ entry, bytes, files })
  }
  return report.sort((a, b) => a.bytes - b.bytes || a.entry.localeCompare(b.entry))
}
