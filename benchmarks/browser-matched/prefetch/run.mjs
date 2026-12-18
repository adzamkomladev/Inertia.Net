import assert from 'node:assert/strict'
import { execFileSync, spawn } from 'node:child_process'
import { createHash } from 'node:crypto'
import { once } from 'node:events'
import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { hostname } from 'node:os'
import { createInterface } from 'node:readline'
import { setTimeout as delay } from 'node:timers/promises'
import { fixture, root, versions } from '../fixtures.mjs'
import { check, dwell, duration, inventory, profiles, schedule } from './check.mjs'
import { verify } from './verify.mjs'

const dir = import.meta.dirname
const require = createRequire(new URL('../../../tests/e2e/package.json', import.meta.url))
const { chromium } = require('playwright')
const mode = process.argv[2]
assert(['--build', '--run', '--resume', '--smoke', '--plan'].includes(mode))
assert.equal(process.argv.length, mode === '--resume' ? 4 : 3)
const smoke = mode === '--smoke'
const windows = schedule(smoke)
const settings = { node: process.version, playwright: require('playwright/package.json').version,
  host: hostname(), profiles, dwell, duration, smoke }
if (mode === '--plan') {
  console.log({ ...settings, windows: windows.length })
  process.exit(0)
}
assert.deepEqual(JSON.parse(execFileSync(process.execPath, [`${root}/fixtures.mjs`, '--inventory'])), inventory)
if (mode === '--build') {
  for (const version of versions)
    execFileSync('dotnet', ['build', 'Prefetch.csproj', '-c', 'Release', `-p:Adapter=${version}`,
      `-p:BaseIntermediateOutputPath=obj/${version}/`, `-p:BaseOutputPath=bin/${version}/`],
    { cwd: dir, stdio: 'inherit' })
  process.exit(0)
}

async function visit(browser, origin, config, saver) {
  const context = await browser.newContext({ serviceWorkers: 'block' })
  try {
    const page = await context.newPage()
    page.setDefaultTimeout(15_000)
    const errors = []
    page.on('pageerror', e => errors.push(e.message))
    page.on('requestfailed', r => errors.push(`${r.url()} ${r.failure().errorText}`))
    page.on('response', r => { if (!r.ok()) errors.push(`${r.status()} ${r.url()}`) })
    page.on('console', m => { if (m.type() === 'error') errors.push(m.text()) })
    if (profiles[config.network]) {
      const session = await context.newCDPSession(page)
      await session.send('Network.enable')
      await session.send('Network.emulateNetworkConditions', profiles[config.network])
    }
    await page.addInitScript(saveData => {
      if (saveData) Object.defineProperty(navigator.connection, 'saveData', { value: true })
      window.violations = []
      document.addEventListener('securitypolicyviolation', e => window.violations.push(e.violatedDirective))
      document.addEventListener('click', () => performance.mark('contacts-click'), { once: true, capture: true })
      const observer = new MutationObserver(() => {
        if (document.querySelector('[data-testid="name"]')) {
          performance.mark('contacts-dom')
          observer.disconnect()
        }
      })
      observer.observe(document, { subtree: true, childList: true })
    }, saver)
    const response = await page.goto(origin)
    assert(response.ok() && response.headers()['content-security-policy'])
    const script = (await response.text()).includes("l.rel='prefetch'")
    await page.waitForFunction(() => performance.getEntriesByName('home-mounted').length &&
      performance.getEntriesByName('first-contentful-paint').length)
    await page.getByTestId('home-title').waitFor()
    await delay(dwell)
    const [next] = await Promise.all([
      page.waitForResponse(r => r.url() === `${origin}/contacts/create`),
      page.getByTestId('nav-contacts').click(),
    ])
    assert.equal(next.headers()['x-inertia'], 'true')
    assert.equal((await next.json()).component, 'Contacts/Create')
    await page.getByTestId('name').waitFor()
    const data = await page.evaluate(() => {
      const time = name => performance.getEntriesByName(name)[0].startTime
      const click = time('contacts-click')
      const links = [...document.querySelectorAll('link[rel=prefetch]')].map(l => {
        if (l.fetchPriority !== 'low') throw Error('Wrong prefetch priority')
        return new URL(l.href).pathname
      })
      const timeline = ['navigation', 'resource'].flatMap(type => performance.getEntriesByType(type)).map(r => ({
        path: new URL(r.name).pathname, type: r.initiatorType, start: r.startTime, end: r.responseEnd,
        transfer: r.transferSize, encoded: r.encodedBodySize, decoded: r.decodedBodySize,
      }))
      return { links, timeline, saveData: navigator.connection.saveData, violations: window.violations,
        fcp: time('first-contentful-paint'), mounted: time('home-mounted'), click, navigation: time('contacts-dom') - click }
    })
    const row = { ...data, script, errors: errors.concat(data.violations) }
    try {
      check(config, row, saver)
    } catch (error) {
      console.error(config, row)
      throw error
    }
    return row
  } finally {
    await context.close()
  }
}

const bin = version => `${dir}/bin/${version}/Release/net10.0`
async function measure(config) {
  const f = fixture(config.client)
  const host = spawn('taskset', ['-c', '0-5', 'dotnet', `${bin(config.version)}/Prefetch.dll`,
    '--urls', 'http://127.0.0.1:0', '--Extension', f.extension, '--Prefetch', config.prefetch], {
    cwd: f.cwd, stdio: ['ignore', 'pipe', 'inherit'],
    env: { ...process.env, DOTNET_ENVIRONMENT: 'Production', ASPNETCORE_ENVIRONMENT: 'Production',
      Logging__LogLevel__Default: 'Warning', 'Logging__LogLevel__Microsoft.Hosting.Lifetime': 'Information' },
  })
  const exited = once(host, 'exit')
  let browser
  try {
    const lines = createInterface({ input: host.stdout })
    const ready = new Promise(resolve => lines.on('line', line => {
      const match = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)
      if (match) resolve(match[1])
      else if (!line.startsWith('info:')) console.error(line)
    }))
    const origin = await Promise.race([ready, exited.then(() => null), delay(30_000, null, { ref: false })])
    assert(origin, 'Host failed to start')
    const warmup = await fetch(origin)
    assert(warmup.ok && (await warmup.text()).includes('/build/'))
    browser = await chromium.launch()
    const visits = []
    const start = performance.now()
    do {
      const data = await visit(browser, origin, config, false)
      visits.push({ ...data, elapsed: performance.now() - start })
    } while (!smoke && (visits.length < 3 || visits.at(-1).elapsed < duration))
    const saver = smoke && config.prefetch === 'on' ? await visit(browser, origin, config, true) : null
    return { config, settings, fingerprint, chromium: browser.version(), visits, saver }
  } finally {
    host.kill()
    await browser?.close()
    await exited
  }
}

assert.match(readFileSync('/proc/self/status', 'utf8'), /^Cpus_allowed_list:\s*6-7$/m, 'Use taskset -c 6-7')
const hash = createHash('sha256').update(JSON.stringify({ settings, inventory, windows }))
for (const file of ['run.mjs', 'check.mjs', 'verify.mjs', '../fixtures.mjs']) hash.update(readFileSync(`${dir}/${file}`))
for (const version of versions)
  for (const dll of ['Prefetch.dll', 'Inertia.Net.dll']) hash.update(readFileSync(`${bin(version)}/${dll}`))
const fingerprint = hash.digest('hex')
mkdirSync(`${dir}/results`, { recursive: true })
const file = `${dir}/results/${smoke ? 'smoke' : 'matched'}-${Date.now()}.jsonl`
const prefix = mode === '--resume' ? readFileSync(process.argv[3], 'utf8') : ''
const complete = prefix.slice(0, prefix.lastIndexOf('\n') + 1)
const rows = verify(complete, smoke, fingerprint)
writeFileSync(file, complete, { flag: 'wx' })
console.log(file)
for (const config of windows.slice(rows.length)) {
  const row = await measure(config)
  assert.equal(row.chromium, rows[0]?.chromium ?? row.chromium)
  appendFileSync(file, JSON.stringify(row) + '\n', { flush: true })
  rows.push(row)
  console.log(config, row.visits.length)
}
