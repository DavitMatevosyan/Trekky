import { useId } from 'react'
import { RelativeTime } from '../components/RelativeTime.tsx'
import { Button } from '../components/ui/Button.tsx'
import { messages } from '../i18n/messages.ts'
import { useWebhookDeliveries, type WebhookDelivery } from './useGitHub.ts'

const t = messages.github.deliveries

function what(delivery: WebhookDelivery): string {
  return delivery.pullRequest !== null && delivery.pullRequest !== undefined
    ? t.pullRequest(Number(delivery.pullRequest), delivery.action)
    : t.branchCreated(delivery.branch)
}

/**
 * The webhooks GitHub sent and what Trekky did with each (TREK-79), newest first, for Admins and Owners: the place to
 * see why a work item did or did not follow its pull request.
 */
export function WebhookDeliveries() {
  const headingId = useId()
  const deliveries = useWebhookDeliveries()
  const items = deliveries.data?.pages.flatMap((page) => page.items) ?? []

  return (
    <div className="grid gap-2">
      <div className="grid gap-1">
        <h3 id={headingId} className="text-sm font-medium">
          {t.title}
        </h3>
        <p className="text-sm text-muted-foreground">{t.intro}</p>
      </div>

      {deliveries.isPending && <p className="text-sm text-muted-foreground">{t.loading}</p>}
      {deliveries.isError && (
        <p role="alert" className="text-sm">
          {t.loadFailed}
        </p>
      )}
      {deliveries.isSuccess && items.length === 0 && <p className="text-sm text-muted-foreground">{t.empty}</p>}

      {items.length > 0 && (
        <ul aria-labelledby={headingId} className="divide-y divide-border rounded-md border border-border text-sm">
          {items.map((delivery) => (
            <li key={delivery.id} className="grid gap-1 px-3 py-2">
              <div className="flex flex-wrap items-baseline justify-between gap-x-4">
                <span className="min-w-0 break-words">
                  <span className="font-medium">{what(delivery)}</span>{' '}
                  <span className="font-mono text-xs text-muted-foreground">{delivery.repository}</span>
                </span>
                <span className="whitespace-nowrap text-xs text-muted-foreground">
                  <RelativeTime value={delivery.receivedAt} />
                </span>
              </div>
              <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
                <span className="rounded-full border border-border bg-muted px-2 py-0.5 text-xs font-medium whitespace-nowrap">
                  {t.status[delivery.status] ?? delivery.status}
                </span>
                {delivery.workItemKey && <span className="font-mono text-xs">{delivery.workItemKey}</span>}
                {delivery.detail && <span className="min-w-0 break-words text-xs text-muted-foreground">{delivery.detail}</span>}
                {Number(delivery.attempts) > 0 && <span className="text-xs text-muted-foreground">({t.attempts(Number(delivery.attempts))})</span>}
              </div>
            </li>
          ))}
        </ul>
      )}

      {deliveries.isFetchNextPageError && (
        <p role="alert" className="text-sm">
          {t.loadFailed}
        </p>
      )}
      {deliveries.hasNextPage && (
        <Button variant="outline" size="sm" className="justify-self-start" onClick={() => void deliveries.fetchNextPage()} disabled={deliveries.isFetchingNextPage}>
          {t.loadMore}
        </Button>
      )}
    </div>
  )
}
