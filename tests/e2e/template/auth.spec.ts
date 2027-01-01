import { expect, test } from '@playwright/test'
import { enforcingURL, productionURL } from './playwright.config'

test('signs in, sees the dashboard, signs out and is sent back to the login page', async ({ page }) => {
  await page.goto('/dashboard')
  await expect(page).toHaveURL(/\/login\?ReturnUrl=%2Fdashboard$/)

  // Precognition checks a field when it is left.
  await page.getByLabel('Email').fill('not-an-email')
  await page.getByLabel('Password').focus()
  await expect(page.getByRole('alert')).toContainText('Email')

  await expect(page.getByText('Use demo@example.com')).toBeVisible()
  await page.getByLabel('Email').fill('demo@example.com')
  await page.getByLabel('Password').fill('wrong')
  await page.getByRole('button', { name: 'Log in' }).click()
  await expect(page.getByRole('alert')).toHaveText('These credentials do not match our records.')

  await page.getByLabel('Password').fill('password')
  await page.getByRole('button', { name: 'Log in' }).click()
  await expect(page).toHaveURL(/\/dashboard$/)
  await expect(page.getByText('You are signed in as Demo User.')).toBeVisible()

  const other = await page.context().newPage()
  await other.goto('/dashboard')
  await expect(other.getByText('You are signed in as Demo User.')).toBeVisible()
  await page.getByRole('button', { name: 'Log out' }).click()
  await expect(page.getByRole('link', { name: 'Log in' })).toBeVisible()
  await other.reload()
  await expect(other).toHaveURL(/\/login\?ReturnUrl=%2Fdashboard$/)
  await other.close()
  await page.goBack()
  await expect(page).toHaveURL(/\/login\?ReturnUrl=%2Fdashboard$/)
  await expect(page.getByText('You are signed in as Demo User.')).toHaveCount(0)
  await page.goto('/dashboard')
  await expect(page).toHaveURL(/\/login\?ReturnUrl=%2Fdashboard$/)
})

test('returns to the page that asked for the sign-in, only on this site', async ({ page }) => {
  const signIn = async () => {
    await page.getByLabel('Email').fill('demo@example.com')
    await page.getByLabel('Password').fill('password')
    await page.getByRole('button', { name: 'Log in' }).click()
  }

  await page.goto('/login?ReturnUrl=%2Ftodos')
  await signIn()
  await expect(page).toHaveURL(/\/todos$/)
  await page.getByRole('button', { name: 'Log out' }).click()
  await expect(page.getByRole('link', { name: 'Log in' })).toBeVisible()

  await page.goto('/login?ReturnUrl=%2F%2Fevil.example')
  await signIn()
  await expect(page).toHaveURL(/\/dashboard$/)
})

test('all pages sharing identity forbid storage and errors work without shared props', async ({ page }) => {
  for (const path of ['/', '/todos', '/login']) {
    const response = await page.goto(productionURL + path)
    expect(response?.headers()['cache-control']).toContain('no-store')
  }
  const error = await page.goto(productionURL + '/unknown-page')
  expect(error?.status()).toBe(404)
  await expect(page.getByRole('heading', { name: /Page not found/ })).toBeVisible()
})

test('Production can report CSP with fresh nonces and disallow writes to the shared demo', async ({ page }) => {
  const visit = async () => {
    const response = await page.goto(productionURL + '/todos')
    const headers = response!.headers()
    const policy = headers['content-security-policy-report-only']
    expect(headers['cache-control']).toContain('no-store')
    expect(headers['reporting-endpoints']).toBe('csp="https://collector.example.test/reports"')
    expect(policy).toContain('report-to csp')
    const nonce = /'nonce-([^']+)'/.exec(policy)?.[1]
    expect(nonce).toBeTruthy()
    const scripts = await page.locator('script[src]').evaluateAll(nodes => nodes.map(node => (node as HTMLScriptElement).nonce))
    expect(scripts).toContain(nonce)
    return nonce
  }
  const first = await visit()
  expect(await visit()).not.toBe(first)
  await expect(page.getByText('Read-only demo')).toBeVisible()
  await expect(page.getByRole('checkbox').first()).toBeDisabled()

  const token = (await page.context().cookies(productionURL)).find(c => c.name === 'XSRF-TOKEN')!
  const headers = { 'X-XSRF-TOKEN': decodeURIComponent(token.value) }
  const todos = productionURL + '/todos'
  expect((await page.request.post(todos, { headers, data: { title: 'Read-only' } })).status()).toBe(403)
  expect((await page.request.patch(todos + '/1/toggle', { headers })).status()).toBe(403)
  expect((await page.request.delete(todos + '/1', { headers })).status()).toBe(403)
})

test('enforced CSP permits deferred visits and protects error documents with fresh nonces', async ({ page }) => {
  const violations: string[] = []
  await page.exposeFunction('collectViolation', (directive: string) => violations.push(directive))
  await page.addInitScript(() => document.addEventListener('securitypolicyviolation', event =>
    (window as any).collectViolation(event.effectiveDirective)))
  const partial = page.waitForResponse(response => response.request().headers()['x-inertia-partial-data'] === 'stats')
  const visit = async (path: string) => {
    const headers = (await page.goto(enforcingURL + path))!.headers()
    expect(headers['cache-control']).toContain('no-store')
    expect(headers['content-security-policy-report-only']).toBeUndefined()
    const policy = headers['content-security-policy']
    expect(policy).toContain("form-action 'self'")
    const nonce = /'nonce-([^']+)'/.exec(policy)?.[1]
    expect(nonce).toBeTruthy()
    const scripts = await page.locator('script[src]').evaluateAll(nodes => nodes.map(node => (node as HTMLScriptElement).nonce))
    expect(new Set(scripts)).toEqual(new Set([nonce]))
    return nonce
  }
  const first = await visit('/todos')
  await expect(page.getByText('0 of 2 done')).toBeVisible()
  expect((await partial).headers()['content-security-policy']).toBeUndefined()
  await page.getByRole('link', { name: 'Log in' }).click()
  await expect(page.getByLabel('Email')).toBeVisible()
  expect(await visit('/not-found')).not.toBe(first)
  await expect(page.getByRole('heading', { name: /Page not found/ })).toBeVisible()
  expect(violations).toEqual([])
})

test('Production rejects the demo account and keeps the dashboard protected', async ({ page, context }) => {
  await page.goto(`${productionURL}/login?ReturnUrl=%2Fdashboard`)
  await expect(page.getByRole('button', { name: 'Log in' })).toBeVisible()
  await expect(page.getByText('Use demo@example.com')).toHaveCount(0)

  await page.getByLabel('Email').fill('demo@example.com')
  await page.getByLabel('Password').fill('password')
  await page.getByRole('button', { name: 'Log in' }).click()
  await expect(page.getByRole('alert')).toHaveText('These credentials do not match our records.')
  expect((await context.cookies(productionURL)).map((c) => c.name)).not.toContain('.AspNetCore.Cookies')

  await page.goto(`${productionURL}/dashboard`)
  await expect(page).toHaveURL(/\/login\?ReturnUrl=%2Fdashboard$/)
})
