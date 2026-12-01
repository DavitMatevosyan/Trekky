import { useId, useState, type FormEvent } from 'react'
import { Button } from '../components/ui/Button.tsx'
import { Input } from '../components/ui/Input.tsx'
import { Label } from '../components/ui/Label.tsx'
import { messages } from '../i18n/messages.ts'
import { newDocPath } from './docPaths.ts'

interface NewDocFormProps {
  /** The docs folder, shown in the hint. */
  docsPath: string
  existing: readonly string[]
  onStart: (path: string) => void
  onCancel: () => void
}

/** Picks the path of a new doc inside the docs folder (TREK-76). */
export function NewDocForm({ docsPath, existing, onStart, onCancel }: NewDocFormProps) {
  const t = messages.docs.newDoc
  const [value, setValue] = useState('')
  const [error, setError] = useState<string | null>(null)
  const ids = { path: useId(), hint: useId(), error: useId() }

  function submit(event: FormEvent) {
    event.preventDefault()
    const path = newDocPath(value)
    if (path === null) return setError(t.invalid)
    if (existing.includes(path)) return setError(t.exists)
    onStart(path)
  }

  return (
    <form onSubmit={submit} aria-label={t.title} className="grid max-w-xl content-start gap-3">
      <h2 className="font-semibold">{t.title}</h2>
      <div className="grid gap-1">
        <Label htmlFor={ids.path}>{t.path}</Label>
        <Input
          id={ids.path}
          value={value}
          onChange={(event) => {
            setValue(event.target.value)
            setError(null)
          }}
          placeholder="guide/setup.md"
          aria-describedby={error ? `${ids.hint} ${ids.error}` : ids.hint}
          aria-invalid={error ? true : undefined}
          autoFocus
        />
        <p id={ids.hint} className="text-xs text-muted-foreground">
          {t.pathHint(docsPath)}
        </p>
        {error && (
          <p id={ids.error} className="text-sm text-destructive">
            {error}
          </p>
        )}
      </div>
      <div className="flex gap-2">
        <Button type="submit">{t.start}</Button>
        <Button type="button" variant="outline" onClick={onCancel}>
          {t.cancel}
        </Button>
      </div>
    </form>
  )
}
