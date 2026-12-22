import { useId, useMemo, useState, type FormEvent } from 'react'
import { ProblemError } from '../api/problem.ts'
import { Button } from '../components/ui/Button.tsx'
import { Input } from '../components/ui/Input.tsx'
import { Label } from '../components/ui/Label.tsx'
import { messages } from '../i18n/messages.ts'
import { docFolders, moveSuggestions, newDocPath } from './docPaths.ts'
import { useMoveDoc, type DocPullRequest } from './useDocEdits.ts'

interface MoveDocFormProps {
  projectId: string
  /** The docs folder, shown in the hint. */
  docsPath: string
  /** The doc's path inside the docs folder. */
  path: string
  /** The doc's blob SHA when it was opened: the move is refused when it changed since. */
  blobSha: string
  /** Every file in the docs folder: the folders to offer, and the paths that are taken. */
  files: readonly { path: string }[]
  onMoved: (pullRequest: DocPullRequest) => void
  onCancel: () => void
}

/**
 * Renames or moves a doc inside the docs folder (TREK-131): a new path, picked from the doc's name in each folder or
 * typed, and a summary; submitted as a pull request that adds the doc at the new path and deletes it at the old one.
 */
export function MoveDocForm({ projectId, docsPath, path, blobSha, files, onMoved, onCancel }: MoveDocFormProps) {
  const t = messages.docs.move
  const move = useMoveDoc(projectId)
  const [newPath, setNewPath] = useState(path)
  const [summary, setSummary] = useState('')
  const [pathError, setPathError] = useState<string | null>(null)
  const [summaryError, setSummaryError] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const ids = { path: useId(), pathHint: useId(), pathError: useId(), folders: useId(), summary: useId(), summaryHint: useId(), summaryError: useId() }
  const suggestions = useMemo(() => moveSuggestions(path, docFolders(files)), [path, files])

  async function submit(event: FormEvent) {
    event.preventDefault()
    setError(null)
    const target = newDocPath(newPath)
    const pathProblem =
      target === null ? t.invalid : target === path ? t.same : files.some((file) => file.path === target) ? t.exists : null
    const summaryProblem = summary.trim() ? null : t.summaryRequired
    setPathError(pathProblem)
    setSummaryError(summaryProblem)
    if (target === null || pathProblem || summaryProblem) return

    try {
      onMoved(await move.mutateAsync({ path, newPath: target, baseBlobSha: blobSha, summary }))
    } catch (failure) {
      const problem = failure instanceof ProblemError ? failure.problem : null
      if (problem?.status === 409 && problem.reason === 'targetExists') setPathError(t.exists)
      else if (problem?.status === 409 && problem.reason === 'docChanged') setError(t.changed)
      else if (problem?.status === 409 && problem.reason === 'moveOpen' && problem.pullRequest)
        setError(t.alreadyOpen(Number(problem.pullRequest.number)))
      else if (problem?.status === 409 && problem.reason === 'branchMissing') setError(messages.docs.edit.branchMissing)
      else if (problem?.status === 409 && problem.reason === 'submitting') setError(t.alreadySubmitting)
      else if (problem?.status === 400 && (problem.errors?.newPath || problem.errors?.summary)) {
        setPathError(problem.errors.newPath?.[0] ?? null)
        setSummaryError(problem.errors.summary?.[0] ?? null)
      } else setError(problem?.detail ?? messages.common.unexpectedError)
    }
  }

  return (
    <form onSubmit={(event) => void submit(event)} aria-label={t.title(path)} className="grid max-w-xl content-start gap-3">
      <h2 className="font-semibold">{t.title(path)}</h2>
      <div className="grid gap-1">
        <Label htmlFor={ids.path}>{t.path}</Label>
        <Input
          id={ids.path}
          value={newPath}
          onChange={(event) => {
            setNewPath(event.target.value)
            setPathError(null)
          }}
          list={ids.folders}
          readOnly={move.isPending}
          aria-describedby={pathError ? `${ids.pathHint} ${ids.pathError}` : ids.pathHint}
          aria-invalid={pathError ? true : undefined}
          autoFocus
        />
        <datalist id={ids.folders} aria-label={t.folders}>
          {suggestions.map((suggestion) => (
            <option key={suggestion} value={suggestion} />
          ))}
        </datalist>
        <p id={ids.pathHint} className="text-xs text-muted-foreground">
          {t.pathHint(docsPath)}
        </p>
        {pathError && (
          <p id={ids.pathError} className="text-sm text-destructive">
            {pathError}
          </p>
        )}
      </div>
      <div className="grid gap-1">
        <Label htmlFor={ids.summary}>{t.summary}</Label>
        <textarea
          id={ids.summary}
          value={summary}
          onChange={(event) => {
            setSummary(event.target.value)
            setSummaryError(null)
          }}
          readOnly={move.isPending}
          rows={3}
          aria-describedby={summaryError ? `${ids.summaryHint} ${ids.summaryError}` : ids.summaryHint}
          aria-invalid={summaryError ? true : undefined}
          className="w-full rounded-md border border-input bg-surface p-3 text-sm focus-visible:outline-2 focus-visible:outline-ring"
        />
        <p id={ids.summaryHint} className="text-xs text-muted-foreground">
          {t.summaryHint}
        </p>
        {summaryError && (
          <p id={ids.summaryError} className="text-sm text-destructive">
            {summaryError}
          </p>
        )}
      </div>
      <p className="text-sm text-muted-foreground">{t.linksFollow}</p>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      <div className="flex gap-2">
        <Button type="submit" disabled={move.isPending}>
          {move.isPending ? t.submitting : t.submit}
        </Button>
        <Button type="button" variant="outline" onClick={onCancel} disabled={move.isPending}>
          {t.cancel}
        </Button>
      </div>
    </form>
  )
}
