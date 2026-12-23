import { actorName, historySentence, historyVia } from './historySentence.ts'

const sentence = (eventType: string, payload: unknown, schemaVersion: number | string = 1) => historySentence({ eventType, schemaVersion, payload })

describe('historySentence', () => {
  it('names the type of a created item', () => {
    expect(sentence('WorkItemCreated', { type: 'tech_debt', title: 'Old code', status: 'todo' })).toBe('created this TechDebt')
  })

  it('shows a status change with the workflow labels', () => {
    expect(sentence('WorkItemStatusChanged', { from: 'in_progress', to: 'in_review' })).toBe('changed status In Progress → In Review')
  })

  it('lists every field an edit changed in one sentence', () => {
    const payload = {
      changes: {
        title: { from: 'Comments', to: 'Comments on items' },
        type: { from: 'task', to: 'bug' },
        parent: { from: null, to: { id: '0190a000-0000-7000-8000-000000000002', key: 'TRK-2' } },
        descriptionMd: { changed: true },
      },
    }

    expect(sentence('WorkItemUpdated', payload)).toBe('changed title “Comments” → “Comments on items”, type Task → Bug, parent — → TRK-2, description')
  })

  it('quotes the start of a comment', () => {
    expect(historySentence({ eventType: 'CommentAdded', schemaVersion: 1, payload: { commentId: 'c1', excerpt: 'Ship it.' } })).toBe(
      'commented “Ship it.”',
    )
    expect(historySentence({ eventType: 'CommentAdded', schemaVersion: 1, payload: { commentId: 'c1' } })).toBe('made a change')
  })

  it('says when a comment was edited or deleted', () => {
    expect(historySentence({ eventType: 'CommentEdited', schemaVersion: 1, payload: { commentId: 'c1', excerpt: 'First' } })).toBe(
      'edited a comment: “First”',
    )
    expect(historySentence({ eventType: 'CommentDeleted', schemaVersion: 1, payload: { commentId: 'c1' } })).toBe('deleted a comment')
  })

  it('names the doc a link was added to or removed from (TREK-78)', () => {
    expect(historySentence({ eventType: 'WorkItemDocLinked', schemaVersion: 1, payload: { linkId: 'l1', path: 'guide/setup.md', title: 'Setup' } })).toBe(
      'linked the doc guide/setup.md',
    )
    expect(historySentence({ eventType: 'WorkItemDocUnlinked', schemaVersion: 1, payload: { linkId: 'l1', path: 'guide/setup.md' } })).toBe(
      'removed the link to the doc guide/setup.md',
    )
    expect(historySentence({ eventType: 'WorkItemDocLinked', schemaVersion: 1, payload: { linkId: 'l1' } })).toBe('made a change')
  })

  it('says a link followed its doc to a new path (TREK-131)', () => {
    expect(
      historySentence({ eventType: 'WorkItemDocLinkMoved', schemaVersion: 1, payload: { linkId: 'l1', from: 'guide/setup.md', to: 'start/install.md', pullRequest: 7 } }),
    ).toBe('followed the doc guide/setup.md to start/install.md')
    expect(historySentence({ eventType: 'WorkItemDocLinkMoved', schemaVersion: 1, payload: { linkId: 'l1', from: 'a.md' } })).toBe('made a change')
  })

  it('says who an item was assigned to, unassigned from, or moved between', () => {
    const davit = { id: 'u1', displayName: 'Davit' }
    const ada = { id: 'u2', displayName: 'Ada' }
    const sentence = (payload: unknown) => historySentence({ eventType: 'WorkItemAssigned', schemaVersion: 1, payload })
    expect(sentence({ from: null, to: davit })).toBe('assigned this to Davit')
    expect(sentence({ from: davit, to: null })).toBe('unassigned Davit')
    expect(sentence({ from: davit, to: ada })).toBe('changed the assignee Davit → Ada')
    expect(sentence({ from: null, to: { id: 'u3', displayName: null } })).toBe('assigned this to A former member')
    expect(sentence({ from: 'u1', to: null })).toBe('made a change')
  })

  it('shows a removed parent', () => {
    const payload = { changes: { parent: { from: { id: '0190a000-0000-7000-8000-000000000002', key: 'TRK-2' }, to: null } } }

    expect(sentence('WorkItemUpdated', payload)).toBe('changed parent TRK-2 → —')
  })

  it('reads a schema version sent as a string', () => {
    expect(sentence('WorkItemStatusChanged', { from: 'todo', to: 'done' }, '1')).toBe('changed status To Do → Done')
  })

  it.each([
    ['an event type it does not know', 'WorkItemArchived', {}, 1],
    ['a schema version it does not know', 'WorkItemStatusChanged', { from: 'todo', to: 'done' }, 2],
    ['a payload that is not an object', 'WorkItemCreated', null, 1],
    ['a status change without its values', 'WorkItemStatusChanged', { to: 'done' }, 1],
    ['an edit with no field it can show', 'WorkItemUpdated', { changes: { rank: { from: 1, to: 2 } } }, 1],
  ])('still shows a change for %s', (_, eventType, payload, schemaVersion) => {
    expect(sentence(eventType, payload, schemaVersion)).toBe('made a change')
  })
})

describe('actorName', () => {
  it('uses the current name', () => {
    expect(actorName({ type: 'user', id: '0190a000-0000-7000-8000-0000000000aa', displayName: 'Davit' })).toBe('Davit')
  })

  it('says a former member when a user has left the organization', () => {
    expect(actorName({ type: 'user', id: '0190a000-0000-7000-8000-0000000000aa', displayName: null })).toBe('A former member')
  })

  it('credits the app for a change no person made', () => {
    expect(actorName({ type: 'system', id: null, displayName: null })).toBe('Trekky')
  })
})

describe('historyVia', () => {
  const github = { type: 'github', id: null, displayName: 'GitHub' }

  it('names the pull request and links it (TREK-79)', () => {
    expect(historyVia({ actor: github, payload: { via: { pullRequest: 52, url: 'https://github.com/acme/app/pull/52' } } })).toEqual({
      label: 'PR #52',
      accessibleLabel: 'pull request #52 on GitHub',
      url: 'https://github.com/acme/app/pull/52',
    })
  })

  it('names the branch of a push, unlinked', () => {
    expect(historyVia({ actor: github, payload: { via: { branch: 'TRK-14-x' } } })).toEqual({ label: 'TRK-14-x', accessibleLabel: 'TRK-14-x', url: null })
  })

  it('links only an https address', () => {
    expect(historyVia({ actor: github, payload: { via: { pullRequest: 1, url: 'javascript:alert(1)' } } })?.url).toBeNull()
  })

  it('says nothing for other actors or without a via', () => {
    expect(historyVia({ actor: { type: 'user', id: null, displayName: 'Davit' }, payload: { via: { pullRequest: 1 } } })).toBeNull()
    expect(historyVia({ actor: github, payload: { from: 'todo', to: 'done' } })).toBeNull()
  })
})
