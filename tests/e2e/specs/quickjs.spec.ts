import { expect, test, type Page } from '@playwright/test'

// The QuickJS sample (SAMPLE=react-quickjs, frontend built with npm run build): pages are server-rendered in the app's process.
test.skip(process.env.SAMPLE !== 'react-quickjs', 'runs against the QuickJS sample')

const consoleErrors = (page: Page) => {
  const errors: string[] = []
  page.on('console', (message) => message.type() === 'error' && errors.push(message.text()))
  page.on('pageerror', (error) => errors.push(error.message))
  return errors
}

test('the first visit is server-rendered by QuickJS', async ({ request }) => {
  const html = await (await request.get('/users')).text()
  expect(html).toContain('data-server-rendered="true"')
  expect(html).toContain('Ada Lovelace')
  expect(html).toContain('data-testid="app-name"')
  expect(html).toContain('data-user-id="9007199254740993" data-user-id-type="bigint"')
  expect(html).toContain('"$bigint":"9007199254740993"')
})

test('a server-rendered page hydrates and navigates without console errors', async ({ page }) => {
  const errors = consoleErrors(page)
  await page.goto('/users')
  await expect(page.getByTestId('users')).toContainText('Grace Hopper')
  await expect(page.locator('[data-user-id="9007199254740993"]')).toHaveAttribute('data-user-id-type', 'bigint')

  // Clicks change the count only once React has hydrated the server HTML.
  await page.getByTestId('like').click()
  await expect(page.getByTestId('like')).toHaveText('Likes: 1')

  await page.getByTestId('nav-home').click()
  await expect(page.getByTestId('home-title')).toBeVisible()
  await expect(page).toHaveURL(/\/$/)
  await page.goBack()
  await expect(page.getByTestId('users-title')).toBeVisible()

  expect(errors).toEqual([]) // a hydration mismatch is reported as a console error
})
