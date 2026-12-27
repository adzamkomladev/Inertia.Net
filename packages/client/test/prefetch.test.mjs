import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { prefetchReport } from '@inertia-dotnet/client/vite'

test('prefetch sizes exclude loaded assets and count shared CSS and cycles once', t => {
  const outDir = mkdtempSync(join(tmpdir(), 'inertia-vite-'))
  t.after(() => rmSync(outDir, { recursive: true, force: true }))
  mkdirSync(join(outDir, '.vite'))
  const manifest = {
    app: { file: 'app.js', isEntry: true, imports: ['common'], dynamicImports: ['page'] },
    common: { file: 'common.js', css: ['common.css'] },
    page: { file: 'page.js', imports: ['common', 'layout'], dynamicImports: ['details'], css: ['layout.css'] },
    layout: { file: 'layout.js', imports: ['page'], css: ['layout.css'] },
    details: { file: 'details.js', imports: ['layout'] },
  }
  const save = () => writeFileSync(join(outDir, '.vite/manifest.json'), JSON.stringify(manifest))
  save()
  for (const file of ['page.js', 'details.js', 'layout.js', 'layout.css']) writeFileSync(join(outDir, file), '123')
  const rows = prefetchReport({ outDir })
  assert.equal(rows.find(row => row.entry === 'page').bytes, 9)
  assert.deepEqual(prefetchReport({ outDir, loaded: ['app', 'page'] }),
    [{ entry: 'details', bytes: 3, files: ['details.js'] }])
  assert.deepEqual(prefetchReport({ outDir, maxBytes: 8 }), [])
  manifest.details.file = '../outside'
  save()
  assert.throws(() => prefetchReport({ outDir }), /outside/)
})
