import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { createHash } from 'node:crypto'
import { appendFileSync, globSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { hostname } from 'node:os'
import { createInterface } from 'node:readline'
import { setTimeout as delay } from 'node:timers/promises'
import { clients, fixture, root, versions } from './fixtures.mjs'
import { recover } from './resume.mjs'

const require = createRequire(new URL('../../tests/e2e/package.json', import.meta.url))
const { chromium } = require('playwright')
const profiles = {
  unconstrained: null,
  constrained: { offline: false, latency: 80, downloadThroughput: 1_250_000, uploadThroughput: 625_000 },
}
const smoke = process.argv[2] === '--smoke'
const plan = process.argv[2] === '--plan'
const resume = process.argv[2] === '--resume'
assert(smoke || plan || resume || process.argv[2] === '--run', 'Use --plan, --smoke, --run or --resume FILE')
assert.equal(process.argv.length, resume ? 4 : 3)
const rounds = smoke ? 1 : 3
const seconds = smoke ? 0 : 30
const matrix = []
for (const client of Object.keys(clients))
  for (const rendering of ['spa', 'ssr'])
    for (const hints of ['entry', 'page', 'static'])
      for (const network of Object.keys(profiles))
        matrix.push({ client, rendering, hints, network })

if (plan) {
  console.log({ playwright: require('playwright/package.json').version, chromium: chromium.executablePath(),
    profiles, rounds, seconds, windows: matrix.length * versions.length * rounds, pairs: ['cold', 'warm'] })
  process.exit(0)
}

async function visit(context, origin, f, { network, rendering, hints }, cache) {
  const page = await context.newPage()
  page.setDefaultTimeout(15_000)
  const errors = []
  page.on('pageerror', e => errors.push(e.message))
  page.on('requestfailed', req => errors.push(`${req.url()}: ${req.failure()?.errorText}`))
  page.on('response', r => { if (!r.ok()) errors.push(`${r.status()} ${r.url()}`) })
  page.on('console', msg => {
    if (msg.type() === 'error' || /hydrat|integrity|content security policy/i.test(msg.text())) errors.push(msg.text())
  })
  if (profiles[network]) {
    const cdp = await context.newCDPSession(page)
    await cdp.send('Network.enable')
    await cdp.send('Network.emulateNetworkConditions', profiles[network])
  }
  await page.addInitScript(() => {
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
  })
  const response = await page.goto(origin)
  assert(response.ok() && response.headers()['content-security-policy'])
  const html = await response.text()
  assert.equal(html.includes('data-server-rendered="true"'), rendering === 'ssr')
  assert.equal(html.includes('data-testid="home-title"'), rendering === 'ssr')
  // Inspect server markup only: Vite may add more modulepreloads while resolving the page.
  const tags = await page.evaluate(source => {
    const doc = new DOMParser().parseFromString(source, 'text/html')
    return [...doc.querySelectorAll('script[src],link[rel=modulepreload]')].map(tag => ({
      path: tag.getAttribute('src') ?? tag.getAttribute('href'),
      integrity: tag.integrity, kind: tag.rel || tag.type,
    }))
  }, html)
  assert.deepEqual(tags.map(t => t.path).sort(), [f.initial[0], ...f.hints[hints]].sort())
  for (const { path, integrity, kind } of tags) {
    assert.equal(integrity, f.integrity[path])
    assert.equal(kind, path === f.initial[0] ? 'module' : 'modulepreload')
  }
  await page.waitForFunction(() => performance.getEntriesByName('home-mounted').length &&
    performance.getEntriesByName('first-contentful-paint').length)
  await page.getByTestId('home-title').waitFor()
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
    const timeline = ['navigation', 'resource'].flatMap(type => performance.getEntriesByType(type)).map(r => ({
      path: new URL(r.name).pathname, type: r.initiatorType, start: r.startTime, end: r.responseEnd,
      transfer: r.transferSize, encoded: r.encodedBodySize, decoded: r.decodedBodySize,
    }))
    return { violations: window.violations, fcp: time('first-contentful-paint'), mounted: time('home-mounted'),
      click, navigation: time('contacts-dom') - click, timeline }
  })
  assert.deepEqual([...errors, ...data.violations], [])
  const assets = data.timeline.filter(r => r.path.startsWith('/build/'))
  for (const path of [...f.initial, ...f.later]) {
    const rows = assets.filter(r => r.path === path)
    assert(rows.length && rows.every(r => r.encoded > 0), `Missing ${path}`)
    assert.equal(rows.filter(r => r.transfer > 0).length, cache === 'cold' ? 1 : 0, `${cache} ${path}`)
    assert.equal(rows[0].start < data.click, f.initial.includes(path), `Unexpected phase: ${path}`)
  }
  assert(assets.every(r => f.initial.includes(r.path) || f.later.includes(r.path)))
  function totals(rows) {
    const network = rows.filter(r => r.transfer > 0)
    return { requests: rows.length, networkRequests: network.length,
      encodedBytes: network.reduce((sum, r) => sum + r.encoded, 0),
      transferBytes: network.reduce((sum, r) => sum + r.transfer, 0) }
  }
  return { cache, ...data, initial: totals(data.timeline.filter(r => r.start < data.click)),
    later: totals(data.timeline.filter(r => r.start >= data.click)) }
}

async function measure(config, file) {
  const { client, version, rendering, hints } = config
  const f = fixture(client)
  const dll = `${root}/bin/${version}/Release/net10.0/BrowserMatched.dll`
  const host = spawn('taskset', ['-c', '0-5', 'dotnet', dll, '--urls', 'http://127.0.0.1:0', '--Hints', hints,
    '--Extension', f.extension, '--Rendering', rendering], {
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
    if (!origin) throw new HostStartupError('Host failed to start')
    const warmup = await fetch(origin)
    assert(warmup.ok && (await warmup.text()).includes('/build/'), 'Host warmup failed')
    browser = await chromium.launch()
    const start = performance.now()
    let pairs = 0
    let lastPairMs = 0
    do {
      const context = await browser.newContext({ serviceWorkers: 'block' })
      try {
        const cold = await visit(context, origin, f, config, 'cold')
        const warm = await visit(context, origin, f, config, 'warm')
        lastPairMs = performance.now() - start
        appendFileSync(file, JSON.stringify({ ...config, fingerprint, chromium: browser.version(), pair: ++pairs,
          elapsedMs: lastPairMs, cold, warm }) + '\n')
      } finally {
        await context.close()
      }
    } while (!smoke && (pairs < 3 || lastPairMs < seconds * 1000))
    console.log({ ...config, pairs, elapsedMs: performance.now() - start })
  } finally {
    host.kill()
    await browser?.close()
    await exited
  }
}

const schedule = []
for (let round = 1; round <= rounds; round++) {
  for (const cell of matrix) {
    for (const version of round % 2 ? versions : versions.toReversed()) {
      schedule.push({ round, version, ...cell, manual: version === '1.13.8' && cell.hints === 'static' })
    }
  }
}

const hash = createHash('sha256').update(JSON.stringify({
  host: hostname(), node: process.version, playwright: require('playwright/package.json').version,
  chromium: chromium.executablePath(), schedule, seconds, profiles,
}))
const affinity = readFileSync('/proc/self/status', 'utf8').match(/^Cpus_allowed_list:\s*(.+)$/m)?.[1]
assert.equal(affinity, '6-7', 'Start the browser driver with taskset -c 6-7')
hash.update(readFileSync(import.meta.filename))
for (const client of Object.keys(clients)) {
  const f = fixture(client)
  hash.update(JSON.stringify(f.integrity))
  const scripts = globSync('ssr/**/*.js', { cwd: f.cwd }).sort()
  assert(scripts.includes('ssr/ssr.js'), `Missing SSR build: ${client}`)
  for (const file of [...scripts, 'package-lock.json', 'app.html', 'manual.html'])
    hash.update(file).update(readFileSync(`${f.cwd}/${file}`))
}
for (const version of versions) {
  for (const dll of ['BrowserMatched.dll', 'Inertia.Net.dll'])
    hash.update(readFileSync(`${root}/bin/${version}/Release/net10.0/${dll}`))
}
const fingerprint = hash.digest('hex')
mkdirSync(`${root}/results`, { recursive: true })
const file = `${root}/results/${smoke ? 'smoke' : 'matched'}-${Date.now()}.jsonl`
writeFileSync(file, '', { flag: 'wx' })
console.log(file)
const completed = resume ? await recover(process.argv[3], file, schedule, fingerprint, seconds) : 0
class HostStartupError extends Error {}
for (const config of schedule.slice(completed)) {
  try {
    for (let attempt = 1; ; attempt++) {
      try {
        await measure(config, file)
        break
      } catch (error) {
        if (!(error instanceof HostStartupError) || attempt >= 3) throw error
        console.error('Retrying before the first visit', { ...config, attempt })
      }
    }
  } catch (error) {
    console.error(config)
    throw error
  }
}
