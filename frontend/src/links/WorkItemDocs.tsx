import { useRef, useState } from 'react'
import { Link } from 'react-router'
import { usePermissions } from '../auth/usePermissions.ts'
import { Button } from '../components/ui/Button.tsx'
import { docRoute } from '../docs/docPaths.ts'
import { messages } from '../i18n/messages.ts'
import { DocPicker } from './DocPicker.tsx'
import { useLinkDoc, useUnlinkDoc, useWorkItemDocLinks, type DocLink } from './useDocLinks.ts'

/** A link's name in messages: the doc's title when Trekky knows it, else its path. */
function docName(link: Pick<DocLink, 'title' | 'path'>): string {
  return link.title ?? link.path
}

/**
 * The docs linked to a work item (TREK-78): each opens in the project's docs, a doc gone from GitHub shows as missing,
 * and Members link more with a picker or remove one. `onChanged` gets what to announce and the time of the change's
 * history event, so the page announces it and the history waits for it (like comments).
 */
export function WorkItemDocs({
  workItemId,
  projectId,
  projectKey,
  onChanged,
}: {
  workItemId: string
  projectId: string
  projectKey: string
  onChanged: (message: string, at: string) => void
}) {
  const can = usePermissions()
  const links = useWorkItemDocLinks(workItemId)
  const link = useLinkDoc(workItemId, projectId)
  const unlink = useUnlinkDoc(workItemId, projectId)
  const [picking, setPicking] = useState(false)
  const linkButton = useRef<HTMLButtonElement>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const t = messages.docLinks

  function closePicker() {
    setPicking(false)
    link.reset()
    requestAnimationFrame(() => linkButton.current?.focus())
  }

  const items = links.data?.items ?? []
  const linkedPaths = new Set(items.map((item) => item.path))

  return (
    <section aria-labelledby="doc-links-heading" className="grid gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="doc-links-heading" ref={heading} tabIndex={-1} className="font-semibold outline-none">
          {t.title}
        </h2>
        {can.editWork && !picking && (
          <Button
            ref={linkButton}
            variant="outline"
            size="sm"
            onClick={() => {
              unlink.reset()
              setPicking(true)
            }}
          >
            {t.link}
          </Button>
        )}
      </div>

      {can.editWork && picking && (
        <div className="grid gap-2 rounded-xl border border-border bg-surface p-3">
          <DocPicker
            projectId={projectId}
            excludedPaths={linkedPaths}
            disabled={link.isPending}
            onCancel={closePicker}
            onPick={(doc) =>
              link.mutate(doc.path, {
                onSuccess: (created) => {
                  onChanged(t.linked(docName(created)), created.createdAt)
                  closePicker()
                },
              })
            }
          />
          <div className="flex items-center gap-3">
            <Button variant="ghost" size="sm" onClick={closePicker}>
              {t.cancel}
            </Button>
            {link.isPending && <span className="text-sm text-muted-foreground">{t.linking}</span>}
          </div>
          {link.isError && (
            <p role="alert" className="text-sm text-destructive">
              {t.linkFailed}
            </p>
          )}
        </div>
      )}

      {unlink.isError && (
        <p role="alert" className="text-sm text-destructive">
          {t.removeFailed}
        </p>
      )}

      {links.isPending ? (
        <p className="text-sm text-muted-foreground">{t.loading}</p>
      ) : links.isError ? (
        <p role="alert" className="text-sm">
          {t.loadFailed}
        </p>
      ) : items.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t.empty}</p>
      ) : (
        <ul aria-labelledby="doc-links-heading" className="divide-y divide-border overflow-hidden rounded-xl border border-border bg-surface text-sm">
          {items.map((item) => (
            <li key={item.id} className="flex items-center gap-3 px-3 py-2">
              <div className="grid min-w-0 flex-1">
                {item.state === 'missing' ? (
                  <span className="truncate font-mono">{item.path}</span>
                ) : (
                  <Link to={docRoute(projectKey, item.path)} className="group grid min-w-0 underline-offset-4">
                    <span className="truncate font-medium group-hover:underline">{docName(item)}</span>
                    {item.title !== null && <span className="truncate font-mono text-xs text-muted-foreground">{item.path}</span>}
                  </Link>
                )}
                {item.state !== 'ok' && (
                  <span className="text-xs text-muted-foreground">{item.state === 'missing' ? t.missingHint : t.unknownHint}</span>
                )}
              </div>
              {item.state !== 'ok' && (
                <span className="rounded-full border border-border bg-muted px-2 py-0.5 text-xs font-medium whitespace-nowrap">
                  {item.state === 'missing' ? t.missing : t.unknown}
                </span>
              )}
              {can.editWork && (
                <Button
                  variant="ghost"
                  size="sm"
                  aria-label={t.remove(docName(item))}
                  disabled={unlink.isPending && unlink.variables === item.id}
                  onClick={() =>
                    unlink.mutate(item.id, {
                      onSuccess: (removed) => {
                        onChanged(t.removed(docName(item)), removed.removedAt)
                        // The button goes with its row: keep keyboard users in the section (WCAG 2.4.3).
                        heading.current?.focus()
                      },
                    })
                  }
                >
                  <span aria-hidden="true">×</span>
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
