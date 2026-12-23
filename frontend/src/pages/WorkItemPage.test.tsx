import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { fakeApi, jsonResponse, me, problemResponse, renderApp, requestsTo, validTokens } from '../test/renderApp.tsx'

const summary = (key: string, type: string, title: string, status = 'todo', parentKey: string | null = null) => ({
  id: `0190a000-0000-7000-8000-00000000${key.replace('TRK-', '').padStart(4, '0')}`,
  key,
  type,
  title,
  status,
  parentKey,
  updatedAt: '2026-10-26T10:00:00Z',
})

const epic = summary('TRK-2', 'epic', 'v1.0 Dogfood', 'in_progress')
const item = {
  ...summary('TRK-14', 'story', 'Comments on items', 'in_progress', 'TRK-2'),
  projectId: '0190a000-0000-7000-8000-0000000000b1',
  descriptionMd: 'Members can **discuss** an item.\n\n[bad](javascript:alert(1)) ![tracker](https://example.com/pixel.png)',
  parent: epic,
  children: [summary('TRK-15', 'task', 'Edit own comments', 'todo', 'TRK-14'), summary('TRK-16', 'task', 'Delete own comments', 'done', 'TRK-14')],
  allowedTransitions: ['todo', 'in_review'],
  createdAt: '2026-10-20T10:00:00Z',
  createdBy: { id: '0190a000-0000-7000-8000-0000000000aa', displayName: 'Davit', email: 'davit@example.com' },
}

const itemPath = 'GET /api/v1/work-items/by-key/TRK-14'
const patchPath = `PATCH /api/v1/work-items/${item.id}`

function withETag(body: unknown, etag: string, status = 200) {
  const response = jsonResponse(body, status)
  response.headers.set('ETag', etag)
  return response
}

const historyPath = `GET /api/v1/work-items/${item.id}/history`
const commentsPath = `GET /api/v1/work-items/${item.id}/comments`
const docLinksPath = `GET /api/v1/work-items/${item.id}/doc-links`
const pullRequestsPath = `GET /api/v1/work-items/${item.id}/pull-requests`

function historyEvent(n: number, eventType: string, payload: unknown, occurredAt = item.updatedAt, displayName: string | null = 'Davit') {
  return {
    eventId: `0190a000-0000-7000-8000-00000000e${String(n).padStart(3, '0')}`,
    eventType,
    schemaVersion: 1,
    occurredAt,
    actor: { type: 'user', id: '0190a000-0000-7000-8000-0000000000aa', displayName },
    entity: { type: 'work_item', id: item.id, key: item.key },
    payload,
  }
}

const createdEvent = historyEvent(1, 'WorkItemCreated', { type: 'story', title: 'Comments on items', status: 'todo' })

function renderItem(handlers: Parameters<typeof fakeApi>[0] = {}, path = '/TRK/items/TRK-14') {
  const fetchFn = fakeApi({
    [itemPath]: () => withETag(item, '"7"'),
    [historyPath]: () => jsonResponse({ items: [createdEvent], nextCursor: null }),
    [commentsPath]: () => jsonResponse({ items: [], nextCursor: null }),
    [docLinksPath]: () => jsonResponse({ docs: 'ok', items: [] }),
    [pullRequestsPath]: () => jsonResponse({ items: [] }),
    ...handlers,
  })
  return { ...renderApp({ path, tokens: validTokens, fetchFn }), fetchFn }
}

describe('WorkItemPage', () => {
  it('shows the key, type, title, status, rendered description, parent and children', async () => {
    renderItem()

    const heading = await screen.findByRole('heading', { level: 1 })
    expect(heading).toHaveTextContent('StoryComments on items')
    expect(within(screen.getByRole('navigation', { name: 'Breadcrumb' })).getByText('TRK-14')).toHaveAttribute('aria-current', 'page')
    // The Markdown renderer loads lazily; give it time when the whole suite runs in parallel.
    expect((await screen.findByText('discuss', {}, { timeout: 5000 })).tagName).toBe('STRONG')
    expect(screen.getByText('bad')).not.toHaveAttribute('href', expect.stringContaining('javascript'))
    // Images are links, never loaded.
    expect(screen.queryByRole('img')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'tracker' })).toHaveAttribute('href', 'https://example.com/pixel.png')
    expect(screen.getByRole('link', { name: 'TRK-2 Epic' })).toHaveAttribute('href', '/TRK/items/TRK-2')
    const children = within(screen.getByRole('list', { name: 'Children' })).getAllByRole('listitem')
    expect(children.map((li) => li.textContent)).toEqual(['TRK-15TaskEdit own commentsTo Do', 'TRK-16TaskDelete own commentsDone'])
    expect(screen.getByText('In Progress')).toBeInTheDocument()
  })

  it('opens a child from its title, with the whole row as one link, keeping the way back', async () => {
    const child = { ...item, ...summary('TRK-15', 'task', 'Edit own comments', 'todo', 'TRK-14'), parent: item, children: [] }
    const { router } = renderItem({ 'GET /api/v1/work-items/by-key/TRK-15': () => withETag(child, '"3"') })
    await screen.findByRole('heading', { level: 1 })
    // Arrive from a filtered list, as a list row does, so the breadcrumb has somewhere to return to.
    await router.navigate('/TRK/items/TRK-14', { state: { backTo: '/TRK?status=todo' } })
    // Wait until the page has re-rendered with that state: a click before it would carry the old link state.
    await waitFor(() =>
      expect(within(screen.getByRole('navigation', { name: 'Breadcrumb' })).getByRole('link', { name: 'TRK' })).toHaveAttribute('href', '/TRK?status=todo'),
    )

    const rows = within(await screen.findByRole('list', { name: 'Children' })).getAllByRole('listitem')
    expect(rows).toHaveLength(2)
    for (const row of rows) expect(within(row).getAllByRole('link')).toHaveLength(1)
    expect(within(rows[0] as HTMLElement).getByRole('link')).toHaveAccessibleName('TRK-15 Task Edit own comments To Do')

    await userEvent.click(screen.getByText('Edit own comments'))

    expect(await screen.findByRole('heading', { level: 1, name: 'Task Edit own comments' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/TRK/items/TRK-15')
    expect(within(screen.getByRole('navigation', { name: 'Breadcrumb' })).getByRole('link', { name: 'TRK' })).toHaveAttribute('href', '/TRK?status=todo')
  })

  it('says so when the item does not exist, or belongs to another project', async () => {
    const missing = renderItem({ [itemPath]: () => problemResponse(404, { title: 'Work item not found' }) })
    expect(await screen.findByRole('alert')).toHaveTextContent('This item does not exist.')
    missing.unmount()

    renderItem({}, '/WEB/items/TRK-14')
    expect(await screen.findByRole('alert')).toHaveTextContent('This item does not exist.')
  })

  it('saves only the changed fields as a merge patch with If-Match', async () => {
    const { fetchFn } = renderItem({ [patchPath]: () => withETag({ ...item, title: 'Comments' }, '"8"') })
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const form = screen.getByRole('form', { name: 'Edit item' })

    expect(within(form).getByRole('combobox', { name: 'Parent' })).toHaveValue('TRK-2 · v1.0 Dogfood')
    const title = within(form).getByLabelText('Title')
    await userEvent.clear(title)
    await userEvent.type(title, 'Comments')
    await userEvent.click(within(form).getByRole('button', { name: 'Save' }))

    expect(await screen.findByRole('heading', { level: 1 })).toHaveTextContent('Comments')
    await waitFor(() => expect(screen.queryByRole('form', { name: 'Edit item' })).not.toBeInTheDocument())
    expect(screen.getByRole('status')).toHaveTextContent('Saved TRK-14.')
    const [patch] = requestsTo(fetchFn, patchPath)
    expect(patch?.headers.get('If-Match')).toBe('"7"')
    expect(patch?.headers.get('Content-Type')).toBe('application/merge-patch+json')
    expect(await patch?.json()).toEqual({ title: 'Comments' })
  })

  it('never offers the item as its own parent', async () => {
    const listPath = `GET /api/v1/projects/${item.projectId}/work-items`
    renderItem({ [listPath]: () => jsonResponse({ items: [summary('TRK-14', 'story', 'Comments on items'), epic], nextCursor: null }) })
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const form = screen.getByRole('form', { name: 'Edit item' })

    await userEvent.click(within(form).getByRole('button', { name: 'Clear parent' }))
    await userEvent.click(within(form).getByRole('combobox', { name: 'Parent' }))

    const options = await within(await within(form).findByRole('listbox')).findAllByRole('option')
    expect(options.map((option) => option.textContent)).toEqual(['TRK-2Epicv1.0 Dogfood'])
  })

  it('clears the parent with the clear button', async () => {
    const { fetchFn } = renderItem({ [patchPath]: () => withETag({ ...item, parentKey: null, parent: null }, '"8"') })
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const form = screen.getByRole('form', { name: 'Edit item' })

    await userEvent.click(within(form).getByRole('button', { name: 'Clear parent' }))
    await userEvent.click(within(form).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(requestsTo(fetchFn, patchPath)).toHaveLength(1))
    expect(await requestsTo(fetchFn, patchPath)[0]?.json()).toEqual({ parentId: null })
  })

  it('shows the latest version when someone else changed the item', async () => {
    let version = 7
    const { fetchFn } = renderItem({
      [itemPath]: () => withETag(version === 7 ? item : { ...item, title: 'Renamed elsewhere' }, `"${version}"`),
      [patchPath]: () => {
        version = 9
        return problemResponse(412, { title: 'Changed by someone else', detail: 'This item was changed by someone else.' })
      },
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const form = screen.getByRole('form', { name: 'Edit item' })

    await userEvent.type(within(form).getByLabelText('Title'), ' (mine)')
    await userEvent.click(within(form).getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('This item was changed by someone else. The latest version is shown; make your change again.')).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Renamed elsewhere'))
    await waitFor(() => expect(screen.getByLabelText('Title')).toHaveValue('Renamed elsewhere'))
    expect(requestsTo(fetchFn, itemPath).length).toBeGreaterThanOrEqual(2)
  })

  it('shows children that no longer fit a new type on the type field', async () => {
    renderItem({
      [patchPath]: () =>
        problemResponse(422, {
          title: 'Children do not fit the new type',
          detail: 'A Bug cannot be the parent of TRK-15, TRK-16. Move them first.',
          allowedParentTypes: ['epic', 'story'],
          conflictingChildKeys: ['TRK-15', 'TRK-16'],
        }),
    })
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))
    const form = screen.getByRole('form', { name: 'Edit item' })

    await userEvent.selectOptions(within(form).getByLabelText('Type'), 'bug')
    await userEvent.click(within(form).getByRole('button', { name: 'Save' }))

    expect(await within(form).findByText('A Bug cannot be the parent of TRK-15, TRK-16. Move them first.')).toBeInTheDocument()
    expect(within(form).getByLabelText('Type')).toHaveAttribute('aria-invalid', 'true')
  })

  describe('assignee', () => {
    const assigneeSelect = () => screen.findByRole('combobox', { name: 'Assignee' })
    const ada = { id: me.user.id, displayName: me.user.displayName, email: me.user.email }

    it('offers nobody and every member, and shows the current assignee', async () => {
      renderItem({ [itemPath]: () => withETag({ ...item, assignee: ada }, '"7"') })

      const select = await assigneeSelect()
      await waitFor(() => expect(within(select).getAllByRole('option').map((o) => o.textContent)).toEqual(['Nobody', 'ada@example.com']))
      expect(select).toHaveValue(me.user.id)
    })

    it('still shows an assignee who is no longer a member', async () => {
      const former = { id: '0190a000-0000-7000-8000-0000000000ff', displayName: 'Grace', email: null }
      renderItem({ [itemPath]: () => withETag({ ...item, assignee: former }, '"7"') })

      const select = await assigneeSelect()
      await waitFor(() => expect(within(select).getAllByRole('option').map((o) => o.textContent)).toEqual(['Nobody', 'Grace', 'ada@example.com']))
      expect(select).toHaveValue(former.id)
    })

    it('assigns with a merge patch and If-Match, and announces it', async () => {
      const { fetchFn } = renderItem({
        [itemPath]: () => withETag({ ...item, assignee: null }, '"7"'),
        [patchPath]: () => withETag({ ...item, assignee: ada }, '"8"'),
      })
      const select = await assigneeSelect()
      await waitFor(() => expect(select).toBeEnabled())

      await userEvent.selectOptions(select, me.user.id)

      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('TRK-14 assigned to ada@example.com.'))
      const [patch] = requestsTo(fetchFn, patchPath)
      expect(patch?.headers.get('If-Match')).toBe('"7"')
      expect(await patch?.json()).toEqual({ assigneeId: me.user.id })
    })

    it('assigns to nobody with null', async () => {
      const { fetchFn } = renderItem({
        [itemPath]: () => withETag({ ...item, assignee: ada }, '"7"'),
        [patchPath]: () => withETag({ ...item, assignee: null }, '"8"'),
      })
      const select = await assigneeSelect()
      await waitFor(() => expect(select).toBeEnabled())

      await userEvent.selectOptions(select, 'Nobody')

      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('TRK-14 is assigned to nobody.'))
      expect(await requestsTo(fetchFn, patchPath)[0]?.json()).toEqual({ assigneeId: null })
    })

    it('says so when the person is not a member', async () => {
      renderItem({
        [itemPath]: () => withETag({ ...item, assignee: null }, '"7"'),
        [patchPath]: () => problemResponse(422, { title: 'Assignee not allowed' }),
      })
      const select = await assigneeSelect()
      await waitFor(() => expect(select).toBeEnabled())

      await userEvent.selectOptions(select, me.user.id)

      expect(await screen.findByRole('alert')).toHaveTextContent('That person is not a member of this organization.')
    })
  })

  describe('status', () => {
    const statusPath = `POST /api/v1/work-items/${item.id}/status`
    const statusSelect = () => screen.findByRole('combobox', { name: 'Status' })

    it('offers only the current status and the allowed moves, in workflow order', async () => {
      renderItem()

      const options = within(await statusSelect()).getAllByRole('option')
      expect(options.map((option) => option.textContent)).toEqual(['To Do', 'In Progress', 'In Review'])
      expect(await statusSelect()).toHaveValue('in_progress')
    })

    it('moves the item with If-Match and announces it', async () => {
      const { fetchFn } = renderItem({
        [statusPath]: () => withETag({ ...item, status: 'in_review', allowedTransitions: ['todo', 'in_progress', 'done'] }, '"8"'),
      })

      await userEvent.selectOptions(await statusSelect(), 'in_review')

      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('TRK-14 moved to In Review.'))
      const select = await statusSelect()
      expect(select).toHaveValue('in_review')
      expect(within(select).getAllByRole('option').map((option) => option.textContent)).toEqual(['To Do', 'In Progress', 'In Review', 'Done'])
      const [move] = requestsTo(fetchFn, statusPath)
      expect(move?.headers.get('If-Match')).toBe('"7"')
      expect(await move?.json()).toEqual({ to: 'in_review' })
    })

    it('shows the latest status when someone else changed the item', async () => {
      let version = 7
      const { fetchFn } = renderItem({
        [itemPath]: () => withETag(version === 7 ? item : { ...item, status: 'todo', allowedTransitions: ['in_progress'] }, `"${version}"`),
        [statusPath]: () => {
          version = 9
          return problemResponse(412, { title: 'Changed by someone else' })
        },
      })

      await userEvent.selectOptions(await statusSelect(), 'in_review')

      expect(await screen.findByRole('alert')).toHaveTextContent(
        'This item was changed by someone else. Its latest status is shown; change it again.',
      )
      await waitFor(async () => expect(await statusSelect()).toHaveValue('todo'))
      expect(requestsTo(fetchFn, itemPath).length).toBeGreaterThanOrEqual(2)
    })

    it('says where the item can go when the move is not allowed', async () => {
      renderItem({
        [statusPath]: () =>
          problemResponse(422, { title: 'Status change not allowed', allowedTransitions: ['todo', 'in_review'] }),
      })

      await userEvent.selectOptions(await statusSelect(), 'todo')

      expect(await screen.findByRole('alert')).toHaveTextContent('This item can only move to To Do or In Review.')
      expect(await statusSelect()).toHaveValue('in_progress')
      expect(await statusSelect()).toHaveAttribute('aria-invalid', 'true')

      // Editing the item is other work: the failed move's message goes.
      await userEvent.click(screen.getByRole('button', { name: 'Edit' }))
      expect(screen.queryByText('This item can only move to To Do or In Review.')).not.toBeInTheDocument()
      expect(await statusSelect()).not.toHaveAttribute('aria-invalid')
    })

    it('cannot be changed while the item is being edited', async () => {
      renderItem()
      await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))

      expect(await statusSelect()).toBeDisabled()
      await userEvent.click(within(screen.getByRole('form', { name: 'Edit item' })).getByRole('button', { name: 'Cancel' }))
      expect(await statusSelect()).toBeEnabled()
    })
  })

  describe('history', () => {
    const historyRows = async () => within(await screen.findByRole('list', { name: 'History' })).getAllByRole('listitem')

    it('shows who changed what and when, newest first', async () => {
      renderItem({
        [historyPath]: () =>
          jsonResponse({
            items: [historyEvent(2, 'WorkItemStatusChanged', { from: 'todo', to: 'in_progress' }, item.updatedAt, null), createdEvent],
            nextCursor: null,
          }),
      })

      const rows = await historyRows()

      expect(rows).toHaveLength(2)
      expect(rows[0]).toHaveTextContent('A former member changed status To Do → In Progress')
      expect(rows[1]).toHaveTextContent('Davit created this Story')
      expect(rows[1]?.querySelector('time')).toHaveAttribute('datetime', item.updatedAt)
    })

    it('credits GitHub with the pull request that moved the item (TREK-79)', async () => {
      const moved = {
        ...historyEvent(2, 'WorkItemStatusChanged', {
          from: 'in_progress',
          to: 'in_review',
          via: { pullRequest: 52, url: 'https://github.com/acme/app/pull/52', branch: 'TRK-14-comments' },
        }),
        actor: { type: 'github', id: null, displayName: 'GitHub' },
      }
      const started = {
        ...historyEvent(3, 'WorkItemStatusChanged', { from: 'todo', to: 'in_progress', via: { branch: 'TRK-14-comments' } }),
        actor: { type: 'github', id: null, displayName: 'GitHub' },
      }
      renderItem({ [historyPath]: () => jsonResponse({ items: [moved, started, createdEvent], nextCursor: null }) })

      const rows = await historyRows()

      expect(rows[0]).toHaveTextContent('GitHub (PR #52) changed status In Progress → In Review')
      expect(within(rows[0] as HTMLElement).getByRole('link', { name: 'pull request #52 on GitHub' })).toHaveAttribute(
        'href',
        'https://github.com/acme/app/pull/52',
      )
      expect(rows[1]).toHaveTextContent('GitHub (TRK-14-comments) changed status To Do → In Progress')
      expect(within(rows[1] as HTMLElement).queryByRole('link')).not.toBeInTheDocument()
    })

    it('loads older events with the cursor', async () => {
      const older = historyEvent(0, 'WorkItemUpdated', { changes: { title: { from: 'A', to: 'B' } } })
      const { fetchFn } = renderItem({
        [historyPath]: (request) =>
          new URL(request.url).searchParams.get('cursor') === 'page-2'
            ? jsonResponse({ items: [older], nextCursor: null })
            : jsonResponse({ items: [createdEvent], nextCursor: 'page-2' }),
      })

      await userEvent.click(await screen.findByRole('button', { name: 'Load more' }))

      await waitFor(async () => expect(await historyRows()).toHaveLength(2))
      expect((await historyRows())[1]).toHaveTextContent('Davit changed title “A” → “B”')
      expect(screen.queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument()
      expect(requestsTo(fetchFn, historyPath)).toHaveLength(2)
    })

    it('shows a new change once its event has arrived', async () => {
      const movedAt = '2026-10-26T11:00:00Z'
      const moved = { ...item, status: 'in_review', updatedAt: movedAt, allowedTransitions: ['todo', 'in_progress', 'done'] }
      const statusChanged = historyEvent(2, 'WorkItemStatusChanged', { from: 'in_progress', to: 'in_review' }, movedAt)
      let moves = 0
      let readsAfterMove = 0
      renderItem({
        [`POST /api/v1/work-items/${item.id}/status`]: () => {
          moves += 1
          return withETag(moved, '"8"')
        },
        [historyPath]: () => {
          if (moves > 0) readsAfterMove += 1
          // The first read after the move is too early: the event is still in the outbox.
          return jsonResponse({ items: readsAfterMove > 1 ? [statusChanged, createdEvent] : [createdEvent], nextCursor: null })
        },
      })

      await userEvent.selectOptions(await screen.findByRole('combobox', { name: 'Status' }), 'in_review')

      await waitFor(async () => expect((await historyRows())[0]).toHaveTextContent('Davit changed status In Progress → In Review'), { timeout: 3000 })
      expect(await historyRows()).toHaveLength(2)
    })

    it('goes back to the newest events after a change', async () => {
      const movedAt = '2026-10-26T11:00:00Z'
      const older = historyEvent(0, 'WorkItemUpdated', { changes: { title: { from: 'A', to: 'B' } } })
      const statusChanged = historyEvent(2, 'WorkItemStatusChanged', { from: 'in_progress', to: 'in_review' }, movedAt)
      let moved = false
      renderItem({
        [`POST /api/v1/work-items/${item.id}/status`]: () => {
          moved = true
          return withETag({ ...item, status: 'in_review', updatedAt: movedAt, allowedTransitions: ['todo', 'in_progress', 'done'] }, '"8"')
        },
        [historyPath]: (request) => {
          if (moved) return jsonResponse({ items: [statusChanged, createdEvent], nextCursor: 'page-2' })
          return new URL(request.url).searchParams.get('cursor') === 'page-2'
            ? jsonResponse({ items: [older], nextCursor: null })
            : jsonResponse({ items: [createdEvent], nextCursor: 'page-2' })
        },
      })
      await userEvent.click(await screen.findByRole('button', { name: 'Load more' }))
      await waitFor(async () => expect((await historyRows())[1]).toHaveTextContent('changed title'))

      await userEvent.selectOptions(await screen.findByRole('combobox', { name: 'Status' }), 'in_review')

      await waitFor(async () => expect((await historyRows())[0]).toHaveTextContent('changed status In Progress → In Review'))
      expect((await historyRows()).map((row) => row.textContent)).not.toContainEqual(expect.stringContaining('changed title'))
    })

    it('recovers by itself when a read fails', async () => {
      let reads = 0
      renderItem({
        [historyPath]: () => {
          reads += 1
          return reads === 1 ? problemResponse(500, { title: 'Server error' }) : jsonResponse({ items: [createdEvent], nextCursor: null })
        },
      })

      expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the history. Please try again.')

      await waitFor(async () => expect((await historyRows())[0]).toHaveTextContent('Davit created this Story'), { timeout: 3000 })
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })

    it('keeps one steady alert while every read fails, then stops', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      try {
        const { fetchFn } = renderItem({ [historyPath]: () => problemResponse(500, { title: 'Server error' }) })
        const alert = await screen.findByRole('alert')

        for (let tick = 0; tick < 40; tick += 1) {
          await vi.advanceTimersByTimeAsync(250)
          expect(screen.getByRole('alert')).toBe(alert)
          expect(screen.queryByText('Loading history…')).not.toBeInTheDocument()
          expect(screen.queryByRole('list', { name: 'History' })).not.toBeInTheDocument()
        }

        expect(requestsTo(fetchFn, historyPath)).toHaveLength(10)
      } finally {
        vi.useRealTimers()
      }
    })

    it('stops checking when a change never gets an event', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      try {
        const { fetchFn } = renderItem({ [historyPath]: () => jsonResponse({ items: [], nextCursor: null }) })
        expect(await screen.findByText('No history yet.')).toBeInTheDocument()

        await vi.advanceTimersByTimeAsync(20_000)

        expect(requestsTo(fetchFn, historyPath)).toHaveLength(10)
      } finally {
        vi.useRealTimers()
      }
    })

    it('keeps the rest of the page when the history cannot load', async () => {
      renderItem({ [historyPath]: () => problemResponse(500, { title: 'Server error' }) })

      expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the history. Please try again.')
      expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Comments on items')
    })
  })

  describe('comments', () => {
    const postPath = `POST /api/v1/work-items/${item.id}/comments`
    const comment = (n: number, bodyMd: string, author: { id: string; displayName: string; email: string | null } | null = item.createdBy) => ({
      id: `0190a000-0000-7000-8000-00000000c${String(n).padStart(3, '0')}`,
      workItemId: item.id,
      authorId: '0190a000-0000-7000-8000-0000000000aa',
      author,
      bodyMd,
      createdAt: `2026-10-2${n}T10:00:00Z`,
      updatedAt: `2026-10-2${n}T10:00:00Z`,
      edited: false,
      etag: `"c${n}"`,
    })
    // Written by the signed-in user (renderApp's me), so it has Edit and Delete.
    const mine = (n: number, bodyMd: string, edited = false) => ({
      ...comment(n, bodyMd, { id: me.user.id, displayName: me.user.displayName, email: me.user.email }),
      authorId: me.user.id,
      edited,
    })
    const commentPath = (n: number) => `/api/v1/comments/0190a000-0000-7000-8000-00000000c${String(n).padStart(3, '0')}`
    const commentRows = async () => within(await screen.findByRole('list', { name: 'Comments' })).getAllByRole('listitem')

    it('waits in the history for the newest comment, also right after a reload', async () => {
      // The page opens with a comment whose event is still in the outbox: the first history read does not have it yet,
      // so the history checks again until it arrives.
      const posted = comment(7, 'Agreed.')
      const commented = historyEvent(2, 'CommentAdded', { commentId: posted.id, excerpt: 'Agreed.' }, posted.updatedAt)
      let reads = 0
      renderItem({
        [commentsPath]: () => jsonResponse({ items: [posted], nextCursor: null }),
        [historyPath]: () => {
          reads += 1
          return jsonResponse({ items: reads > 1 ? [commented, createdEvent] : [createdEvent], nextCursor: null })
        },
      })

      const history = () => within(screen.getByRole('list', { name: 'History' })).getAllByRole('listitem')
      await waitFor(() => expect(history()[0]).toHaveTextContent('Davit commented “Agreed.”'), { timeout: 3000 })
      expect(history()).toHaveLength(2)
      // Read only once the comments were in, then once more for the late event: no read with the item's older time.
      expect(reads).toBe(2)
    })

    it('shows the comments oldest first with author, time and Markdown', async () => {
      renderItem({
        [commentsPath]: () =>
          jsonResponse({ items: [comment(1, 'Keep it **flat**.'), comment(2, 'Agreed.', null)], nextCursor: null }),
      })

      const rows = await commentRows()
      expect(rows).toHaveLength(2)
      expect(rows[0]).toHaveTextContent('Davit')
      const first = rows[0]
      if (!first) throw new Error('The first comment is missing.')
      expect(within(first).getByText('flat').tagName).toBe('STRONG')
      expect(within(first).getByRole('time')).toBeInTheDocument()
      expect(rows[1]).toHaveTextContent('A former member')
      expect(rows[1]).toHaveTextContent('Agreed.')
    })

    it('says when there are no comments yet', async () => {
      renderItem()
      expect(await screen.findByText('No comments yet.')).toBeInTheDocument()
    })

    it('loads more comments after the first page', async () => {
      renderItem({
        [commentsPath]: (request) =>
          new URL(request.url).searchParams.get('cursor') === 'next'
            ? jsonResponse({ items: [comment(3, 'Third')], nextCursor: null })
            : jsonResponse({ items: [comment(1, 'First'), comment(2, 'Second')], nextCursor: 'next' }),
      })
      expect(await commentRows()).toHaveLength(2)

      await userEvent.click(screen.getByRole('button', { name: 'Show more comments' }))

      await waitFor(async () => expect(await commentRows()).toHaveLength(3))
      expect((await commentRows())[2]).toHaveTextContent('Third')
      expect(screen.queryByRole('button', { name: 'Show more comments' })).not.toBeInTheDocument()
    })

    it('posts a comment, clears the box, shows it and announces it', async () => {
      let posted: ReturnType<typeof comment> | null = null
      const { fetchFn } = renderItem({
        [commentsPath]: () => jsonResponse({ items: posted ? [posted] : [], nextCursor: null }),
        [postPath]: () => {
          posted = comment(5, 'Ship it.')
          return jsonResponse(posted, 201)
        },
      })
      const box = await screen.findByLabelText('Add a comment')
      expect(box).toHaveAccessibleDescription('Markdown is supported.')

      await userEvent.type(box, 'Ship it.')
      await userEvent.click(screen.getByRole('button', { name: 'Post comment' }))

      expect(await commentRows()).toHaveLength(1)
      expect(box).toHaveValue('')
      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Comment posted.'))
      expect(await requestsTo(fetchFn, postPath)[0]?.json()).toEqual({ bodyMd: 'Ship it.' })
    })

    it('asks for some text without sending an empty comment', async () => {
      const { fetchFn } = renderItem()
      const box = await screen.findByLabelText('Add a comment')

      await userEvent.type(box, '   ')
      await userEvent.click(screen.getByRole('button', { name: 'Post comment' }))

      expect(box).toHaveAccessibleDescription('Markdown is supported. Write something to comment.')
      expect(box).toHaveFocus()
      expect(requestsTo(fetchFn, postPath)).toHaveLength(0)
    })

    it('shows the field error the API sends, and keeps the text', async () => {
      renderItem({ [postPath]: () => problemResponse(400, { title: 'Invalid', errors: { bodyMd: ['A comment can be at most 20,000 characters.'] } }) })
      const box = await screen.findByLabelText('Add a comment')

      await userEvent.type(box, 'Too long, says the server')
      await userEvent.click(screen.getByRole('button', { name: 'Post comment' }))

      await waitFor(() => expect(box).toHaveAccessibleDescription('Markdown is supported. A comment can be at most 20,000 characters.'))
      expect(box).toHaveValue('Too long, says the server')
    })

    it('says so when posting fails, and keeps the text', async () => {
      renderItem({ [postPath]: () => problemResponse(500, { title: 'Server error' }) })
      const box = await screen.findByLabelText('Add a comment')

      await userEvent.type(box, 'Hello')
      await userEvent.click(screen.getByRole('button', { name: 'Post comment' }))

      expect(await screen.findByRole('alert')).toHaveTextContent('Could not post the comment. Please try again.')
      expect(box).toHaveValue('Hello')
    })

    it('offers Edit and Delete only on your own comments, and marks edited ones', async () => {
      renderItem({ [commentsPath]: () => jsonResponse({ items: [comment(1, 'Theirs'), mine(2, 'Mine', true)], nextCursor: null }) })

      const [theirs, own] = await commentRows()
      if (!theirs || !own) throw new Error('Two comments expected.')
      expect(within(theirs).queryByRole('button')).not.toBeInTheDocument()
      expect(theirs).not.toHaveTextContent('edited')
      expect(within(own).getByRole('button', { name: 'Edit' })).toHaveAccessibleDescription(/ada@example.com/)
      expect(within(own).getByRole('button', { name: 'Delete' })).toBeInTheDocument()
      expect(own).toHaveTextContent('edited')
    })

    it('edits your own comment with If-Match, shows it edited and announces it', async () => {
      let current = mine(1, 'Frist')
      const { fetchFn } = renderItem({
        [commentsPath]: () => jsonResponse({ items: [current], nextCursor: null }),
        [`PATCH ${commentPath(1)}`]: () => {
          current = { ...mine(1, 'First', true), etag: '"c1b"' }
          return jsonResponse(current)
        },
      })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Edit' }))
      const box = within(row).getByLabelText('Edit comment')
      expect(box).toHaveFocus()
      expect(box).toHaveValue('Frist')
      await userEvent.clear(box)
      await userEvent.type(box, 'First')
      await userEvent.click(within(row).getByRole('button', { name: 'Save' }))

      await waitFor(async () => expect((await commentRows())[0]).toHaveTextContent(/edited.*First/))
      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Comment saved.'))
      const [saved] = await commentRows()
      if (!saved) throw new Error('A comment expected.')
      expect(within(saved).getByRole('button', { name: 'Edit' })).toHaveFocus()
      const [patch] = requestsTo(fetchFn, `PATCH ${commentPath(1)}`)
      expect(patch?.headers.get('If-Match')).toBe('"c1"')
      expect(patch?.headers.get('Content-Type')).toBe('application/merge-patch+json')
      expect(await patch?.json()).toEqual({ bodyMd: 'First' })
    })

    it('cancels an edit without a request and returns focus to Edit', async () => {
      const { fetchFn } = renderItem({ [commentsPath]: () => jsonResponse({ items: [mine(1, 'Stay')], nextCursor: null }) })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Edit' }))
      await userEvent.type(within(row).getByLabelText('Edit comment'), ' changed')
      await userEvent.click(within(row).getByRole('button', { name: 'Cancel' }))

      expect(row).toHaveTextContent('Stay')
      expect(within(row).getByRole('button', { name: 'Edit' })).toHaveFocus()
      expect(requestsTo(fetchFn, `PATCH ${commentPath(1)}`)).toHaveLength(0)
    })

    it('keeps the draft when the comment was changed elsewhere, so Save again overwrites it', async () => {
      renderItem({
        [commentsPath]: () => jsonResponse({ items: [mine(1, 'Old')], nextCursor: null }),
        [`PATCH ${commentPath(1)}`]: () => problemResponse(412, { title: 'Changed elsewhere' }),
      })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Edit' }))
      await userEvent.type(within(row).getByLabelText('Edit comment'), ' and new')
      await userEvent.click(within(row).getByRole('button', { name: 'Save' }))

      expect(await within(row).findByRole('alert')).toHaveTextContent(
        'This comment was changed elsewhere. Save again to replace it with your text, or cancel to see the latest version.',
      )
      expect(within(row).getByLabelText('Edit comment')).toHaveValue('Old and new')
    })

    it('asks before deleting your own comment, and Keep it changes nothing', async () => {
      const { fetchFn } = renderItem({ [commentsPath]: () => jsonResponse({ items: [mine(1, 'Keep me')], nextCursor: null }) })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Delete' }))
      const confirm = within(row).getByRole('group', { name: 'Delete this comment?' })
      expect(within(confirm).getByRole('button', { name: 'Keep it' })).toHaveFocus()
      await userEvent.click(within(confirm).getByRole('button', { name: 'Keep it' }))

      expect(within(row).getByRole('button', { name: 'Delete' })).toHaveFocus()
      expect(requestsTo(fetchFn, `DELETE ${commentPath(1)}`)).toHaveLength(0)
    })

    it('deletes your own comment, announces it and keeps focus in the comments', async () => {
      let deleted = false
      const { fetchFn } = renderItem({
        [commentsPath]: () => jsonResponse({ items: deleted ? [] : [mine(1, 'Oops')], nextCursor: null }),
        [`DELETE ${commentPath(1)}`]: () => {
          deleted = true
          return jsonResponse({ id: mine(1, '').id, deletedAt: '2026-10-21T11:00:00Z' })
        },
      })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Delete' }))
      await userEvent.click(within(row).getByRole('button', { name: 'Delete comment' }))

      expect(await screen.findByText('No comments yet.')).toBeInTheDocument()
      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Comment deleted.'))
      expect(screen.getByRole('heading', { name: 'Comments' })).toHaveFocus()
      expect(requestsTo(fetchFn, `DELETE ${commentPath(1)}`)).toHaveLength(1)
    })

    it('treats a comment deleted meanwhile as deleted', async () => {
      let deleted = false
      renderItem({
        [commentsPath]: () => jsonResponse({ items: deleted ? [] : [mine(1, 'Gone elsewhere')], nextCursor: null }),
        [`DELETE ${commentPath(1)}`]: () => {
          deleted = true
          return problemResponse(404, { title: 'Comment not found' })
        },
      })
      const [row] = await commentRows()
      if (!row) throw new Error('A comment expected.')

      await userEvent.click(within(row).getByRole('button', { name: 'Delete' }))
      await userEvent.click(within(row).getByRole('button', { name: 'Delete comment' }))

      expect(await screen.findByText('No comments yet.')).toBeInTheDocument()
      await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Comment deleted.'))
      expect(screen.getByRole('heading', { name: 'Comments' })).toHaveFocus()
    })

    it('keeps the rest of the page when the comments cannot load', async () => {
      renderItem({ [commentsPath]: () => problemResponse(500, { title: 'Server error' }) })

      expect(await screen.findByRole('alert')).toHaveTextContent('Could not load the comments. Please try again.')
      expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Comments on items')
    })
  })

  describe('pull requests (TREK-79)', () => {
    it('lists the pull requests that name the item with their state', async () => {
      renderItem({
        [pullRequestsPath]: () =>
          jsonResponse({
            items: [
              {
                repository: 'acme/app',
                number: 52,
                title: 'TRK-14: Comments on items',
                url: 'https://github.com/acme/app/pull/52',
                state: 'merged',
                headBranch: 'TRK-14-comments',
                baseBranch: 'dev',
                updatedAt: '2026-12-22T10:00:00Z',
              },
            ],
          }),
      })

      const list = await screen.findByRole('list', { name: 'Pull requests' })
      const row = within(list).getByRole('listitem')
      expect(within(row).getByRole('link', { name: /#52 TRK-14: Comments on items/ })).toHaveAttribute('href', 'https://github.com/acme/app/pull/52')
      expect(row).toHaveTextContent('acme/app · TRK-14-comments → dev')
      expect(row).toHaveTextContent('Merged')
    })

    it('shows nothing while the item has no pull request', async () => {
      renderItem()

      await screen.findByRole('list', { name: 'History' })
      expect(screen.queryByRole('heading', { name: 'Pull requests' })).not.toBeInTheDocument()
    })
  })

  describe('docs (TREK-78)', () => {
    const docsTreePath = `GET /api/v1/projects/${item.projectId}/docs`
    const linkPath = `POST /api/v1/work-items/${item.id}/doc-links`
    const handbook = {
      id: '0190a000-0000-7000-8000-0000000000d1',
      path: 'README.md',
      title: 'Handbook',
      htmlUrl: 'https://github.com/acme/handbook/blob/dev/docs/README.md',
      state: 'ok',
      createdAt: '2026-10-26T11:00:00Z',
    }
    const gone = { id: '0190a000-0000-7000-8000-0000000000d2', path: 'guide/old.md', title: null, htmlUrl: null, state: 'missing', createdAt: '2026-10-26T11:00:00Z' }
    const docsTree = {
      projectId: item.projectId,
      repository: 'acme/handbook',
      branch: 'dev',
      docsPath: 'docs/',
      htmlUrl: 'https://github.com/acme/handbook/tree/dev/docs',
      lastCommit: null,
      checkedAt: null,
      stale: false,
      folderMissing: false,
      truncated: false,
      files: [
        { path: 'README.md', title: 'Handbook', size: 10, tooLarge: false },
        { path: 'guide/deploy.md', title: 'Deploying', size: 10, tooLarge: false },
        { path: 'guide/setup.md', title: 'Setting up', size: 10, tooLarge: false },
      ],
    }

    it('lists linked docs as links to the docs page, and a doc gone from GitHub as missing', async () => {
      const unchecked = { ...handbook, id: '0190a000-0000-7000-8000-0000000000d3', path: 'guide/far.md', title: null, state: 'unknown' }
      renderItem({ [docLinksPath]: () => jsonResponse({ docs: 'ok', items: [handbook, gone, unchecked] }) })

      const list = await screen.findByRole('list', { name: 'Docs' })
      const rows = within(list).getAllByRole('listitem')
      expect(within(rows[0] as HTMLElement).getByRole('link', { name: /Handbook/ })).toHaveAttribute('href', '/TRK/docs/README.md')
      expect(within(rows[1] as HTMLElement).queryByRole('link')).not.toBeInTheDocument()
      expect(rows[1]).toHaveTextContent('guide/old.md')
      expect(rows[1]).toHaveTextContent('Missing on GitHub')
      expect(within(list).getByRole('button', { name: 'Remove the link to guide/old.md' })).toBeInTheDocument()
      // A doc that could not be checked is not called broken, and says why in plain text.
      expect(rows[2]).toHaveTextContent('Can’t check now')
      expect(rows[2]).toHaveTextContent('too many docs to check')
      expect(rows[2]).not.toHaveTextContent('Missing on GitHub')
    })

    it('links a doc chosen with the keyboard, then announces it and offers only the rest', async () => {
      let linked = false
      const { fetchFn } = renderItem({
        [docLinksPath]: () => jsonResponse({ docs: 'ok', items: linked ? [handbook, { ...handbook, id: 'x', path: 'guide/setup.md', title: 'Setting up' }] : [handbook] }),
        [docsTreePath]: () => jsonResponse(docsTree),
        [linkPath]: () => {
          linked = true
          return jsonResponse({ ...handbook, id: 'x', path: 'guide/setup.md', title: 'Setting up' }, 201)
        },
      })

      await userEvent.click(await screen.findByRole('button', { name: 'Link a doc' }))
      const picker = screen.getByRole('combobox', { name: 'Doc to link' })
      expect(picker).toHaveFocus()
      // Linked docs are not offered again.
      const options = () => within(screen.getByRole('listbox', { name: 'Doc to link' })).getAllByRole('option')
      await waitFor(() => expect(options()).toHaveLength(2))
      await userEvent.type(picker, 'set')
      expect(options().map((o) => o.textContent)).toEqual(['Setting upguide/setup.md'])
      await userEvent.keyboard('{ArrowDown}{Enter}')

      await waitFor(() => expect(requestsTo(fetchFn, linkPath)).toHaveLength(1))
      expect(await requestsTo(fetchFn, linkPath)[0]?.json()).toEqual({ path: 'guide/setup.md' })
      await waitFor(() => expect(screen.getAllByRole('status').some((s) => s.textContent === 'Linked Setting up.')).toBe(true))
      expect(screen.queryByRole('combobox', { name: 'Doc to link' })).not.toBeInTheDocument()
      expect(await screen.findByRole('link', { name: /Setting up/ })).toHaveAttribute('href', '/TRK/docs/guide/setup.md')
      expect(screen.getByRole('button', { name: 'Link a doc' })).toHaveFocus()
    })

    it('removes a link and announces it', async () => {
      let removed = false
      const unlinkPath = `DELETE /api/v1/work-items/${item.id}/doc-links/${handbook.id}`
      const { fetchFn } = renderItem({
        [docLinksPath]: () => jsonResponse({ docs: 'ok', items: removed ? [] : [handbook] }),
        [unlinkPath]: () => {
          removed = true
          return jsonResponse({ id: handbook.id, path: handbook.path, removedAt: '2026-10-26T12:00:00Z' })
        },
      })

      await userEvent.click(await screen.findByRole('button', { name: 'Remove the link to Handbook' }))

      await waitFor(() => expect(requestsTo(fetchFn, unlinkPath)).toHaveLength(1))
      expect(await screen.findByText('No docs linked.')).toBeInTheDocument()
      await waitFor(() => expect(screen.getAllByRole('status').some((s) => s.textContent === 'Removed the link to Handbook.')).toBe(true))
    })

    it('says so in the picker when the project has no docs repository', async () => {
      renderItem({ [docsTreePath]: () => problemResponse(404, { title: 'No GitHub repository linked' }) })

      await userEvent.click(await screen.findByRole('button', { name: 'Link a doc' }))

      expect(await screen.findByText('This project has no docs repository yet, so there are no docs to link.')).toBeInTheDocument()
    })
  })

  it('closes without a request when nothing changed', async () => {
    const { fetchFn } = renderItem()
    await userEvent.click(await screen.findByRole('button', { name: 'Edit' }))

    await userEvent.click(within(screen.getByRole('form', { name: 'Edit item' })).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(screen.getByRole('button', { name: 'Edit' })).toHaveFocus())
    expect(requestsTo(fetchFn, patchPath)).toHaveLength(0)
  })
})

describe('WorkItemPage roles (TREK-46)', () => {
  const ownComment = {
    id: '0190a000-0000-7000-8000-00000000c001',
    workItemId: item.id,
    authorId: me.user.id,
    author: { id: me.user.id, displayName: me.user.displayName, email: me.user.email },
    bodyMd: 'Written before I became a viewer',
    createdAt: '2026-10-21T10:00:00Z',
    updatedAt: '2026-10-21T10:00:00Z',
    edited: false,
    etag: '"c1"',
  }

  it('shows a viewer the item read-only, even their own old comment', async () => {
    renderItem({
      'GET /api/v1/me': () => jsonResponse({ ...me, role: 'viewer' }),
      [commentsPath]: () => jsonResponse({ items: [ownComment], nextCursor: null }),
    })

    await screen.findByText('Written before I became a viewer')
    // The signed-in user's email in the header: the role is known.
    await waitFor(() => expect(screen.getAllByText(me.user.email).length).toBeGreaterThan(1))
    expect(screen.queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^Delete/ })).not.toBeInTheDocument()
    // Status and assignee as text, not as (faded) controls.
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument()
    expect(screen.getByText('Status', { selector: 'dt' }).nextElementSibling).toHaveTextContent('In Progress')
    expect(screen.getByText('Assignee', { selector: 'dt' }).nextElementSibling).toHaveTextContent('Nobody')
    expect(screen.queryByRole('textbox', { name: 'Add a comment' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Post comment' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Link a doc' })).not.toBeInTheDocument()
  })

  it('lets a member edit the item and comment', async () => {
    renderItem({ 'GET /api/v1/me': () => jsonResponse({ ...me, role: 'member' }) })

    expect(await screen.findByRole('button', { name: 'Edit' })).toBeInTheDocument()
    expect(await screen.findByRole('combobox', { name: 'Status' })).toBeEnabled()
    expect(screen.getByRole('textbox', { name: 'Add a comment' })).toBeInTheDocument()
  })
})
