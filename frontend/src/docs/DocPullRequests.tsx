import { Link } from 'react-router'
import { RelativeTime } from '../components/RelativeTime.tsx'
import { messages } from '../i18n/messages.ts'
import { docRoute } from './docPaths.ts'
import { useDocPullRequests } from './useDocEdits.ts'

interface DocPullRequestsProps {
  projectId: string
  projectKey: string
  path: string
}

/**
 * The pull requests submitted for a doc and where each stands (TREK-76): its edits, and its moves away or here
 * (TREK-131), with a link to where a merged move took it. Nothing when there are none.
 */
export function DocPullRequests({ projectId, projectKey, path }: DocPullRequestsProps) {
  const t = messages.docs.pullRequests
  const pullRequests = useDocPullRequests(projectId, path)
  const items = pullRequests.data ?? []
  if (items.length === 0) return null

  return (
    <section aria-label={t.title} className="grid gap-1 rounded-md border border-border p-3 text-sm">
      <h2 className="font-medium">{t.title}</h2>
      <ul className="grid gap-1">
        {items.map((pull) => (
          <li key={pull.id} className="flex flex-wrap items-baseline gap-x-2">
            <a href={pull.htmlUrl} target="_blank" rel="noreferrer" className="text-primary underline underline-offset-4">
              {t.by(Number(pull.number), pull.summary.split('\n')[0] ?? '')}
            </a>
            <span className="rounded bg-muted px-1.5 text-xs font-medium">{t.status[pull.status] ?? pull.status}</span>
            <span className="text-xs text-muted-foreground">
              <RelativeTime value={pull.submittedAt} />
            </span>
            {pull.previousPath && (
              <span className="basis-full text-xs text-muted-foreground">
                {t.moved(pull.previousPath, pull.path)}
                {pull.status === 'merged' && pull.path !== path && (
                  <>
                    {' '}
                    <Link to={docRoute(projectKey, pull.path)} className="text-primary underline underline-offset-4">
                      {t.openMoved(pull.path)}
                    </Link>
                  </>
                )}
              </span>
            )}
            {/* Only once the state was read back from GitHub: right after a submit nothing has been asked yet. */}
            {pull.status === 'open' && !pull.checksReadable && Date.parse(pull.statusCheckedAt) > Date.parse(pull.submittedAt) && (
              <span className="basis-full text-xs text-muted-foreground">{t.checksUnreadable}</span>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
