import { diffLines } from 'diff'
import { useMemo } from 'react'
import { Button } from '../components/ui/Button.tsx'
import { messages } from '../i18n/messages.ts'
import { cn } from '../lib/cn.ts'

interface DocConflictProps {
  /** The doc's text on GitHub now; `null` when it was deleted. */
  theirs: string | null
  /** The draft's text as it stands in the editor. */
  mine: string
  onUseTheirs: () => void
  onDone: () => void
  busy: boolean
}

/**
 * Both versions of a doc that changed on GitHub while it was being edited (TREK-76): theirs as it stands, and the
 * lines that differ between theirs and the editor's text. The user merges in the editor next to it, then confirms.
 */
export function DocConflict({ theirs, mine, onUseTheirs, onDone, busy }: DocConflictProps) {
  const t = messages.docs.edit.conflict
  const parts = useMemo(() => (theirs === null ? [] : diffLines(theirs, mine)), [theirs, mine])

  return (
    <section aria-labelledby="doc-conflict-title" className="grid gap-3 rounded-md border border-destructive p-4">
      <h2 id="doc-conflict-title" className="font-semibold">
        {t.title}
      </h2>
      {/* Only the explanation is announced, not both versions of the doc. */}
      <p role="alert" className="text-sm">
        {theirs === null ? t.deleted : t.intro}
      </p>
      {theirs !== null && (
        <div className="grid gap-3 md:grid-cols-2">
          <figure className="grid min-w-0 content-start gap-1">
            <figcaption className="text-sm font-medium">{t.theirs}</figcaption>
            <pre className="max-h-80 overflow-auto rounded-md bg-muted p-3 font-mono text-xs">{theirs}</pre>
          </figure>
          <figure className="grid min-w-0 content-start gap-1">
            <figcaption className="text-sm font-medium">{t.diff}</figcaption>
            <pre className="max-h-80 overflow-auto rounded-md bg-muted p-3 font-mono text-xs">
              {parts.map((part, index) => (
                <span
                  key={index}
                  className={cn(
                    'block whitespace-pre-wrap',
                    part.added && 'bg-accent text-accent-foreground',
                    // Contrast-tested pairs only (ADR-0025): accent-foreground on accent, muted-foreground on muted.
                    part.removed && 'text-muted-foreground line-through',
                  )}
                >
                  {part.added && <span className="sr-only">{t.added}: </span>}
                  {part.removed && <span className="sr-only">{t.removed}: </span>}
                  {part.value}
                </span>
              ))}
            </pre>
          </figure>
        </div>
      )}
      <div className="flex flex-wrap gap-2">
        {theirs !== null && (
          <Button variant="outline" onClick={onUseTheirs} disabled={busy}>
            {t.useTheirs}
          </Button>
        )}
        <Button onClick={onDone} disabled={busy}>
          {t.done}
        </Button>
      </div>
    </section>
  )
}
