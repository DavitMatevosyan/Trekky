import { messages } from '../i18n/messages.ts'
import type { HistoryEvent } from './useWorkItemHistory.ts'
import { statusLabel, typeLabel } from './workItemTypes.ts'

const text = messages.workItemHistory

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

function asText(value: unknown): string | null {
  return typeof value === 'string' ? value : null
}

/** "from → to" for a `{ from, to }` change; `null` when the change is not of that shape. */
function arrow(change: unknown, label: (value: string) => string): string | null {
  if (!isRecord(change)) return null
  const from = asText(change.from)
  const to = asText(change.to)
  return from !== null && to !== null ? text.arrow(label(from), label(to)) : null
}

/** One side of an assignment: the name then, `null` for nobody, `undefined` when it cannot be read. */
function personName(side: unknown): string | null | undefined {
  if (side === null) return null
  if (!isRecord(side)) return undefined
  return asText(side.displayName) ?? text.formerMember
}

/** A parent side of a change: `{ id, key }`, or `null` for no parent. */
function parentKey(side: unknown): string | null {
  if (side === null) return text.noValue
  return isRecord(side) ? asText(side.key) : null
}

function parentChange(change: unknown): string | null {
  if (!isRecord(change)) return null
  const from = parentKey(change.from)
  const to = parentKey(change.to)
  return from !== null && to !== null ? text.parentChange(text.arrow(from, to)) : null
}

function updatedFields(changes: Record<string, unknown>): string[] {
  const title = arrow(changes.title, text.quoted)
  const type = arrow(changes.type, typeLabel)
  const parent = parentChange(changes.parent)
  return [
    title && text.titleChange(title),
    type && text.typeChange(type),
    parent,
    changes.descriptionMd ? text.descriptionChange : null,
  ].filter((part) => part !== null)
}

/**
 * What an event did, in one sentence that follows the actor's name (US-09 AC2; docs/tech/activity-events.md). An event
 * type or schema version this code does not know, or a payload it cannot read, still shows as a generic change: history
 * never hides one, and never guesses at a newer version's meaning.
 */
export function historySentence(event: Pick<HistoryEvent, 'eventType' | 'schemaVersion' | 'payload'>): string {
  const { eventType, schemaVersion, payload } = event
  if (Number(schemaVersion) !== 1 || !isRecord(payload)) return text.unknownChange

  switch (eventType) {
    case 'WorkItemCreated': {
      const type = asText(payload.type)
      return type === null ? text.unknownChange : text.created(typeLabel(type))
    }
    case 'WorkItemStatusChanged': {
      const change = arrow(payload, statusLabel)
      return change === null ? text.unknownChange : text.statusChanged(change)
    }
    case 'WorkItemUpdated': {
      const fields = isRecord(payload.changes) ? updatedFields(payload.changes) : []
      return fields.length === 0 ? text.unknownChange : text.updated(fields.join(text.fieldSeparator))
    }
    case 'WorkItemAssigned': {
      const from = personName(payload.from)
      const to = personName(payload.to)
      if (from === undefined || to === undefined || (from === null && to === null)) return text.unknownChange
      if (from === null) return text.assignedTo(to as string)
      if (to === null) return text.unassignedFrom(from)
      return text.reassigned(from, to)
    }
    case 'CommentAdded': {
      const excerpt = asText(payload.excerpt)
      return excerpt === null ? text.unknownChange : text.commented(text.quoted(excerpt))
    }
    case 'CommentEdited': {
      const excerpt = asText(payload.excerpt)
      return excerpt === null ? text.unknownChange : text.commentEdited(text.quoted(excerpt))
    }
    case 'CommentDeleted':
      return text.commentDeleted
    case 'WorkItemDocLinked': {
      const path = asText(payload.path)
      return path === null ? text.unknownChange : text.docLinked(path)
    }
    case 'WorkItemDocUnlinked': {
      const path = asText(payload.path)
      return path === null ? text.unknownChange : text.docUnlinked(path)
    }
    case 'WorkItemDocLinkMoved': {
      const from = asText(payload.from)
      const to = asText(payload.to)
      return from === null || to === null ? text.unknownChange : text.docLinkMoved(from, to)
    }
    default:
      return text.unknownChange
  }
}

/** Who made a change: their current name, or a stand-in when there is none (they left, or it was not a person). */
export function actorName(actor: HistoryEvent['actor']): string {
  if (actor.displayName) return actor.displayName
  return actor.type === 'user' ? text.formerMember : messages.appName
}

/** What on GitHub made a change (TREK-79): its pull request, linked when the URL is GitHub's. */
export interface HistoryVia {
  label: string
  accessibleLabel: string
  url: string | null
}

/**
 * The pull request (or branch) a GitHub webhook change came from, read from the payload's `via`; `null` for any other
 * actor or when there is none. Only an https URL is linked.
 */
export function historyVia(event: Pick<HistoryEvent, 'actor' | 'payload'>): HistoryVia | null {
  if (event.actor.type !== 'github' || !isRecord(event.payload) || !isRecord(event.payload.via)) return null
  const via = event.payload.via
  const rawUrl = asText(via.url)
  const url = rawUrl !== null && rawUrl.startsWith('https://') ? rawUrl : null
  if (typeof via.pullRequest === 'number' && Number.isInteger(via.pullRequest)) {
    return { label: text.viaPullRequest(via.pullRequest), accessibleLabel: text.viaPullRequestLabel(via.pullRequest), url }
  }

  const branch = asText(via.branch)
  return branch === null ? null : { label: branch, accessibleLabel: branch, url: null }
}
