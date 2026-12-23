import { messages } from '../i18n/messages.ts'
import { usePlatform } from '../platform/PlatformContext.ts'
import { useWorkItemPullRequests } from './useGitHub.ts'

const t = messages.workItemPullRequests

/**
 * The pull requests whose branch or title names the item (TREK-79), with their state on GitHub. Shown only once there
 * is one, so projects without GitHub see nothing extra.
 */
export function WorkItemPullRequests({ workItemId, updatedAt }: { workItemId: string; updatedAt: string }) {
  const { links } = usePlatform()
  const pullRequests = useWorkItemPullRequests(workItemId, updatedAt)
  const items = pullRequests.data ?? []

  if (pullRequests.isError) {
    return (
      <p role="alert" className="text-sm">
        {t.loadFailed}
      </p>
    )
  }

  if (items.length === 0) return null

  return (
    <section aria-labelledby="pull-requests-heading" className="grid gap-2">
      <h2 id="pull-requests-heading" className="font-semibold">
        {t.title}
      </h2>
      <ul aria-labelledby="pull-requests-heading" className="divide-y divide-border overflow-hidden rounded-xl border border-border bg-surface text-sm">
        {items.map((pr) => (
          <li key={`${pr.repository}#${pr.number}`} className="flex items-center gap-3 px-3 py-2">
            <div className="grid min-w-0 flex-1">
              <a
                href={pr.url.startsWith('https://') ? pr.url : undefined}
                target="_blank"
                rel="noreferrer"
                className="group flex min-w-0 gap-2 underline-offset-4"
                onClick={(event) => {
                  if (pr.url.startsWith('https://') && links.open(pr.url)) event.preventDefault()
                }}
              >
                <span className="font-mono text-muted-foreground">{t.number(Number(pr.number))}</span>
                <span className="truncate font-medium group-hover:underline">{pr.title}</span>
              </a>
              <span className="truncate font-mono text-xs text-muted-foreground">
                {pr.repository} · {t.branches(pr.headBranch, pr.baseBranch)}
              </span>
            </div>
            <span className="rounded-full border border-border bg-muted px-2 py-0.5 text-xs font-medium whitespace-nowrap">
              {t.state[pr.state] ?? pr.state}
            </span>
          </li>
        ))}
      </ul>
    </section>
  )
}
