import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { cpSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { resolve } from 'node:path'

export const root = import.meta.dirname
export const versions = ['1.13.8', '1.14.0']
const recordedRevision = '50d14d1283be42f6cae5e1ff4e8b5414b7190edc'
export const clients = {
  react: ['MinimalApi.React', 'tsx'],
  vue: ['Mvc.Vue', 'vue'],
  svelte: ['FastEndpoints.Svelte', 'svelte'],
}

// Only change the copied Home component. The mark runs after mount, never on the server.
function instrument(source, client) {
  const mark = `performance.mark('home-mounted')`
  const [before, after] = {
    react: ['function Home() {', `function Home() {\n  useEffect(() => { ${mark} }, [])`],
    vue: ['<script setup lang="ts">', `<script setup lang="ts">\nimport { onMounted } from 'vue'\nonMounted(() => { ${mark} })`],
    svelte: ['<script lang="ts">', `<script lang="ts">\n  import { onMount } from 'svelte'\n  onMount(() => { ${mark} })`],
  }[client]
  assert(source.includes(before), `Home changed: ${client}`)
  return (client === 'react' ? `import { useEffect } from 'react'\n` : '') + source.replace(before, after)
}

export function fixture(client, checkOnly = false) {
  const [sample, extension] = clients[client]
  const cwd = resolve(root, 'obj', client)
  const dir = checkOnly ? resolve(root, '../../samples', sample) : cwd
  const build = `${dir}/wwwroot/build`
  const manifestPath = `${build}/.vite/manifest.json`
  const manifest = JSON.parse(readFileSync(manifestPath))
  const entry = Object.keys(manifest).find(k => manifest[k].isEntry)
  const home = `ClientApp/pages/Home.${extension}`
  const contacts = `ClientApp/pages/Contacts/Create.${extension}`
  const integrity = {}
  for (const chunk of Object.values(manifest)) {
    const hash = createHash('sha384').update(readFileSync(`${build}/${chunk.file}`)).digest('base64')
    integrity[`/build/${chunk.file}`] = chunk.integrity = `sha384-${hash}`
  }
  const files = new Set()
  function visit(key) {
    const { file, imports = [] } = manifest[key]
    const path = `/build/${file}`
    if (files.has(path) || !file.endsWith('.js')) return
    files.add(path)
    imports.forEach(visit)
  }
  visit(entry)
  const hints = { entry: [...files].slice(1) }
  hints.page = [...hints.entry, `/build/${manifest[home].file}`]
  visit(home)
  hints.static = [...files].slice(1)
  const initial = [...files]
  visit(contacts)
  const later = [...files].slice(initial.length)
  assert(hints.static.length > hints.page.length && later.length > 0)
  const template = `<!doctype html><html lang="en"><head><meta charset="utf-8">
<link rel="icon" href="data:,">
@inertiaHead
@vite("${entry}")
</head><body>@inertia</body></html>`
  const manual = hints.static.filter(path => !hints.page.includes(path))
    .map(path => `<link rel="modulepreload" href="${path}" integrity="${integrity[path]}">`).join('\n')
  return { cwd, extension, manifestPath, manifest, integrity, hints, initial, later, template, manual }
}

function prepare(samples, check) {
  for (const [client, [sample, ext]] of Object.entries(clients)) {
    const src = resolve(samples, sample)
    const dest = resolve(root, 'obj', client)
    const home = `ClientApp/pages/Home.${ext}`
    const source = instrument(readFileSync(`${src}/${home}`, 'utf8'), client)
    if (!check) {
      mkdirSync(dest, { recursive: true })
      for (const file of ['ClientApp', 'package.json', 'package-lock.json', 'scripts', 'tsconfig.json', 'vite.config.ts'])
        cpSync(`${src}/${file}`, `${dest}/${file}`, { recursive: true })
      writeFileSync(`${dest}/${home}`, source)
      const options = { cwd: dest, stdio: 'inherit', env: { ...process.env, INERTIA_SSR: '1', INERTIA_SSR_PORT: '13714' } }
      execFileSync('npm', ['ci'], options)
      execFileSync('npm', ['run', 'build'], options)
    }
    const f = fixture(client, check)
    console.log(client, f.hints, f.later)
    if (!check) {
      writeFileSync(f.manifestPath, JSON.stringify(f.manifest))
      writeFileSync(`${dest}/app.html`, f.template)
      writeFileSync(`${dest}/manual.html`, f.template.replace('</head>', `${f.manual}\n</head>`))
    }
  }
}

if (import.meta.main) {
  if (process.argv[2] === '--inventory') {
    const inventory = {}
    for (const client of Object.keys(clients)) {
      const f = fixture(client)
      assert.deepEqual(JSON.parse(readFileSync(f.manifestPath)), f.manifest)
      assert.equal(readFileSync(`${f.cwd}/app.html`, 'utf8'), f.template)
      assert.equal(readFileSync(`${f.cwd}/manual.html`, 'utf8'), f.template.replace('</head>', `${f.manual}\n</head>`))
      const packages = JSON.parse(readFileSync(`${f.cwd}/package-lock.json`)).packages
      const adapter = client === 'vue' ? 'vue3' : client
      const names = [client, 'vite', '@inertiajs/core', '@inertiajs/vite', `@inertiajs/${adapter}`]
      inventory[client] = {
        packages: Object.fromEntries(names.map(name => [name, packages[`node_modules/${name}`].version])),
        hints: f.hints, initial: f.initial, later: f.later, integrity: f.integrity,
      }
    }
    console.log(JSON.stringify(inventory, null, 2))
    process.exit(0)
  }
  const check = process.argv[2] === '--check'
  const recorded = process.argv[2] === '--build-recorded'
  assert(check || recorded || process.argv[2] === '--build', 'Use --check, --build, --build-recorded or --inventory')
  if (recorded) {
    const dir = mkdtempSync(resolve(tmpdir(), 'browser-matched-'))
    try {
      const paths = Object.values(clients).map(([sample]) => `samples/${sample}`)
      const archive = execFileSync('git', ['archive', recordedRevision, ...paths], { cwd: resolve(root, '../..') })
      execFileSync('tar', ['-xf', '-', '-C', dir], { input: archive })
      prepare(resolve(dir, 'samples'), false)
    } finally {
      rmSync(dir, { recursive: true, force: true })
    }
  } else {
    prepare(resolve(root, '../../samples'), check)
  }
  if (!check) for (const version of versions) {
    execFileSync('dotnet', ['build', 'BrowserMatched.csproj', '-c', 'Release', `-p:Adapter=${version}`,
      `-p:BaseIntermediateOutputPath=obj/${version}/`, `-p:BaseOutputPath=bin/${version}/`],
    { cwd: root, stdio: 'inherit' })
  }
}
