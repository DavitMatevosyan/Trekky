import { Link } from 'react-router'
import { messages } from '../i18n/messages.ts'
import { Button } from '../components/ui/Button.tsx'
import { cn } from '../lib/cn.ts'
import { StatusChip } from '../workItems/StatusChip.tsx'
import { TypeBadge } from '../workItems/TypeBadge.tsx'
import { typeRow } from '../workItems/workItemTypes.ts'
import { useDocWorkItems } from './useDocLinks.ts'

/** The work items linked to a doc (TREK-78), oldest link first, with their type and status as they are now. */
export function DocWorkItems({ projectId, projectKey, path }: { projectId: string; projectKey: string; path: string }) {
  const linked = useDocWorkItems(projectId, path)
  const t = messages.docLinks
  const items = linked.data?.pages.flatMap((page) => page.items) ?? []

  return (
    <section aria-labelledby="doc-work-items-heading" className="grid gap-2">
      <h2 id="doc-work-items-heading" className="text-sm font-semibold">
        {t.linkedItems}
      </h2>
      {linked.isPending ? (
        <p className="text-sm text-muted-foreground">{t.linkedItemsLoading}</p>
      ) : linked.isError ? (
        <p role="alert" className="text-sm">
          {t.linkedItemsFailed}
        </p>
      ) : items.length === 0 && !linked.hasNextPage ? (
        <p className="text-sm text-muted-foreground">{t.noLinkedItems}</p>
      ) : (
        <ul aria-labelledby="doc-work-items-heading" className="divide-y divide-border overflow-hidden rounded-xl border border-border bg-surface text-sm">
          {items.map((item) => (
            <li key={item.linkId}>
              {/* The whole row is one link (one tab stop), like an item's children. */}
              <Link
                to={`/${projectKey}/items/${item.key}`}
                className={cn(
                  'group flex items-center gap-3 px-3 py-2 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring',
                  typeRow(item.type),
                )}
              >
                <span className="font-mono font-semibold underline-offset-4 group-hover:underline">{item.key}</span>
                <TypeBadge type={item.type} compact />
                <span className="flex-1 truncate underline-offset-4 group-hover:underline">{item.title}</span>
                <StatusChip status={item.status} />
              </Link>
            </li>
          ))}
        </ul>
      )}
      {linked.hasNextPage && (
        <Button variant="outline" className="justify-self-start" onClick={() => void linked.fetchNextPage()} disabled={linked.isFetchingNextPage}>
          {t.loadMoreItems}
        </Button>
      )}
    </section>
  )
}
