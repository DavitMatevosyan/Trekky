import { Link } from 'react-router'
import { messages } from '../i18n/messages.ts'
import { docRoute } from './docPaths.ts'
import { useMyDrafts } from './useDocEdits.ts'

/** Links to the signed-in user's drafts in the project, to pick up where they left off (TREK-76). */
export function MyDrafts({ projectId, projectKey }: { projectId: string; projectKey: string }) {
  const t = messages.docs.edit
  const drafts = useMyDrafts(projectId, true)
  const items = drafts.data ?? []
  if (items.length === 0) return null

  return (
    <nav aria-label={t.myDrafts} className="grid gap-1">
      <h2 className="text-sm font-medium">{t.myDrafts}</h2>
      <ul className="grid gap-0.5">
        {items.map((draft) => (
          <li key={draft.id}>
            <Link
              to={`${docRoute(projectKey, draft.path)}?edit`}
              title={draft.path}
              className="block truncate rounded px-2 py-1 text-sm text-muted-foreground underline-offset-4 hover:bg-muted hover:underline"
            >
              {draft.path}
              {draft.isNew && <span className="ml-1 text-xs">({t.draftNew})</span>}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  )
}
