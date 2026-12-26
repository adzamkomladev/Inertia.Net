import { expect, test, type Page } from '@playwright/test'

test.beforeEach(async ({ request }) => {
  await request.post('/__e2e/reset')
})

const addPosts = (page: Page, count: number) => page.request.post(`/__e2e/live/posts?count=${count}`)

const reloadRows = async (page: Page) => {
  const response = page.waitForResponse((r) => r.request().headers()['x-inertia-partial-data'] === 'rows')
  await page.getByTestId('reload-rows').click()
  return await response
}

test('deferred props are requested once, by the inline script', async ({ page }) => {
  const requests: string[] = []
  page.on('request', (r) => {
    if (r.headers()['x-inertia-partial-data'] === 'stats') requests.push(r.resourceType())
  })
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  expect(requests).toEqual(['fetch'])

  await page.goto('/users')
  await expect(page.getByTestId('stats')).toContainText('3')
  expect(requests).toEqual(['fetch', 'fetch'])
})

test('a failed early request falls back to the normal one', async ({ page }) => {
  await page.route('**/__e2e/props', (route) =>
    route.request().resourceType() === 'fetch' ? route.fulfill({ status: 500, body: 'down' }) : route.continue())
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
})

test('an early response for a different page is discarded', async ({ page }) => {
  const requests: string[] = []
  await page.route('**/__e2e/props', async route => {
    const request = route.request()
    if (request.headers()['x-inertia-partial-data'] !== 'stats') return route.continue()
    requests.push(request.resourceType())
    if (request.resourceType() !== 'fetch') return route.continue()
    const response = await route.fetch()
    await route.fulfill({ response, json: { ...await response.json(), component: 'Other', props: { stats: null } } })
  })
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  expect(requests).toEqual(['fetch', 'xhr'])
})

test('reloads send nothing for an unchanged list and only the new rows of a changed one', async ({ page }) => {
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  const rows = page.getByTestId('held-row')
  await expect(rows).toHaveCount(15)
  await reloadRows(page) // the first visit was HTML: this reload is the first the helper can remember

  expect((await (await reloadRows(page)).json()).props).not.toHaveProperty('rows')
  await expect(rows).toHaveCount(15)

  await addPosts(page, 1)
  expect((await (await reloadRows(page)).json()).props.rows).toEqual({ from: [-1, 1, 0, 15], rows: [{ id: 16, title: 'Live post 16' }] })
  await expect(rows).toHaveCount(16)
  await expect(rows.first()).toHaveText('Live post 16')
  await expect(rows.last()).toHaveText('Live post 1')
})

test('overlapping reloads that arrive out of order still end with the right rows', async ({ page }) => {
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  await reloadRows(page)
  const rows = page.getByTestId('held-row')

  let release = () => {}
  const held = new Promise<void>((resolve) => (release = resolve))
  let answered = () => {}
  const firstAnswered = new Promise<void>((resolve) => (answered = resolve))
  await addPosts(page, 1)
  await page.route('**/__e2e/props', async (route) => {
    const response = await route.fetch() // the server answers with 16 rows now; the browser sees it last
    answered()
    await held
    await route.fulfill({ response })
  }, { times: 1 })
  await page.getByTestId('reload-rows').click()
  await firstAnswered

  await addPosts(page, 1)
  await reloadRows(page)
  await expect(rows).toHaveCount(17)
  const late = page.waitForResponse((r) => r.request().headers()['x-inertia-partial-data'] === 'rows')
  release()
  await late

  await addPosts(page, 1)
  await reloadRows(page)
  await expect(rows).toHaveText(Array.from({ length: 18 }, (_, i) => `Live post ${18 - i}`))
})

test('a tab from before a deploy keeps receiving reloads', async ({ page }) => {
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  await page.request.post('/__e2e/bump-version')
  await addPosts(page, 1)
  expect((await reloadRows(page)).status()).toBe(200)
  await expect(page.getByTestId('held-row')).toHaveCount(16)
})

test('a mismatched base recovers with one ordinary GET', async ({ page }) => {
  await page.goto('/__e2e/props')
  await expect(page.getByTestId('early-stats')).toHaveText('3')
  await reloadRows(page)
  await addPosts(page, 1)
  const sent: (string | undefined)[] = []
  await page.route('**/__e2e/props', async route => {
    sent.push(route.request().headers()['x-inertia-held-props'])
    if (sent.length > 1) return route.continue()
    const response = await route.fetch()
    await route.fulfill({ response, headers: { ...response.headers(), 'x-inertia-prop-tags': 'rows=aaaaaaaaaaaaaaaa:bbbbbbbbbbbbbbbb' } })
  })
  await page.getByTestId('reload-rows').click()
  await expect(page.getByTestId('held-row')).toHaveCount(16)
  expect(sent).toEqual([expect.stringMatching(/^rows=/), undefined])
})

test('QUERY retains the latest filter for deferred and partial visits', async ({ page }) => {
  test.skip(process.env.SAMPLE !== 'react', 'React search example')
  await page.goto('/users')
  for (const [name, match] of [['Ada', 'Ada Lovelace'], ['Grace', 'Grace Hopper']]) {
    await page.getByLabel('Filter users').fill(name)
    await page.getByRole('button', { name: 'Search', exact: true }).click()
    await expect(page.getByTestId('match')).toHaveText(match)
    await expect(page.getByTestId('matches-count')).toHaveText('1')
    const sent = page.waitForRequest(r => r.headers()['x-inertia-partial-data'] === 'matches')
    await page.getByRole('button', { name: 'Refresh results' }).click()
    expect((await sent).method()).toBe('QUERY')
    expect((await sent).postDataJSON()).toEqual({ name })
  }
  await page.reload()
  await expect(page).toHaveURL(/\/users$/)
})

test('deleting a user invalidates the prefetched Users list', async ({ page }) => {
  test.skip(process.env.SAMPLE !== 'react', 'React cache tags example')
  await page.goto('/')
  const link = page.getByTestId('nav-users')
  const prefetch = page.waitForResponse(r => r.url().endsWith('/users') && r.request().headers().purpose === 'prefetch')
  await link.hover()
  expect((await prefetch).status()).toBe(200)
  await link.click()
  await expect(page.getByTestId('user-row')).toHaveCount(3)
  await page.getByTestId('delete-user-1').click()
  await expect(page.getByTestId('flash')).toHaveText('User deleted')
  await page.getByTestId('nav-home').click()
  await expect(page).toHaveURL(/\/$/)
  await page.getByTestId('nav-users').click()
  await expect(page.getByTestId('user-row')).toHaveCount(2)
  await expect(page.getByTestId('delete-user-1')).toHaveCount(0)
})
