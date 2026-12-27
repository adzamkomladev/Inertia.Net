// A separate stable worker and public shell, outside Vite's normal Inertia asset manifest.
import { createHash } from 'node:crypto'
import { cpSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { createRequire } from 'node:module'
const { build } = createRequire(process.cwd() + '/package.json')('vite')
import { buildWorker, prefetchReport } from '../../packages/client/dist/vite.js'

mkdirSync('artifacts', { recursive: true })
writeFileSync('artifacts/prefetch.json', JSON.stringify(prefetchReport(), null, 2) + '\n')

mkdirSync('wwwroot/pwa', { recursive: true })
cpSync('../Pwa/field.html', 'wwwroot/pwa/field.html')
cpSync('../../src/Inertia.Net.Templates/content/manifest/wwwroot/icons', 'wwwroot/icons', { recursive: true })
const docs = JSON.parse(readFileSync('../../docs/Inertia.Net.Docs/ClientApp/lib/generated-search.json', 'utf8'))
writeFileSync('wwwroot/pwa/manual.txt', docs.map(page => page.title + '\n\n' + page.body).join('\n\n'))
await build({
  configFile: false, publicDir: false,
  build: { outDir: 'wwwroot/pwa', emptyOutDir: false,
    lib: { entry: '../Pwa/editor.js', formats: ['iife'], name: 'FieldNotes', fileName: () => 'editor.js' } },
})
await buildWorker('../Pwa/sw.js')
const revision = createHash('sha256')
for (const path of ['sw.js', 'pwa/editor.js', 'pwa/field.html', 'icons/192.png']) revision.update(readFileSync('wwwroot/' + path))
writeFileSync('wwwroot/sw.js', readFileSync('wwwroot/sw.js', 'utf8').replace('__REVISION__', revision.digest('hex')))
