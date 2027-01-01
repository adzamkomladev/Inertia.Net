// Run against the built documentation site with embedded SSR enabled.
import { strict as assert } from 'node:assert'
import { chromium, firefox, webkit } from '@playwright/test'

const baseURL = process.env.DOCS_URL ?? 'http://127.0.0.1:5186'

async function checkNavigation(nav) {
  const section = name => nav.locator(':scope > div').filter({ hasText: new RegExp('^' + name) })
  const security = section('Security')
  const pwa = section('PWA')
  assert.equal(await nav.getByRole('button').count(), 0)
  assert.ok(await security.getByRole('link', { name: 'Authentication', exact: true }).isVisible())
  assert.ok(await security.getByRole('link', { name: 'Content Security Policy' }).isVisible())
  assert.deepEqual(await pwa.getByRole('link').evaluateAll(links => links.map(link => link.pathname)), [
    '/docs/pwa', '/docs/pwa-offline', '/docs/pwa-push', '/docs/pwa-limits', '/docs/pwa-production',
  ])
  // Measure layout before transforms. WebKit can advance the drawer animation between rectangle reads.
  const left = await nav.locator('a').evaluateAll(links => links.map(link => link.offsetLeft))
  assert.equal(new Set(left).size, 1, 'All sidebar links should have the same indentation')
}

for (const engine of [chromium, firefox, webkit]) {
  const browser = await engine.launch()
  try {
    const page = await browser.newPage({ baseURL, viewport: { width: 1440, height: 900 } })
    const errors = []
    const sections = new Set()
    page.on('pageerror', error => errors.push(error.message))
    page.on('console', message => {
      if (message.type() === 'error') errors.push(message.text())
    })
    page.on('request', request => {
      if (request.url().includes('/assets/docs-') && request.resourceType() === 'script') sections.add(request.url())
    })
    const response = await page.goto('/docs/introduction#how-it-works')
    assert.ok(response.ok())
    assert.match(await response.text(), /id="how-it-works"/)
    await page.locator('#how-it-works').waitFor()
    await page.waitForLoadState('networkidle')
    assert.equal(sections.size, 1)
    await page.evaluate(() => { window.navigationMarker = true })
    const nav = page.getByRole('navigation', { name: 'Documentation', exact: true })
    await checkNavigation(nav)
    await nav.getByRole('link', { name: 'Progressive web apps' }).click()
    await page.locator('#monitor-daily-usage').waitFor()
    assert.equal(sections.size, 2)
    assert.ok([...sections].some(url => url.includes('/assets/docs-pwa-')))
    await page.locator('#return-a-snapshot-during-sync a').waitFor()
    await page.goBack()
    await page.locator('#how-it-works').waitFor()
    assert.equal(await page.evaluate(() => window.navigationMarker), true)
    await nav.getByRole('link', { name: 'Authentication', exact: true }).click()
    await page.locator('#cookie-sign-in').waitFor()
    await nav.locator('a[aria-current="page"][href="/docs/authentication"]').waitFor()
    await page.setViewportSize({ width: 390, height: 844 })
    await page.getByRole('button', { name: 'Open navigation' }).click()
    await nav.waitFor()
    await checkNavigation(nav)
    await nav.getByRole('link', { name: 'Shared limits and usage' }).click()
    await page.getByRole('dialog').waitFor({ state: 'hidden' })
    await page.locator('#verify-worker-configuration').waitFor()
    assert.equal(await page.evaluate(() => window.navigationMarker), true)
    assert.deepEqual(errors, [])
    console.log(engine.name(), 'rendered, hydrated and navigated on desktop and mobile')
  } finally { await browser.close() }
}
