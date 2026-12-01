import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { ProblemError } from '../api/problem.ts'
import { Button } from '../components/ui/Button.tsx'
import { Label } from '../components/ui/Label.tsx'
import { messages } from '../i18n/messages.ts'
import { cn } from '../lib/cn.ts'
import type { Project } from '../projects/useProjects.ts'
import { DocConflict } from './DocConflict.tsx'
import { DocMarkdown } from './DocMarkdown.tsx'
import type { DocsLocation } from './docPaths.ts'
import {
  useCreateDraft,
  useDiscardDraft,
  useDraft,
  useFetchDraft,
  useMyDrafts,
  useSaveDraft,
  useSubmitDraft,
  type SubmittedDocEdit,
  type VersionedDraft,
} from './useDocEdits.ts'

/** How long the editor waits after the last keystroke before saving the draft. */
export const AUTOSAVE_DELAY_MS = 2000

type SaveState = 'idle' | 'saving' | 'saved' | 'error'

interface DocEditorProps {
  project: Project
  /** The doc's path inside the docs folder. */
  path: string
  location: DocsLocation
  /** The doc as it was opened: its text and blob SHA; `null` for a new doc. */
  base: { content: string; blobSha: string } | null
  onClose: () => void
  onSubmitted: (result: SubmittedDocEdit) => void
  onDiscarded: () => void
}

interface Conflict {
  theirs: string | null
  theirsSha: string | null
}

/**
 * Edits one doc (TREK-76): Markdown on the left, the viewer's own rendering on the right, saved as the user's draft
 * after each pause in typing. Submitting asks for a summary and opens a pull request; when the doc changed on GitHub
 * meanwhile, both versions are shown to merge first. A draft saved from another window always wins over this one's
 * unsaved text, and the user is told.
 */
export function DocEditor({ project, path, location, base, onClose, onSubmitted, onDiscarded }: DocEditorProps) {
  const t = messages.docs.edit
  const projectId = project.id
  const drafts = useMyDrafts(projectId, true)
  const existing = drafts.data?.find((draft) => draft.path === path) ?? null
  const stored = useDraft(projectId, existing?.id ?? null)
  const createDraft = useCreateDraft(projectId)
  const saveDraft = useSaveDraft(projectId)
  const discardDraft = useDiscardDraft(projectId)
  const submitDraft = useSubmitDraft(projectId)
  const fetchDraft = useFetchDraft(projectId)
  // Stable functions (TanStack keeps them across renders), so `save` below is too and its unmount save runs only once.
  const createDraftAsync = createDraft.mutateAsync
  const saveDraftAsync = saveDraft.mutateAsync

  const [ready, setReady] = useState(false)
  const [text, setText] = useState('')
  const [summary, setSummary] = useState('')
  const [saveState, setSaveState] = useState<SaveState>('idle')
  const [notice, setNotice] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [summaryError, setSummaryError] = useState<string | null>(null)
  const [conflict, setConflict] = useState<Conflict | null>(null)
  const [view, setView] = useState<'write' | 'preview'>('write')
  const [confirmingDiscard, setConfirmingDiscard] = useState(false)
  const [submitting, setSubmitting] = useState(false)

  // The latest values for saves started from timers and handlers, which would otherwise see old renders.
  const textRef = useRef('')
  const baseShaRef = useRef<string | null>(null)
  const draftIdRef = useRef<string | null>(null)
  const etagRef = useRef('')
  const dirtyRef = useRef(false)
  /** The text the editor started from, to tell a draft saved elsewhere from this window's own. */
  const startTextRef = useRef('')
  /** Set when a save found a newer draft from another window and showed it instead: a submit then stops. */
  const replacedRef = useRef(false)
  const submittingRef = useRef(false)
  const saving = useRef<Promise<void>>(Promise.resolve())

  // Start from the user's draft of this doc when there is one, otherwise from the doc as opened.
  useEffect(() => {
    if (ready || drafts.isPending) return
    if (existing && stored.isPending) return
    if (existing && stored.data) {
      draftIdRef.current = stored.data.draft.id
      etagRef.current = stored.data.etag
      baseShaRef.current = stored.data.draft.baseBlobSha ?? null
      textRef.current = stored.data.draft.content
      setSaveState('saved')
    } else {
      baseShaRef.current = base?.blobSha ?? null
      textRef.current = base?.content ?? ''
    }
    startTextRef.current = textRef.current
    setText(textRef.current)
    setReady(true)
  }, [ready, drafts.isPending, existing, stored.isPending, stored.data, base])

  /** Shows a draft saved elsewhere instead of this window's text, and says so. */
  const adopt = useCallback(
    (other: VersionedDraft) => {
      draftIdRef.current = other.draft.id
      etagRef.current = other.etag
      baseShaRef.current = other.draft.baseBlobSha ?? null
      textRef.current = other.draft.content
      startTextRef.current = other.draft.content
      dirtyRef.current = false
      replacedRef.current = true
      setText(textRef.current)
      setNotice(t.savedElsewhere)
      setSaveState('saved')
    },
    [t.savedElsewhere],
  )

  /** Writes the draft if it changed; runs one save at a time, in order. */
  const save = useCallback((): Promise<void> => {
    const run = async () => {
      if (!dirtyRef.current) return
      dirtyRef.current = false
      setSaveState('saving')
      const content = textRef.current
      const baseBlobSha = baseShaRef.current
      try {
        if (draftIdRef.current === null) {
          try {
            const created = await createDraftAsync({ path, content, baseBlobSha })
            draftIdRef.current = created.draft.id
            etagRef.current = created.etag
            setSaveState('saved')
            return
          } catch (failure) {
            const draftId = failure instanceof ProblemError && failure.problem.status === 409 ? failure.problem.draftId : undefined
            if (!draftId) throw failure
            // A draft of this doc was started elsewhere (another window, the desktop app): it wins unless it is still
            // where this window started, in which case this window's text goes on top with its real ETag.
            const other = await fetchDraft(draftId)
            if (other.draft.content !== startTextRef.current) {
              adopt(other)
              return
            }
            draftIdRef.current = draftId
            etagRef.current = other.etag
          }
        }
        const saved = await saveDraftAsync({ draftId: draftIdRef.current, etag: etagRef.current, content, baseBlobSha })
        etagRef.current = saved.etag
        setSaveState('saved')
      } catch (failure) {
        if (failure instanceof ProblemError && failure.problem.status === 412 && draftIdRef.current) {
          // Saved in another window since: that version wins, and the user is told.
          try {
            adopt(await fetchDraft(draftIdRef.current))
            return
          } catch {
            // Fall through: report the save as failed and try again later.
          }
        }
        dirtyRef.current = true
        setSaveState('error')
      }
    }
    saving.current = saving.current.then(run, run)
    return saving.current
  }, [createDraftAsync, saveDraftAsync, fetchDraft, adopt, path])

  // Autosave after a pause in typing.
  useEffect(() => {
    if (!ready || !dirtyRef.current) return
    const timer = setTimeout(() => void save(), AUTOSAVE_DELAY_MS)
    return () => clearTimeout(timer)
  }, [text, ready, save])

  // Leaving the editor keeps what was typed.
  useEffect(() => () => void save(), [save])

  // Closing the tab before the next autosave asks first.
  useEffect(() => {
    const warn = (event: BeforeUnloadEvent) => {
      if (!dirtyRef.current) return
      event.preventDefault()
    }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [])

  function change(value: string) {
    textRef.current = value
    dirtyRef.current = true
    setText(value)
    setSaveState('idle')
  }

  async function submit() {
    if (submittingRef.current) return
    setError(null)
    setSummaryError(null)
    setNotice('')
    if (!summary.trim()) {
      setSummaryError(t.summaryRequired)
      return
    }

    // Locked from here: a second click or more typing can't race the submit.
    submittingRef.current = true
    setSubmitting(true)
    replacedRef.current = false
    try {
      dirtyRef.current = dirtyRef.current || draftIdRef.current === null
      await save()
      if (replacedRef.current) return // the user sees the other window's text first; submitting again sends it
      if (dirtyRef.current || draftIdRef.current === null) {
        setError(t.saveFailed)
        return
      }
      const draftId = draftIdRef.current
      try {
        onSubmitted(await submitDraft.mutateAsync({ draftId, summary }))
      } catch (failure) {
        const problem = failure instanceof ProblemError ? failure.problem : null
        if (problem?.status === 409 && problem.reason === 'docChanged') {
          setConflict({ theirs: problem.currentContent ?? null, theirsSha: problem.currentBlobSha ?? null })
        } else if (problem?.status === 409 && problem.reason === 'branchMissing') {
          setError(t.branchMissing)
        } else if (problem?.status === 422) {
          setError(t.nothingChanged)
        } else if (problem?.status === 400 && problem.errors?.summary) {
          setSummaryError(problem.errors.summary[0] ?? null)
        } else {
          setError(problem?.detail ?? problem?.title ?? messages.common.unexpectedError)
        }
        // The submit claimed the draft on the server, which moved its ETag: read it again. Its text is this window's
        // unless another window saved during the submit, and then that one wins, as on any save.
        try {
          const current = await fetchDraft(draftId)
          if (current.draft.content === textRef.current) etagRef.current = current.etag
          else adopt(current)
        } catch {
          // The next save reports any trouble.
        }
      }
    } finally {
      submittingRef.current = false
      setSubmitting(false)
    }
  }

  async function finishMerge() {
    if (!conflict) return
    baseShaRef.current = conflict.theirsSha
    dirtyRef.current = true
    await save()
    setConflict(null)
  }

  async function discard() {
    setConfirmingDiscard(false)
    // A first save still under way would otherwise create the draft after it was "discarded".
    dirtyRef.current = false
    await saving.current
    if (draftIdRef.current !== null) {
      await discardDraft.mutateAsync(draftIdRef.current)
    }
    onDiscarded()
  }

  const ids = { text: useId(), summary: useId(), summaryHint: useId(), summaryError: useId() }
  if (!ready) return <p className="text-muted-foreground">{t.loadingDraft}</p>

  const status = { idle: t.notSaved, saving: t.saving, saved: t.saved, error: t.saveFailed }[saveState]
  return (
    <section aria-label={base ? t.editing(path) : t.creating(path)} className="grid min-w-0 content-start gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold">{base ? t.editing(path) : t.creating(path)}</h2>
        <p role="status" className={cn('text-sm', saveState === 'error' ? 'text-destructive' : 'text-muted-foreground')}>
          {status}
        </p>
      </div>

      {notice && (
        <p role="status" className="rounded-md border border-border bg-muted px-3 py-2 text-sm">
          {notice}
        </p>
      )}

      {conflict && (
        <DocConflict
          theirs={conflict.theirs}
          mine={text}
          busy={saveState === 'saving' || submitting}
          onUseTheirs={() => change(conflict.theirs ?? '')}
          onDone={() => void finishMerge()}
        />
      )}

      {/* On narrow screens one pane shows at a time; two toggle buttons pick which. */}
      <div role="group" aria-label={t.views} className="flex gap-1 md:hidden">
        {(['write', 'preview'] as const).map((pane) => (
          <button
            key={pane}
            type="button"
            aria-pressed={view === pane}
            onClick={() => setView(pane)}
            className={cn('rounded-md px-3 py-1 text-sm font-medium', view === pane ? 'bg-muted text-foreground' : 'text-muted-foreground')}
          >
            {pane === 'write' ? t.write : t.preview}
          </button>
        ))}
      </div>

      <div className="grid gap-4 md:grid-cols-2">
        <div className={cn('grid content-start gap-1', view !== 'write' && 'hidden md:grid')}>
          <Label htmlFor={ids.text}>{t.text}</Label>
          <textarea
            id={ids.text}
            value={text}
            onChange={(event) => change(event.target.value)}
            readOnly={submitting}
            spellCheck
            className="min-h-96 w-full resize-y rounded-md border border-input bg-surface p-3 font-mono text-sm leading-6 focus-visible:outline-2 focus-visible:outline-ring"
          />
        </div>
        <div
          aria-label={t.preview}
          role="region"
          className={cn('min-w-0 rounded-md border border-border p-4', view !== 'preview' && 'hidden md:block')}
        >
          {text.trim() ? (
            <DocMarkdown projectId={projectId} projectKey={project.key} docPath={path} location={location}>
              {text}
            </DocMarkdown>
          ) : (
            <p className="text-sm text-muted-foreground">{t.previewEmpty}</p>
          )}
        </div>
      </div>

      <div className="grid gap-1">
        <Label htmlFor={ids.summary}>{t.summary}</Label>
        <textarea
          id={ids.summary}
          value={summary}
          onChange={(event) => setSummary(event.target.value)}
          readOnly={submitting}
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

      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}

      <div className="flex flex-wrap items-center gap-2">
        <Button onClick={() => void submit()} disabled={submitting || conflict !== null}>
          {submitting ? t.submitting : t.submit}
        </Button>
        <Button variant="outline" onClick={onClose} disabled={submitting}>
          {t.close}
        </Button>
        {confirmingDiscard ? (
          <span className="flex flex-wrap items-center gap-2 text-sm">
            {t.confirmDiscard}
            <Button variant="outline" size="sm" onClick={() => void discard()} disabled={discardDraft.isPending}>
              {t.discard}
            </Button>
            <Button variant="outline" size="sm" onClick={() => setConfirmingDiscard(false)}>
              {messages.docs.newDoc.cancel}
            </Button>
          </span>
        ) : (
          <Button variant="outline" onClick={() => setConfirmingDiscard(true)} disabled={submitting}>
            {t.discard}
          </Button>
        )}
      </div>
    </section>
  )
}
