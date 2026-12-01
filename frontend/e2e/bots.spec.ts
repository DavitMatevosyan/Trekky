import { expect, test } from '@playwright/test'

test('an owner adds a bot, copies its secret, and the bot gets a token and creates an item that shows it as the actor', async ({ page, request }) => {
  test.slow()
  const name = `e2e-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`
  const botName = `Helper ${name.slice(-6)}`

  // Arrange: an Owner with a project.
  await page.goto('/sign-up')
  await page.getByLabel('Email').fill(`${name}@example.com`)
  await page.getByLabel('Password').fill('correct-horse-battery')
  await page.getByLabel('Organization').fill(`E2E Bots ${name}`)
  await page.getByRole('button', { name: 'Create account' }).click()
  await page.getByRole('button', { name: 'New project' }).click()
  await page.getByLabel('Name').fill('Trekky')
  await page.getByRole('button', { name: 'Create project' }).click()
  await expect(page.getByRole('list', { name: 'Projects' }).getByRole('link', { name: 'Trekky' })).toBeVisible()

  // Add the bot: Member by default; its credentials are shown once.
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Members' }).click()
  const form = page.getByRole('form', { name: 'Add a bot' })
  await form.getByLabel('Name').fill(botName)
  await expect(form.getByLabel('Role')).toHaveValue('member')
  await form.getByRole('button', { name: 'Add bot' }).click()
  const notice = page.getByRole('region', { name: `Credentials for ${botName}` })
  const clientId = await notice.getByRole('textbox', { name: 'Client ID' }).inputValue()
  // Copy the secret as a person would, and check the clipboard holds what the page shows.
  await page.context().grantPermissions(['clipboard-read', 'clipboard-write'])
  await notice.getByRole('button', { name: 'Copy Client secret' }).click()
  await expect(notice.getByRole('button', { name: 'Copied Client secret' })).toBeVisible()
  // A string expression: the e2e files are type-checked without the DOM library.
  const clientSecret = String(await page.evaluate('navigator.clipboard.readText()'))
  await expect(notice.getByRole('textbox', { name: 'Client secret' })).toHaveValue(clientSecret)
  expect(clientId).toMatch(/^bot-[0-9a-f]{32}$/)
  expect(clientSecret).toMatch(/^[A-Za-z0-9_-]{43}$/)
  await expect(notice.getByRole('textbox', { name: 'Token URL' })).toHaveValue(/\/connect\/token$/)

  const botRow = page.getByRole('list', { name: 'Members of your organization' }).getByRole('listitem').filter({ hasText: botName })
  await expect(botRow).toContainText('Bot')
  await expect(botRow).toContainText(`Client ID ${clientId}`)
  await expect(page.getByRole('combobox', { name: `Role of ${botName}` })).toHaveValue('member')

  // Once dismissed, the secret is gone from the page.
  await notice.getByRole('button', { name: 'I’ve stored the secret' }).click()
  await expect(page.getByRole('textbox', { name: 'Client secret' })).toHaveCount(0)

  // The bot gets a token with client credentials and works through the API like a Member.
  const token = await request.post('/connect/token', { form: { grant_type: 'client_credentials', client_id: clientId, client_secret: clientSecret } })
  expect(token.ok()).toBe(true)
  const auth = { Authorization: `Bearer ${(await token.json()).access_token}` }
  const projects = await request.get('/api/v1/projects', { headers: auth })
  const projectId = (await projects.json()).items[0].id
  const created = await request.post(`/api/v1/projects/${projectId}/work-items`, { headers: auth, data: { type: 'task', title: 'Made by the bot' } })
  expect(created.status()).toBe(201)
  const forbidden = await request.post('/api/v1/bots', { headers: auth, data: { displayName: 'Not allowed' } })
  expect(forbidden.status()).toBe(403)

  // The Owner sees the bot as the item's creator in its history.
  await page.goto('/')
  await page.getByRole('list', { name: 'Projects' }).getByRole('link', { name: 'Trekky' }).click()
  await page.getByRole('cell', { name: 'Made by the bot' }).click()
  await expect(page.getByRole('list', { name: 'History' }).getByRole('listitem').first()).toContainText(`${botName} created this Task`)

  // Revoking the secret ends its tokens.
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Members' }).click()
  await page.getByRole('button', { name: `Revoke the secret of ${botName}` }).click()
  await page.getByRole('group', { name: new RegExp(`^Revoke the secret of ${botName}\\?`) }).getByRole('button', { name: 'Revoke secret' }).click()
  await expect(page.getByRole('status')).toHaveText(`The secret of ${botName} was revoked.`)
  await expect(botRow).toContainText('Secret revoked')
  expect((await request.get('/api/v1/me', { headers: auth })).status()).toBe(401)
})
