import { useEffect, useMemo, useState } from 'react'
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router'
import { ProblemError } from '../api/problem.ts'
import { usePermissions } from '../auth/usePermissions.ts'
import { RelativeTime } from '../components/RelativeTime.tsx'
import { Button } from '../components/ui/Button.tsx'
import { findAnchor } from '../docs/anchors.ts'
import { DocEditor } from '../docs/DocEditor.tsx'
import { DocMarkdown } from '../docs/DocMarkdown.tsx'
import { DocPullRequests } from '../docs/DocPullRequests.tsx'
import { buildDocTree, defaultDoc, docRoute, type DocsLocation } from '../docs/docPaths.ts'
import { DocsSearch } from '../docs/DocsSearch.tsx'
import { DocsTreeNav } from '../docs/DocsTreeNav.tsx'
import { MoveDocForm } from '../docs/MoveDocForm.tsx'
import { MyDrafts } from '../docs/MyDrafts.tsx'
import { NewDocForm } from '../docs/NewDocForm.tsx'
import { useDoc, useDocsTree, useRefreshDocs, type DocCommit } from '../docs/useDocs.ts'
import { messages } from '../i18n/messages.ts'
import { DocWorkItems } from '../links/DocWorkItems.tsx'
import { ProjectHeader } from '../projects/ProjectHeader.tsx'
import { ProjectLoader } from '../projects/ProjectLoader.tsx'
import type { Project } from '../projects/useProjects.ts'

function statusOf(error: Error): number | null {
  return error instanceof ProblemError ? (error.problem.status ?? null) : null
}

/** Why the docs cannot be shown, from the API's answer (TREK-75). */
function DocsUnavailable({ error, projectKey }: { error: Error; projectKey: string }) {
  const can = usePermissions()
  switch (statusOf(error)) {
    case 404:
      return (
        <div className="grid gap-2">
          <p>{messages.docs.notLinked}</p>
          {can.manageProjects ? (
            <Link to={`/${projectKey}/settings`} className="text-primary underline underline-offset-4">
              {messages.docs.linkInSettings}
            </Link>
          ) : (
            <p className="text-sm text-muted-foreground">{messages.docs.askAdmin}</p>
          )}
        </div>
      )
    case 503:
      return <p role="alert">{messages.docs.notConfigured}</p>
    case 409:
      return <p role="alert">{messages.docs.installationGone}</p>
    case 502:
      return <p role="alert">{messages.docs.unavailable}</p>
    default:
      return <p role="alert">{messages.common.unexpectedError}</p>
  }
}

function LastChange({ commit, folder = false }: { commit: DocCommit; folder?: boolean }) {
  return (
    <p className="text-sm text-muted-foreground">
      {folder ? messages.docs.lastFolderChange(commit.author) : messages.docs.lastChange(commit.author)}{' '}
      <a href={commit.htmlUrl} className="underline underline-offset-4" title={commit.message} target="_blank" rel="noreferrer">
        <RelativeTime value={commit.committedAt} />
      </a>
    </p>
  )
}

function Breadcrumb({ projectKey, path }: { projectKey: string; path: string }) {
  const segments = path.split('/')
  return (
    <nav aria-label={messages.docs.breadcrumb}>
      <ol className="flex flex-wrap items-center gap-1 text-sm text-muted-foreground">
        <li>
          <Link to={`/${projectKey}/docs`} className="underline-offset-4 hover:underline">
            {messages.docs.tab}
          </Link>
        </li>
        {segments.map((segment, index) => (
          <li key={index} className="flex items-center gap-1">
            <span aria-hidden="true">/</span>
            <span aria-current={index === segments.length - 1 ? 'page' : undefined} className={index === segments.length - 1 ? 'text-foreground' : undefined}>
              {segment}
            </span>
          </li>
        ))}
      </ol>
    </nav>
  )
}

/** One doc: breadcrumb, last change, a link to GitHub, its pull requests, and its rendered Markdown. */
function DocView({ project, path, location }: { project: Project; path: string; location: DocsLocation }) {
  const can = usePermissions()
  const doc = useDoc(project.id, path)
  const { hash } = useLocation()

  // A link to a heading (#install) scrolls to it once the doc is drawn.
  useEffect(() => {
    if (!doc.data || !hash) return
    findAnchor(hash)?.scrollIntoView()
  }, [doc.data, hash])

  if (doc.isPending) return <p className="text-muted-foreground">{messages.docs.loadingDoc}</p>
  if (doc.isError) {
    const status = statusOf(doc.error)
    if (status === 404)
      // A doc moved through Trekky shows its move here, and reading it is how Trekky sees the move merged (TREK-131).
      return (
        <div className="grid content-start gap-4">
          <p role="alert">{messages.docs.docNotFound}</p>
          <DocPullRequests projectId={project.id} projectKey={project.key} path={path} />
        </div>
      )
    if (status === 400) return <p role="alert">{messages.docs.badPath}</p>
    return <DocsUnavailable error={doc.error} projectKey={project.key} />
  }

  const data = doc.data
  return (
    <article className="grid min-w-0 content-start gap-4">
      <div className="grid gap-1">
        <Breadcrumb projectKey={project.key} path={data.path} />
        <div className="flex flex-wrap items-center justify-between gap-2">
          {data.lastCommit ? <LastChange commit={data.lastCommit} /> : <span />}
          <div className="flex items-center gap-3">
            <a href={data.htmlUrl} target="_blank" rel="noreferrer" className="text-sm text-primary underline underline-offset-4">
              {messages.docs.openOnGitHub}
            </a>
            {can.editWork && !data.tooLarge && (
              <Link to={`${docRoute(project.key, data.path)}?edit`} className="rounded-md border border-input px-3 py-1 text-sm font-medium hover:bg-muted">
                {messages.docs.edit.edit}
              </Link>
            )}
            {can.editWork && (
              <Link to={`${docRoute(project.key, data.path)}?move`} className="rounded-md border border-input px-3 py-1 text-sm font-medium hover:bg-muted">
                {messages.docs.move.move}
              </Link>
            )}
          </div>
        </div>
      </div>
      <DocPullRequests projectId={project.id} projectKey={project.key} path={data.path} />
      <DocWorkItems projectId={project.id} projectKey={project.key} path={data.path} />
      {data.stale && (
        <p role="status" className="rounded-md border border-border bg-muted px-3 py-2 text-sm">
          {messages.docs.stale}
        </p>
      )}
      {data.tooLarge || data.content === null ? (
        <p>{messages.docs.tooLarge}</p>
      ) : (
        <DocMarkdown projectId={project.id} projectKey={project.key} docPath={data.path} location={location}>
          {data.content}
        </DocMarkdown>
      )}
    </article>
  )
}

interface DocEditModeProps {
  project: Project
  path: string
  location: DocsLocation
  /** The doc isn't in the folder yet: a new one. */
  isNew: boolean
  onDone: (announcement: string, path: string | null) => void
}

/** The editor for a doc, starting from the doc as it is on GitHub, or from nothing for a new one (TREK-76). */
function DocEditMode({ project, path, location, isNew, onDone }: DocEditModeProps) {
  const can = usePermissions()
  const doc = useDoc(project.id, isNew ? null : path)
  const t = messages.docs.edit

  if (!can.editWork) return <p role="alert">{t.readOnly}</p>
  if (!isNew) {
    if (doc.isPending) return <p className="text-muted-foreground">{messages.docs.loadingDoc}</p>
    // A failed background refetch keeps the editor open on the copy it has.
    if (doc.isError && !doc.data) return <DocsUnavailable error={doc.error} projectKey={project.key} />
    if (!doc.data || doc.data.tooLarge || doc.data.content === null) return <p role="alert">{t.tooLarge}</p>
  }

  const base = !isNew && doc.data?.content != null ? { content: doc.data.content, blobSha: doc.data.blobSha } : null
  return (
    <DocEditor
      project={project}
      path={path}
      location={location}
      base={base}
      onClose={() => onDone('', isNew ? null : path)}
      onDiscarded={() => onDone(t.discarded, isNew ? null : path)}
      onSubmitted={(result) =>
        onDone(
          result.draftKept
            ? `${t.submitted(Number(result.pullRequest.number))} ${t.draftKept}`
            : t.submitted(Number(result.pullRequest.number)),
          isNew ? null : path,
        )
      }
    />
  )
}

interface DocMoveModeProps {
  project: Project
  path: string
  docsPath: string
  files: readonly { path: string }[]
  onDone: (announcement: string) => void
}

/** Moving a doc (TREK-131), starting from the doc's blob SHA as it is opened now. */
function DocMoveMode({ project, path, docsPath, files, onDone }: DocMoveModeProps) {
  const can = usePermissions()
  const doc = useDoc(project.id, path)

  if (!can.editWork) return <p role="alert">{messages.docs.edit.readOnly}</p>
  if (doc.isPending) return <p className="text-muted-foreground">{messages.docs.loadingDoc}</p>
  if (doc.isError && !doc.data) {
    return statusOf(doc.error) === 404 ? <p role="alert">{messages.docs.docNotFound}</p> : <DocsUnavailable error={doc.error} projectKey={project.key} />
  }

  return (
    <MoveDocForm
      projectId={project.id}
      docsPath={docsPath}
      path={path}
      blobSha={doc.data.blobSha}
      files={files}
      onMoved={(pullRequest) => onDone(messages.docs.move.submitted(Number(pullRequest.number)))}
      onCancel={() => onDone('')}
    />
  )
}

function DocsView({ project, path }: { project: Project; path: string | null }) {
  const can = usePermissions()
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const editing = searchParams.has('edit')
  const creating = searchParams.has('new')
  const moving = searchParams.has('move')
  const tree = useDocsTree(project.id)
  const refresh = useRefreshDocs(project.id)
  const [announcement, setAnnouncement] = useState('')
  // A message about the last edit (submitted, discarded) goes once the next edit or new doc starts.
  useEffect(() => {
    if (editing || creating || moving) setAnnouncement('')
  }, [editing, creating, moving])
  const files = tree.data?.files
  const nodes = useMemo(() => buildDocTree(files ?? []), [files])
  const location = useMemo<DocsLocation | null>(
    () => (tree.data ? { repository: tree.data.repository, branch: tree.data.branch, docsPath: tree.data.docsPath } : null),
    [tree.data],
  )

  const action = tree.data && (
    <Button
      variant="outline"
      onClick={() => {
        setAnnouncement('')
        refresh.mutate(undefined, { onSuccess: () => setAnnouncement(messages.docs.refreshed) })
      }}
      disabled={refresh.isPending}
    >
      {refresh.isPending ? messages.docs.refreshing : messages.docs.refresh}
    </Button>
  )

  let body
  if (tree.isPending) {
    body = <p className="text-muted-foreground">{messages.docs.loading}</p>
  } else if (tree.isError) {
    body = <DocsUnavailable error={tree.error} projectKey={project.key} />
  } else {
    const data = tree.data
    const current = path ?? defaultDoc(data.files)
    body = (
      <div className="grid gap-4">
        <div className="flex flex-wrap items-center justify-between gap-2 text-sm text-muted-foreground">
          <span>{messages.docs.source(data.repository, data.branch, data.docsPath)}</span>
          <a href={data.htmlUrl} target="_blank" rel="noreferrer" className="text-primary underline underline-offset-4">
            {messages.docs.openOnGitHub}
          </a>
        </div>
        {data.stale && (
          <p role="status" className="rounded-md border border-border bg-muted px-3 py-2 text-sm">
            {messages.docs.stale}
          </p>
        )}
        {refresh.isError && <DocsUnavailable error={refresh.error} projectKey={project.key} />}
        {data.folderMissing ? (
          <p role="alert">{messages.docs.folderMissing}</p>
        ) : (
          <div className="grid gap-6 md:grid-cols-[16rem_minmax(0,1fr)]">
            <aside className="grid content-start gap-4">
              {can.editWork && (
                <Link to={`/${project.key}/docs?new`} className="justify-self-start rounded-md border border-input px-3 py-1 text-sm font-medium hover:bg-muted">
                  {messages.docs.edit.newDoc}
                </Link>
              )}
              <DocsSearch projectId={project.id} projectKey={project.key} />
              {can.editWork && <MyDrafts projectId={project.id} projectKey={project.key} />}
              {data.files.length === 0 ? (
                <p className="text-sm text-muted-foreground">{messages.docs.empty}</p>
              ) : (
                <DocsTreeNav projectKey={project.key} nodes={nodes} current={current} />
              )}
              {data.truncated && <p className="text-xs text-muted-foreground">{messages.docs.truncated}</p>}
              {data.lastCommit && <LastChange commit={data.lastCommit} folder />}
            </aside>
            {creating && can.editWork && location ? (
              <NewDocForm
                docsPath={data.docsPath}
                existing={data.files.map((file) => file.path)}
                onStart={(newPath) => void navigate(`${docRoute(project.key, newPath)}?edit`)}
                onCancel={() => void navigate(`/${project.key}/docs`)}
              />
            ) : moving && path && can.editWork ? (
              <DocMoveMode
                key={path}
                project={project}
                path={path}
                docsPath={data.docsPath}
                files={data.files}
                onDone={(message) => {
                  setAnnouncement(message)
                  void navigate(docRoute(project.key, path))
                }}
              />
            ) : editing && path && location ? (
              <DocEditMode
                key={path}
                project={project}
                path={path}
                location={location}
                isNew={!data.files.some((file) => file.path === path)}
                onDone={(message, back) => {
                  setAnnouncement(message)
                  void navigate(back ? docRoute(project.key, back) : `/${project.key}/docs`)
                }}
              />
            ) : current && location ? (
              <DocView key={current} project={project} path={current} location={location} />
            ) : (
              data.files.length > 0 && (
                <p className="text-muted-foreground">
                  {messages.docs.chooseDoc}{' '}
                  {data.files[0] && (
                    <Link to={docRoute(project.key, data.files[0].path)} className="text-primary underline underline-offset-4">
                      {data.files[0].title}
                    </Link>
                  )}
                </p>
              )
            )}
          </div>
        )}
      </div>
    )
  }

  return (
    <section className="grid gap-6">
      <ProjectHeader projectKey={project.key} projectName={project.name} action={action} />
      <p role="status" className={announcement ? 'rounded-md border border-border bg-muted px-3 py-2 text-sm' : 'sr-only'}>
        {announcement}
      </p>
      {body}
    </section>
  )
}

/** A project's docs from its GitHub repository (TREK-75): /TREK/docs and /TREK/docs/guide/setup.md. */
export function DocsPage() {
  const { projectKey = '', '*': splat = '' } = useParams()
  return (
    <ProjectLoader projectKey={projectKey}>
      {(project) => <DocsView key={project.id} project={project} path={splat || null} />}
    </ProjectLoader>
  )
}
