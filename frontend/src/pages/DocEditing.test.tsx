import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { fakeApi, jsonResponse, me, problemResponse, renderApp, requestsTo, validTokens } from '../test/renderApp.tsx'

const project = { id: '0190a000-0000-7000-8000-0000000000b1', key: 'TRK', name: 'Trekky', itemCount: 0, createdAt: '2026-10-26T10:00:00Z' }
const docsPath = `/api/v1/projects/${project.id}/docs`
const draftsPath = `${docsPath}/drafts`
const draftId = '0190a000-0000-7000-8000-0000000000d1'
const setupSha = '1111111111111111111111111111111111111111'
const theirsSha = '2222222222222222222222222222222222222222'
const setup = '# Setting up\n\nRun it.\n'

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
  files: [{ path: 'guide/setup.md', title: 'Setting up', size: 20, tooLarge: false }],
}

const doc = {
  path: 'guide/setup.md',
  title: 'Setting up',
  content: setup,
  blobSha: setupSha,
  size: setup.length,
  tooLarge: false,
  lastCommit: null,
  htmlUrl: 'https://github.com/acme/handbook/blob/dev/docs/guide/setup.md',
  stale: false,
}

const pullRequest = {
  id: '0190a000-0000-7000-8000-0000000000e1',
  path: 'guide/setup.md',
  number: 7,
  htmlUrl: 'https://github.com/acme/handbook/pull/7',
  branch: 'docs/setup-a1b2c3',
  summary: 'Explain the setup\n\nMore.',
  submittedAt: '2026-11-27T10:00:00Z',
  status: 'open',
  checksReadable: true,
  statusCheckedAt: '2026-11-27T10:00:00Z',
}

function draftBody(content: string, baseBlobSha: string | null, path = 'guide/setup.md') {
  return { id: draftId, path, baseBlobSha, content, createdAt: '2026-11-27T10:00:00Z', updatedAt: '2026-11-27T10:00:00Z' }
}

function withEtag(body: unknown, etag: string, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ETag: etag } })
}

function renderDocs(path: string, handlers: Parameters<typeof fakeApi>[0] = {}, role = 'member') {
  const fetchFn = fakeApi({
    'GET /api/v1/me': () => jsonResponse({ ...me, role }),
    'GET /api/v1/projects/by-key/TRK': () => jsonResponse(project),
    [`GET ${docsPath}`]: () => jsonResponse(tree),
    [`GET ${docsPath}/file`]: () => jsonResponse(doc),
    [`GET ${docsPath}/pull-requests`]: () => jsonResponse({ items: [] }),
    [`GET ${draftsPath}`]: () => jsonResponse({ items: [] }),
    [`POST ${draftsPath}`]: async (request) => {
      const body = (await request.clone().json()) as { path: string; content: string; baseBlobSha: string | null }
      return withEtag(draftBody(body.content, body.baseBlobSha, body.path), '"1"', 201)
    },
    [`PUT ${draftsPath}/${draftId}`]: async (request) => {
      const body = (await request.clone().json()) as { content: string; baseBlobSha: string | null }
      return withEtag(draftBody(body.content, body.baseBlobSha), '"2"')
    },
    [`POST ${draftsPath}/${draftId}/submit`]: () => jsonResponse({ pullRequest, draftKept: false }, 201),
    [`DELETE ${draftsPath}/${draftId}`]: () => new Response(null, { status: 204 }),
    ...handlers,
  })
  const view = renderApp({ path, tokens: validTokens, fetchFn })
  return { ...view, fetchFn }
}

async function bodyOf(request: Request | undefined): Promise<unknown> {
  return request ? request.clone().json() : undefined
}

describe('Editing docs', () => {
  beforeAll(async () => {
    await import('./DocsPage.tsx')
  }, 30_000)

  it('edits a doc and submits it as a pull request, saving the draft first', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md')

    await userEvent.click(await screen.findByRole('link', { name: 'Edit' }))
    const text = await screen.findByRole('textbox', { name: 'Markdown' })
    expect(text).toHaveValue(setup)
    await userEvent.type(text, 'Then run the API.')
    expect(within(screen.getByRole('region', { name: 'Preview' })).getByText(/Then run the API\./)).toBeInTheDocument()
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Explain the setup')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    expect(await screen.findByText('Pull request #7 opened.')).toBeInTheDocument()
    expect(await bodyOf(requestsTo(fetchFn, `POST ${draftsPath}`)[0])).toEqual({
      path: 'guide/setup.md',
      content: `${setup}Then run the API.`,
      baseBlobSha: setupSha,
    })
    expect(await bodyOf(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)[0])).toEqual({ summary: 'Explain the setup' })
    // Back on the doc.
    expect(await screen.findByRole('article')).toBeInTheDocument()

    // The message goes once the next edit starts.
    await userEvent.click(screen.getByRole('link', { name: 'New doc' }))
    expect(await screen.findByRole('textbox', { name: 'Path' })).toBeInTheDocument()
    expect(screen.queryByText('Pull request #7 opened.')).toBeNull()
  })

  it('saves the draft by itself after a pause in typing', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit')

    await userEvent.type(await screen.findByRole('textbox', { name: 'Markdown' }), 'More.')

    await waitFor(() => expect(requestsTo(fetchFn, `POST ${draftsPath}`)).toHaveLength(1), { timeout: 5_000 })
    expect(await screen.findByText('Draft saved')).toBeInTheDocument()
  })

  it('picks up an existing draft and saves it with its ETag', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`GET ${draftsPath}`]: () => jsonResponse({ items: [{ id: draftId, path: 'guide/setup.md', isNew: false, updatedAt: '2026-11-27T10:00:00Z' }] }),
      [`GET ${draftsPath}/${draftId}`]: () => withEtag(draftBody('# Setting up\n\nMy unsaved idea.\n', setupSha), '"5"'),
    })

    const text = await screen.findByRole('textbox', { name: 'Markdown' })
    expect(text).toHaveValue('# Setting up\n\nMy unsaved idea.\n')
    await userEvent.type(text, '!')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Idea')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    await screen.findByText('Pull request #7 opened.')
    expect(requestsTo(fetchFn, `POST ${draftsPath}`)).toHaveLength(0)
    const [save] = requestsTo(fetchFn, `PUT ${draftsPath}/${draftId}`)
    expect(save?.headers.get('If-Match')).toBe('"5"')
  })

  it('shows both versions when the doc changed on GitHub, and submits after merging', async () => {
    const theirs = '# Setting up\n\nRun it twice.\n'
    let submits = 0
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`POST ${draftsPath}/${draftId}/submit`]: () =>
        ++submits === 1
          ? problemResponse(409, { title: 'Doc changed on GitHub', reason: 'docChanged', currentBlobSha: theirsSha, currentContent: theirs })
          : jsonResponse({ pullRequest, draftKept: false }, 201),
    })

    await userEvent.type(await screen.findByRole('textbox', { name: 'Markdown' }), 'Mine.')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Mine')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    const conflict = await screen.findByRole('region', { name: 'This doc changed on GitHub' })
    // Each version is a figure captioned by its figcaption (jsdom doesn't name figures from captions, so by text here).
    expect(within(conflict).getByText('Their version (on GitHub now)').closest('figure')).toHaveTextContent('Run it twice.')
    expect(within(conflict).getByText('Differences: their lines and yours').closest('figure')).toHaveTextContent('only in yours')
    expect(screen.getByRole('button', { name: 'Submit as pull request' })).toBeDisabled()

    await userEvent.click(within(conflict).getByRole('button', { name: 'Start from their version' }))
    expect(screen.getByRole('textbox', { name: 'Markdown' })).toHaveValue(theirs)
    await userEvent.type(screen.getByRole('textbox', { name: 'Markdown' }), 'Mine.')
    await userEvent.click(within(conflict).getByRole('button', { name: 'Done merging' }))

    await waitFor(() => expect(screen.queryByRole('region', { name: 'This doc changed on GitHub' })).toBeNull())
    const saves = requestsTo(fetchFn, `PUT ${draftsPath}/${draftId}`)
    expect(await bodyOf(saves.at(-1))).toEqual({ content: `${theirs}Mine.`, baseBlobSha: theirsSha })
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))
    expect(await screen.findByText('Pull request #7 opened.')).toBeInTheDocument()
  })

  it('does not submit when the save before it fails', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`POST ${draftsPath}`]: () => problemResponse(500, { title: 'Boom' }),
    })

    await userEvent.type(await screen.findByRole('textbox', { name: 'Markdown' }), 'Unsaved.')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Edit')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('The draft couldn’t be saved')
    expect(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)).toHaveLength(0)
  })

  it('shows a draft started in another window instead of writing over it', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`POST ${draftsPath}`]: () => problemResponse(409, { title: 'Draft exists', draftId }),
      [`GET ${draftsPath}/${draftId}`]: () => withEtag(draftBody('# Setting up\n\nFrom the desktop app.\n', setupSha), '"9"'),
    })

    await userEvent.type(await screen.findByRole('textbox', { name: 'Markdown' }), 'Here.')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Edit')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    expect(await screen.findByText('This draft was saved in another window, so it was reloaded from there.')).toBeInTheDocument()
    expect(screen.getByRole('textbox', { name: 'Markdown' })).toHaveValue('# Setting up\n\nFrom the desktop app.\n')
    expect(requestsTo(fetchFn, `PUT ${draftsPath}/${draftId}`)).toHaveLength(0)
    expect(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)).toHaveLength(0)
  })

  it('submits once however often it is clicked, and says when later changes were kept as a draft', async () => {
    let release: () => void = () => {}
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`POST ${draftsPath}/${draftId}/submit`]: () =>
        new Promise<Response>((resolve) => {
          release = () => resolve(jsonResponse({ pullRequest, draftKept: true }, 201))
        }),
    })

    await userEvent.type(await screen.findByRole('textbox', { name: 'Markdown' }), 'More.')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Edit')
    const submit = screen.getByRole('button', { name: 'Submit as pull request' })
    await userEvent.click(submit)
    await waitFor(() => expect(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)).toHaveLength(1))
    expect(screen.getByRole('button', { name: 'Opening pull request…' })).toBeDisabled()
    expect(screen.getByRole('textbox', { name: 'Markdown' })).toHaveAttribute('readonly')
    await userEvent.click(screen.getByRole('button', { name: 'Opening pull request…' }))
    release()

    expect(await screen.findByText(/Pull request #7 opened\. You changed the draft while it was being submitted/)).toBeInTheDocument()
    expect(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)).toHaveLength(1)
  })

  it('needs a summary, and says when nothing changed', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`POST ${draftsPath}/${draftId}/submit`]: () => problemResponse(422, { title: 'Nothing changed' }),
    })

    await screen.findByRole('textbox', { name: 'Markdown' })
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))
    expect(screen.getByText('Say what you changed and why.')).toBeInTheDocument()
    expect(screen.getByRole('textbox', { name: 'Edit summary' })).toHaveAttribute('aria-invalid', 'true')
    expect(requestsTo(fetchFn, `POST ${draftsPath}/${draftId}/submit`)).toHaveLength(0)

    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'No-op')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Your draft is the same as the doc on GitHub')
  })

  it('creates a new doc at a path inside the docs folder', async () => {
    const { fetchFn } = renderDocs('/TRK/docs')

    await userEvent.click(await screen.findByRole('link', { name: 'New doc' }))
    const path = await screen.findByRole('textbox', { name: 'Path' })
    await userEvent.type(path, '../escape.md')
    await userEvent.click(screen.getByRole('button', { name: 'Start writing' }))
    expect(screen.getByText(/Use a path like guide\/setup\.md/)).toBeInTheDocument()
    await userEvent.clear(path)
    await userEvent.type(path, 'guide/setup.md')
    await userEvent.click(screen.getByRole('button', { name: 'Start writing' }))
    expect(screen.getByText(/already exists/)).toBeInTheDocument()

    await userEvent.clear(path)
    await userEvent.type(path, 'guide/deploy.md')
    await userEvent.click(screen.getByRole('button', { name: 'Start writing' }))
    const text = await screen.findByRole('textbox', { name: 'Markdown' })
    expect(text).toHaveValue('')
    expect(screen.getByRole('region', { name: 'New doc: guide/deploy.md' })).toBeInTheDocument()
    await userEvent.type(text, '# Deploying')
    await userEvent.type(screen.getByRole('textbox', { name: 'Edit summary' }), 'Add deploy')
    await userEvent.click(screen.getByRole('button', { name: 'Submit as pull request' }))

    await screen.findByText('Pull request #7 opened.')
    expect(await bodyOf(requestsTo(fetchFn, `POST ${draftsPath}`)[0])).toEqual({
      path: 'guide/deploy.md',
      content: '# Deploying',
      baseBlobSha: null,
    })
  })

  it('discards a draft after asking', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md?edit', {
      [`GET ${draftsPath}`]: () => jsonResponse({ items: [{ id: draftId, path: 'guide/setup.md', isNew: false, updatedAt: '2026-11-27T10:00:00Z' }] }),
      [`GET ${draftsPath}/${draftId}`]: () => withEtag(draftBody(`${setup}x`, setupSha), '"5"'),
    })

    await screen.findByRole('textbox', { name: 'Markdown' })
    await userEvent.click(screen.getByRole('button', { name: 'Discard draft' }))
    expect(screen.getByText('Discard this draft? Your changes will be lost.')).toBeInTheDocument()
    await userEvent.click(screen.getAllByRole('button', { name: 'Discard draft' })[0] ?? document.body)

    expect(await screen.findByText('Draft discarded.')).toBeInTheDocument()
    expect(requestsTo(fetchFn, `DELETE ${draftsPath}/${draftId}`)).toHaveLength(1)
  })

  it('shows the doc’s pull requests and where they stand', async () => {
    renderDocs('/TRK/docs/guide/setup.md', {
      [`GET ${docsPath}/pull-requests`]: () =>
        jsonResponse({
          items: [
            { ...pullRequest, status: 'checksRunning' },
            { ...pullRequest, id: 'x', number: 5, summary: 'Older', status: 'merged' },
            { ...pullRequest, id: 'y', number: 3, summary: 'No checks', status: 'open', checksReadable: false, statusCheckedAt: '2026-11-27T10:05:00Z' },
            // Just submitted: its state hasn't been read from GitHub yet, so nothing is said about checks.
            { ...pullRequest, id: 'z', number: 9, summary: 'Fresh', status: 'open', checksReadable: false },
          ],
        }),
    })

    const list = await screen.findByRole('region', { name: 'Pull requests' })
    expect(within(list).getByRole('link', { name: '#7 Explain the setup' })).toHaveAttribute('href', pullRequest.htmlUrl)
    expect(within(list).getByText('Checks running')).toBeInTheDocument()
    expect(within(list).getByText('Merged')).toBeInTheDocument()
    expect(within(list).getAllByText(/needs the Checks permission/)).toHaveLength(1)
    const readOnce = within(list).getByRole('link', { name: '#3 No checks' }).closest('li')
    expect(readOnce).toHaveTextContent(/needs the Checks permission/)
  })

  it('lets viewers read but not edit', async () => {
    const { fetchFn } = renderDocs('/TRK/docs/guide/setup.md', {}, 'viewer')

    expect(await screen.findByRole('article')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Edit' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'New doc' })).toBeNull()
    expect(requestsTo(fetchFn, `GET ${draftsPath}`)).toHaveLength(0)
  })
})
