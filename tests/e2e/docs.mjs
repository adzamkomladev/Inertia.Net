// Run against the built documentation site with embedded SSR enabled.
import { strict as assert } from 'node:assert'
import { chromium, firefox, webkit } from '@playwright/test'

const baseURL = process.env.DOCS_URL ?? 'http://127.0.0.1:5186'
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
    await page.locator('a[href="/docs/pwa"]:visible').first().click()
    await page.locator('#monitor-daily-usage').waitFor()
    assert.equal(sections.size, 2)
    await page.goBack()
    await page.locator('#how-it-works').waitFor()
    assert.equal(await page.evaluate(() => window.navigationMarker), true)
    assert.deepEqual(errors, [])
    console.log(engine.name(), 'rendered, hydrated and navigated across two sections')
  } finally { await browser.close() }
}
