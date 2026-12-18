import { useId, useState, type KeyboardEvent } from 'react'
import { ProblemError } from '../api/problem.ts'
import { Label } from '../components/ui/Label.tsx'
import { useDocsTree, type DocListing } from '../docs/useDocs.ts'
import { messages } from '../i18n/messages.ts'
import { cn } from '../lib/cn.ts'
import { matchingDocs } from './matchingDocs.ts'

/** Options shown at once; typing narrows the rest down. */
const MAX_OPTIONS = 20

/**
 * Picks a doc of the project's docs folder to link (TREK-78): a combobox (WAI-ARIA 1.2 pattern, like the parent
 * picker) over the cached docs tree, filtered as you type. Choosing an option (click or Enter) hands it to `onPick`
 * at once; Escape leaves through `onCancel`.
 */
export function DocPicker({
  projectId,
  excludedPaths,
  disabled = false,
  onPick,
  onCancel,
}: {
  projectId: string
  /** Docs linked already: not offered again. */
  excludedPaths: ReadonlySet<string>
  disabled?: boolean
  onPick: (doc: DocListing) => void
  onCancel: () => void
}) {
  const id = useId()
  const listId = `${id}-list`
  const hintId = `${id}-hint`
  const tree = useDocsTree(projectId)
  const [text, setText] = useState('')
  const [open, setOpen] = useState(true)
  const [active, setActive] = useState(-1)
  const t = messages.docLinks

  const all = tree.data ? matchingDocs(tree.data.files, text, excludedPaths) : []
  const options = all.slice(0, MAX_OPTIONS)
  const notLinked = tree.error instanceof ProblemError && tree.error.problem.status === 404

  function choose(doc: DocListing) {
    setOpen(false)
    setActive(-1)
    onPick(doc)
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) {
        setOpen(true)
        return
      }
      if (options.length === 0) return
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((current) => (current + step + options.length) % options.length)
    } else if (event.key === 'Enter') {
      event.preventDefault()
      const option = open ? options[active] : undefined
      if (option) choose(option)
    } else if (event.key === 'Escape') {
      event.preventDefault()
      if (open && text) {
        setOpen(false)
        setActive(-1)
      } else {
        onCancel()
      }
    }
  }

  if (notLinked) return <p className="text-sm text-muted-foreground">{t.notLinked}</p>

  const emptyMessage = tree.isError
    ? t.docsFailed
    : tree.isPending
      ? t.loadingDocs
      : tree.data.files.length > 0 && tree.data.files.every((file) => excludedPaths.has(file.path))
        ? t.allLinked
        : t.noMatches
  const optionId = (index: number) => `${id}-option-${index}`
  const activeOption = open && active >= 0 ? options[active] : undefined
  // mousedown on the list must not blur the input and close it.
  const keepFocus = (event: { preventDefault: () => void }) => event.preventDefault()

  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{t.pickerLabel}</Label>
      <div className="relative">
        <input
          id={id}
          role="combobox"
          aria-expanded={open && options.length > 0}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={activeOption ? optionId(active) : undefined}
          aria-describedby={hintId}
          autoComplete="off"
          // The picker opens on a click of "Link a doc": the field is where the user goes next.
          autoFocus
          disabled={disabled}
          placeholder={t.pickerPlaceholder}
          className="flex h-9 w-full rounded-md border border-input bg-background px-3 py-1 text-sm shadow-xs outline-none placeholder:text-muted-foreground focus-visible:ring-2 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-50"
          value={text}
          onChange={(event) => {
            setText(event.target.value)
            setOpen(true)
            setActive(-1)
          }}
          onFocus={() => setOpen(true)}
          onClick={() => setOpen(true)}
          onBlur={() => {
            setOpen(false)
            setActive(-1)
          }}
          onKeyDown={onKeyDown}
        />
        <ul
          id={listId}
          role="listbox"
          aria-label={t.pickerLabel}
          hidden={!open || options.length === 0}
          onMouseDown={keepFocus}
          className="absolute z-10 mt-1 max-h-64 w-full overflow-y-auto rounded-md border border-border bg-surface-raised py-1 text-sm shadow-md"
        >
          {options.map((option, index) => (
            <li
              key={option.path}
              id={optionId(index)}
              role="option"
              aria-selected={index === active}
              className={cn('grid cursor-pointer px-3 py-1.5', index === active && 'bg-muted outline-2 -outline-offset-2 outline-ring')}
              onMouseDown={(event) => {
                event.preventDefault()
                choose(option)
              }}
              onMouseEnter={() => setActive(index)}
            >
              <span className="truncate font-medium">{option.title}</span>
              <span className="truncate font-mono text-xs text-muted-foreground">{option.path}</span>
            </li>
          ))}
        </ul>
        {open && (
          <p role="status" className="sr-only">
            {options.length === 0 ? emptyMessage : ''}
          </p>
        )}
        {open && options.length === 0 && (
          <p
            aria-hidden="true"
            onMouseDown={keepFocus}
            className="absolute z-10 mt-1 w-full rounded-md border border-border bg-surface-raised px-3 py-2 text-sm text-muted-foreground shadow-md"
          >
            {emptyMessage}
          </p>
        )}
      </div>
      <p id={hintId} className="text-xs text-muted-foreground">
        {t.pickerHint}
      </p>
    </div>
  )
}
