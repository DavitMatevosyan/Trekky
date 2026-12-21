import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { fakeApi, jsonResponse, me, problemResponse, renderApp, requestsTo, validTokens } from '../test/renderApp.tsx'

const project = { id: '0190a000-0000-7000-8000-0000000000b1', key: 'TRK', name: 'Trekky', itemCount: 0, createdAt: '2026-10-26T10:00:00Z' }
const docsPath = `/api/v1/projects/${project.id}/docs`
const movesPath = `${docsPath}/moves`
const setupSha = '1111111111111111111111111111111111111111'

const tree = {
  projectId: project.id,
  repository: 'acme/handbook',
  branch: 'dev',
  docsPath: 'docs/',
  htmlUrl: 'https://github.com/acme/handbook/tree/dev/docs',
  lastCommit: null,
  checkedAt: '2026-11-24T10:00:00Z',
  stale: false,
  folderMissing: false,
  truncated: false,
  files: [
    { path: 'README.md', title: 'Handbook', size: 10, tooLarge: false },
    { path: 'guide/setup.md', title: 'Setting up', size: 20, tooLarge: false },
    { path: 'start/intro.md', title: 'Intro', size: 20, tooLarge: false },
  ],
}

const doc = {
  path: 'guide/setup.md',
  title: 'Setting up',
  content: '# Setting up\n',
  blobSha: setupSha,
  size: 13,
  tooLarge: false,
  lastCommit: null,
  htmlUrl: 'https://github.com/acme/handbook/blob/dev/docs/guide/setup.md',
  stale: false,
}

const move = {
  id: '0190a000-0000-7000-8000-0000000000e2',
  path: 'start/setup.md',
  previousPath: 'guide/setup.md',
  number: 9,
  htmlUrl: 'https://github.com/acme/handbook/pull/9',
  branch: 'docs/setup-a1b2c3',
  summary: 'Setup starts things off',
  submittedAt: '2026-12-18T10:00:00Z',
  status: 'open',
  checksReadable: true,
  statusCheckedAt: '2026-12-18T10:00:00Z',
}

function renderDocs(path: string, handlers: Parameters<typeof fakeApi>[0] = {}, role = 'member') {
  const fetchFn = fakeApi({
    'GET /api/v1/me': () => jsonResponse({ ...me, role }),
    'GET /api/v1/projects/by-key/TRK': () => jsonResponse(project),
    [`GET ${docsPath}`]: () => jsonResponse(tree),
    [`GET ${docsPath}/file`]: () => jsonResponse(doc),
    [`GET ${docsPath}/pull-requests`]: () => jsonResponse({ items: [] }),
    [`GET ${docsPath}/drafts`]: () => jsonResponse({ items: [] }),
    [`GET /api/v1/projects/${project.id}/doc-links`]: () => jsonResponse({ items: [], nextCursor: null }),
    [`POST ${movesPath}`]: () => jsonResponse(move, 201),
    ...handlers,
  })
  const view = renderApp({ path, tokens: validTokens, fetchFn })
  return { ...view, fetchFn }
}

async function openMoveForm() {
  await userEvent.click(await screen.findByRole('link', { name: 'Move' }))
  return screen.findByRole('form', { name: 'Move guide/setup.md' })
}

describe('Moving docs (TREK-131)', () => {
  beforeAll(async () => {
    await import('./DocsPage.tsx')
  }, 30_000)

  it('moves a doc to another folder as a pull request with the version it was opened at', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md')

    const form = await openMoveForm()
    const path = within(form).getByRole('combobox', { name: 'New path' })
    expect(path).toHaveValue('guide/setup.md')
    // The doc's name in every other folder is offered.
    const offered = [...form.querySelectorAll('datalist option')].map((option) => option.getAttribute('value'))
    expect(offered).toEqual(['setup.md', 'start/setup.md'])
    await userEvent.clear(path)
    await userEvent.type(path, 'start/setup.md')
    await userEvent.type(within(form).getByRole('textbox', { name: 'Summary' }), 'Setup starts things off')
    await userEvent.click(within(form).getByRole('button', { name: 'Submit move as pull request' }))

    expect(await screen.findByText('Move submitted as pull request #9.')).toBeInTheDocument()
    const [request] = requestsTo(fetchFn, `POST ${movesPath}`)
    expect(await request?.clone().json()).toEqual({
      path: 'guide/setup.md',
      newPath: 'start/setup.md',
      baseBlobSha: setupSha,
      summary: 'Setup starts things off',
    })
    // Back on the doc once the move is submitted.
    await waitFor(() => expect(screen.queryByRole('form', { name: 'Move guide/setup.md' })).not.toBeInTheDocument())
  })

  it('checks the new path and the summary before asking the API', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md')
    const form = await openMoveForm()
    const path = within(form).getByRole('combobox', { name: 'New path' })
    const submit = within(form).getByRole('button', { name: 'Submit move as pull request' })

    await userEvent.click(submit)
    expect(within(form).getByText('This is where the doc is now. Pick another path.')).toBeInTheDocument()
    expect(within(form).getByText('Say why the doc moves.')).toBeInTheDocument()

    await userEvent.clear(path)
    await userEvent.type(path, '../setup.md')
    await userEvent.click(submit)
    expect(within(form).getByText(/Use a path like guide\/setup\.md/)).toBeInTheDocument()

    await userEvent.clear(path)
    await userEvent.type(path, 'README.md')
    await userEvent.click(submit)
    expect(within(form).getByText('Something is already at this path. Pick another.')).toBeInTheDocument()
    expect(path).toHaveAttribute('aria-invalid', 'true')

    expect(requestsTo(fetchFn, `POST ${movesPath}`)).toHaveLength(0)
  })

  it.each([
    [{ reason: 'docChanged', currentBlobSha: null }, 'This doc changed or moved on GitHub since you opened it. Open it again, then move it.'],
    [{ reason: 'targetExists' }, 'Something is already at this path. Pick another.'],
    [{ reason: 'moveOpen', pullRequest: move }, 'This move already waits in pull request #9.'],
    [{ reason: 'submitting' }, 'This doc is being moved already. Wait a moment, then reload it.'],
  ])('says why the API refused the move: %j', async (problem, message) => {
    renderDocs('/TRK/docs/guide/setup.md', { [`POST ${movesPath}`]: () => problemResponse(409, { title: 'Conflict', ...problem }) })
    const form = await openMoveForm()
    const path = within(form).getByRole('combobox', { name: 'New path' })
    await userEvent.clear(path)
    await userEvent.type(path, 'guide/install.md')
    await userEvent.type(within(form).getByRole('textbox', { name: 'Summary' }), 'Rename')
    await userEvent.click(within(form).getByRole('button', { name: 'Submit move as pull request' }))

    expect(await within(form).findByText(message)).toBeInTheDocument()
  })

  it('shows a merged move on the old path with a link to where the doc went', async () => {
    renderDocs('/TRK/docs/guide/setup.md', {
      [`GET ${docsPath}/file`]: () => problemResponse(404, { title: 'Doc not found' }),
      [`GET ${docsPath}/pull-requests`]: () => jsonResponse({ items: [{ ...move, status: 'merged' }] }),
    })

    const pullRequests = await screen.findByRole('region', { name: 'Pull requests' })
    expect(within(pullRequests).getByText(/Moves guide\/setup\.md → start\/setup\.md/)).toBeInTheDocument()
    expect(within(pullRequests).getByRole('link', { name: 'Open start/setup.md' })).toHaveAttribute('href', '/TRK/docs/start/setup.md')
  })

  it('offers moving to members but not to viewers', async () => {
    renderDocs('/TRK/docs/guide/setup.md', {}, 'viewer')

    expect(await screen.findByRole('link', { name: 'Open on GitHub' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Move' })).not.toBeInTheDocument()
  })
})
