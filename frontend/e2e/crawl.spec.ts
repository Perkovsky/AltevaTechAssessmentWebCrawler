import { expect, test } from '@playwright/test'

// The fixture site of the backend integration tests, served by compose.e2e.yaml. Its home page has 6 outgoing
// links (5 internal): about.html, /blog/, docs/manual.pdf, missing.html (404), api/data and one external link.
const SITE_URL = process.env.E2E_SITE_URL ?? 'http://fixture-site.test:8080/'

test('start a crawl, follow it to completion, read the tree and find the job in history', async ({
  page,
}) => {
  await page.goto('/')
  await page.getByLabel('Website URL').fill(SITE_URL)
  await page.getByLabel('Max depth').fill('1')
  await page.getByRole('button', { name: 'Start crawl' }).click()

  // Job Details: polls until the job is terminal, then shows the tree.
  await expect(page).toHaveURL(/\/jobs\/[0-9a-f-]{36}$/)
  const jobUrl = page.url()
  await expect(page.locator('dd[aria-live="polite"]')).toContainText('Completed', {
    timeout: 60_000,
  })

  const tree = page.getByRole('list', { name: 'Crawled pages' })
  await expect(tree).toContainText('Fixture Home')
  await expect(tree).toContainText('About')
  await expect(tree).toContainText('missing.html')
  await expect(tree).toContainText('404')

  // History: newest first, so the job just created is on top.
  await page.getByRole('navigation').getByRole('link', { name: 'History', exact: true }).click()
  await expect(page).toHaveURL(/\/history$/)
  const newest = page
    .getByRole('table', { name: /crawl jobs/i })
    .getByRole('row')
    .nth(1)
  await expect(newest).toContainText(new URL(SITE_URL).host)
  await expect(newest).toContainText('Completed')
  await newest.getByRole('link').first().click()
  await expect(page).toHaveURL(jobUrl)
})

test('rejects an invalid URL without leaving the form', async ({ page }) => {
  await page.goto('/')
  await page.getByLabel('Website URL').fill('ftp://example.com/')
  await page.getByRole('button', { name: 'Start crawl' }).click()

  const url = page.getByLabel('Website URL')
  await expect(url).toHaveAttribute('aria-invalid', 'true')
  await expect(url).toHaveAccessibleDescription(/Enter a valid http\(s\) URL/)
  await expect(page).toHaveURL(/\/$/)
})
