import { expect, test } from '@playwright/test'

// With the SSR bundle built (the sample starts the SSR server): INERTIA_SSR=1 SAMPLE=react|vue|svelte.
test.skip(process.env.INERTIA_SSR !== '1', 'SSR runs with INERTIA_SSR=1')

test('the first visit is server-rendered and hydrates', async ({ request, page }) => {
  const first = await request.get('/users')
  const html = await first.text()
  expect(html).toContain('data-server-rendered="true"')
  expect(html).toContain('data-testid="app-name"')

  const second = await page.goto('/users')
  const policy = second!.headers()['content-security-policy-report-only']
  const nonce = await page.locator('script[type="module"][src][nonce]').first().evaluate((script: HTMLScriptElement) => script.nonce)
  expect(nonce).toBeTruthy()
  expect(policy).toContain(`'nonce-${nonce}'`)
  expect(first.headers()['content-security-policy-report-only']).not.toContain(nonce)
  await expect(page.getByTestId('stats')).toBeVisible()
})
