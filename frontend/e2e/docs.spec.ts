import type { Server } from 'node:http'
import { expect, test, type Page } from '@playwright/test'
import { REPOSITORY, startFakeGitHub, writes } from './support/fakeGitHub.ts'

// The fake GitHub only exists for the stack Playwright starts (playwright.config.ts), not for a deployed one.
test.skip(!!process.env.E2E_BASE_URL, 'Needs the fake GitHub that the locally started API is configured with.')

// One worker for this file: its tests share the fake GitHub, which listens on one fixed port.
test.describe.configure({ mode: 'serial' })

let fakeGitHub: Server

test.beforeAll(async ({ baseURL }) => {
  fakeGitHub = await startFakeGitHub(baseURL ?? 'http://localhost:5173')
})

test.afterAll(async () => {
  // The API keeps its connections to GitHub open; close them, or close() waits for them to time out.
  fakeGitHub.closeAllConnections()
  await new Promise((resolve) => fakeGitHub.close(resolve))
})

/**
 * Signs up a new owner, connects GitHub through the fake's install page (TREK-74), creates project DOC and links it to
 * the fake's repository, ending on the project's settings. Returns the owner's email.
 */
async function linkedDocsProject(page: Page): Promise<string> {
  const email = `e2e-${Date.now()}-${Math.random().toString(36).slice(2, 8)}@example.com`
  await page.goto('/sign-up')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill('correct-horse-battery')
  await page.getByLabel('Organization').fill('E2E Docs')
  await page.getByRole('button', { name: 'Create account' }).click()
  await expect(page.getByText('No projects yet. Create one to start tracking work.')).toBeVisible()

  // Install the app on GitHub (the fake sends the browser straight back) and connect it.
  await page.getByRole('link', { name: 'Settings' }).click()
  await page.getByRole('button', { name: 'Connect GitHub' }).click()
  await expect(page.getByText('Connected acme.')).toBeVisible()

  await page.goto('/')
  await page.getByRole('button', { name: 'New project' }).click()
  await page.getByLabel('Name').fill('Handbook')
  await page.getByLabel('Key').fill('DOC')
  await page.getByRole('button', { name: 'Create project' }).click()
  await page.getByRole('link', { name: /Handbook/ }).click()

  await page.getByRole('navigation', { name: 'Project views' }).getByRole('link', { name: 'Settings' }).click()
  await page.getByRole('combobox', { name: 'Repository' }).selectOption(REPOSITORY)
  await page.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText(/Saved\. Trekky checked the repository/)).toBeVisible()
  return email
}

test('an owner connects GitHub, links a project and reads, follows and searches its docs', async ({ page }) => {
  await linkedDocsProject(page)

  // TREK-75: the docs tab opens the README, rendered as on GitHub.
  await page.getByRole('navigation', { name: 'Project views' }).getByRole('link', { name: 'Docs' }).click()
  const article = page.getByRole('article')
  await expect(article.getByRole('heading', { level: 1, name: 'Handbook' })).toBeVisible()
  await expect(article.getByRole('cell', { name: '5080' })).toBeVisible()
  await expect(article.getByRole('checkbox')).toBeChecked()
  await expect(article.getByText(/Last changed by Ada Lovelace/)).toBeVisible()
  await expect(article.getByRole('figure', { name: 'Diagram' }).locator('svg')).toBeVisible()
  const image = article.getByRole('img', { name: 'Flow chart' })
  await expect(image).toBeVisible()
  // Loaded and decoded, not just placed: a 1×1 PNG.
  await expect(image).toHaveJSProperty('naturalWidth', 1)

  // A relative link opens the other doc inside Trekky, at its heading.
  await article.getByRole('link', { name: 'setting up' }).click()
  await expect(page).toHaveURL(/\/DOC\/docs\/guide\/setup\.md#install$/)
  await expect(article.getByRole('heading', { level: 1, name: 'Setting up' })).toBeVisible()
  await expect(page.getByRole('navigation', { name: 'Docs' }).getByRole('link', { name: 'Setting up' })).toHaveAttribute('aria-current', 'page')

  // Full-text search, by word prefix, with the match marked.
  await page.getByRole('searchbox', { name: 'Search docs' }).fill('dock comp')
  const results = page.getByRole('region', { name: 'Search docs' })
  await expect(results.getByText('1 doc found')).toBeVisible()
  await expect(results.locator('mark').first()).toHaveText('Docker')
  await results.getByRole('link', { name: 'Setting up' }).click()
  await expect(page).toHaveURL(/\/DOC\/docs\/guide\/setup\.md$/)

  // Still there after a reload, straight from the URL.
  await page.reload()
  await expect(article.getByRole('heading', { level: 1, name: 'Setting up' })).toBeVisible()
})

test('an owner edits a doc with a live preview and submits it as a pull request', async ({ page }) => {
  const email = await linkedDocsProject(page)
  await page.goto('/DOC/docs/guide/setup.md')
  await page.getByRole('link', { name: 'Edit' }).click()

  // TREK-76: the editor starts from the doc, previews with the viewer's renderer and saves a draft by itself.
  const text = page.getByRole('textbox', { name: 'Markdown' })
  await expect(text).toHaveValue(/Run Docker Compose/)
  await text.press('Control+End')
  await text.pressSequentially('\n## Stop\n\nRun docker compose down.\n')
  await expect(page.getByRole('region', { name: 'Preview' }).getByRole('heading', { name: 'Stop' })).toBeVisible()
  await expect(page.getByText('Draft saved')).toBeVisible({ timeout: 10_000 })

  await page.getByRole('textbox', { name: 'Edit summary' }).fill('Explain how to stop the stack\n\nAsked in standup.')
  await page.getByRole('button', { name: 'Submit as pull request' }).click()
  await expect(page.getByText(/Pull request #\d+ opened\./)).toBeVisible()

  // On GitHub: a docs/ branch with only this file, committed with the owner as co-author, and a pull request into dev.
  const pull = writes.pulls.at(-1)
  expect(pull?.base).toBe('dev')
  expect(pull?.title).toBe('Explain how to stop the stack')
  expect(pull?.head).toMatch(/^docs\/setup-[0-9a-f]{6}$/)
  expect(pull?.body).toContain('/DOC/docs/guide/setup.md')
  const changed = writes.branches.get(pull?.head ?? '')
  expect([...(changed?.keys() ?? [])]).toEqual(['docs/guide/setup.md'])
  const commit = changed?.get('docs/guide/setup.md')
  expect(commit?.content.toString()).toContain('Run docker compose down.')
  expect(commit?.message).toContain(`<${email}>`)

  // Back on the doc, which lists its pull request and where it stands.
  const pullRequests = page.getByRole('region', { name: 'Pull requests' })
  await expect(pullRequests.getByRole('link', { name: /Explain how to stop the stack/ })).toBeVisible()
  // Just opened; its checks show once the state is read back from GitHub, a minute on (the .NET tests cover that).
  await expect(pullRequests.getByText('Open', { exact: true })).toBeVisible()
})

test('an owner moves a doc to another folder as a pull request', async ({ page }) => {
  await linkedDocsProject(page)
  await page.goto('/DOC/docs/guide/setup.md')
  await page.getByRole('link', { name: 'Move' }).click()

  // TREK-131: a new path inside the docs folder and a summary; the doc moves in a pull request.
  const form = page.getByRole('form', { name: 'Move guide/setup.md' })
  await form.getByRole('combobox', { name: 'New path' }).fill('start/setup.md')
  await form.getByRole('textbox', { name: 'Summary' }).fill('Setup starts things off')
  await form.getByRole('button', { name: 'Submit move as pull request' }).click()
  await expect(page.getByText(/Move submitted as pull request #\d+\./)).toBeVisible()

  // On GitHub: one commit on a docs/ branch that adds the same text at the new path and deletes the old one.
  const pull = writes.pulls.at(-1)
  expect(pull?.title).toBe('Setup starts things off')
  expect(pull?.head).toMatch(/^docs\/setup-[0-9a-f]{6}$/)
  expect(pull?.body).toContain('/DOC/docs/start/setup.md')
  const changed = writes.branches.get(pull?.head ?? '')
  expect([...(changed?.keys() ?? [])].sort()).toEqual(['docs/guide/setup.md', 'docs/start/setup.md'])
  expect(changed?.get('docs/guide/setup.md')?.deleted).toBe(true)
  expect(changed?.get('docs/start/setup.md')?.content.toString()).toContain('Run Docker Compose')

  // The doc lists the move until it is merged; the links follow it then (the .NET tests cover the merge).
  const pullRequests = page.getByRole('region', { name: 'Pull requests' })
  await expect(pullRequests.getByText('Moves guide/setup.md → start/setup.md')).toBeVisible()
})

test('an owner links a doc to a work item, finds the item on the doc and removes the link', async ({ page }) => {
  await linkedDocsProject(page)
  await page.goto('/DOC')
  await page.getByRole('button', { name: 'New item' }).click()
  await page.getByLabel('Type').selectOption('task')
  await page.getByLabel('Title').fill('Write the setup guide')
  await page.getByRole('button', { name: 'Create item' }).click()
  await page.getByRole('cell', { name: 'Write the setup guide' }).click()
  await expect(page).toHaveURL(/\/DOC\/items\/DOC-1$/)

  // TREK-78: the picker offers the project's docs; choosing one links it.
  const docs = page.getByRole('region', { name: 'Docs' })
  await expect(docs.getByText('No docs linked.')).toBeVisible()
  await docs.getByRole('button', { name: 'Link a doc' }).click()
  await docs.getByRole('combobox', { name: 'Doc to link' }).fill('setting')
  await docs.getByRole('option', { name: /Setting up/ }).click()
  const linked = docs.getByRole('list', { name: 'Docs' })
  await expect(linked.getByRole('link', { name: /Setting up/ })).toBeVisible()
  await expect(page.getByRole('region', { name: 'History' }).getByText('linked the doc guide/setup.md')).toBeVisible({ timeout: 10_000 })

  // The doc lists the item, and leads back to it.
  await linked.getByRole('link', { name: /Setting up/ }).click()
  await expect(page).toHaveURL(/\/DOC\/docs\/guide\/setup\.md$/)
  const items = page.getByRole('list', { name: 'Linked work items' })
  await expect(items.getByRole('link')).toContainText('DOC-1')
  await expect(items.getByRole('link')).toContainText('To Do')
  await items.getByRole('link').click()
  await expect(page).toHaveURL(/\/DOC\/items\/DOC-1$/)

  await page.getByRole('button', { name: 'Remove the link to Setting up' }).click()
  await expect(docs.getByText('No docs linked.')).toBeVisible()
  await expect(page.getByRole('region', { name: 'History' }).getByText('removed the link to the doc guide/setup.md')).toBeVisible({ timeout: 10_000 })
})
