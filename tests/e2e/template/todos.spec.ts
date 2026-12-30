import { expect, test } from '@playwright/test'
import { productionURL } from './playwright.config'

test('the first visit preloads the todo page and its shared layout', async ({ page }) => {
  const response = await page.request.get(productionURL + '/todos')
  expect(response.ok()).toBe(true)
  const policy = response.headers()['content-security-policy-report-only']
  const nonce = /'nonce-([^']+)'/.exec(policy)?.[1]
  expect(nonce).toBeTruthy()
  // Inspect the first response before hydration or prefetching can add any links.
  const preloads = await page.evaluate(html => {
    const doc = new DOMParser().parseFromString(html, 'text/html')
    return Array.from(doc.querySelectorAll<HTMLLinkElement>('link[rel="modulepreload"]'), link => ({
      href: link.getAttribute('href'),
      nonce: link.nonce,
    }))
  }, await response.text())
  expect(preloads).toContainEqual({ href: expect.stringMatching(/\/Index-[^/]+\.js$/), nonce })
  expect(preloads).toContainEqual({ href: expect.stringMatching(/\/Layout-[^/]+\.js$/), nonce })
})

test('the deferred stats reload skips the todo list loader', async ({ page }) => {
  const statsResponse = page.waitForResponse((response) => response.request().headers()['x-inertia-partial-data'] === 'stats')
  const initial = await page.goto('/todos')
  const stats = await statsResponse
  await expect(page.getByText('0 of 2 done')).toBeVisible()
  await expect(page.getByRole('checkbox')).toHaveCount(2)
  const partial = await stats.json()
  expect(partial.props.todos).toBeUndefined()

  const list = await page.request.get('/todos', {
    headers: {
      'X-Inertia': 'true',
      'X-Inertia-Version': partial.version ?? '',
      'X-Inertia-Partial-Component': 'Todos/Index',
      'X-Inertia-Partial-Data': 'todos',
    },
  })
  const { props } = await list.json()
  expect(props.todos).toHaveLength(2)
  expect(props.stats).toBeUndefined()

  // Only executed loaders have a duration, even when it rounds to zero. An eager list would have none.
  for (const [response, loaded] of [[initial!, true], [stats, false], [list, true]] as const) {
    const id = response.headers()['x-inertia-devtools-id']
    const entry = await page.request.get(`/_inertia/devtools/entries/${id}`)
    expect(entry.ok()).toBe(true)
    const metadata = (await entry.json()).props
    expect(typeof metadata.todos?.durationMs === 'number').toBe(loaded)
  }
})
