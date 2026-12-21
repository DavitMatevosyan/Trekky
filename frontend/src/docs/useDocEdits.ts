import { useCallback } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '../api/schema.d.ts'
import { asProblem, ProblemError } from '../api/problem.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { docsQueryKey } from './useDocs.ts'

export type DocDraft = components['schemas']['DocDraftView']
export type DocDraftSummary = components['schemas']['DocDraftSummary']
export type DocPullRequest = components['schemas']['DocPullRequest']
export type SubmittedDocEdit = components['schemas']['SubmittedDocEdit']

/** A draft with the ETag to send back in If-Match when saving it. */
export interface VersionedDraft {
  draft: DocDraft
  etag: string
}

const draftsKey = (projectId: string) => [...docsQueryKey(projectId), 'drafts'] as const
const pullRequestsKey = (projectId: string, path: string) => [...docsQueryKey(projectId), 'pull-requests', path] as const

function versioned(draft: DocDraft | undefined, response: Response, error: unknown): VersionedDraft {
  if (!draft) throw new ProblemError(asProblem(error))
  return { draft, etag: response.headers.get('ETag') ?? '' }
}

/** The signed-in user's drafts in the project (TREK-76); off for readers, who can't edit. */
export function useMyDrafts(projectId: string, enabled: boolean) {
  const { api } = useAuth()
  return useQuery({
    queryKey: draftsKey(projectId),
    enabled,
    queryFn: async () => {
      const { data, error } = await api.GET('/api/v1/projects/{projectId}/docs/drafts', { params: { path: { projectId } } })
      if (!data) throw new ProblemError(asProblem(error))
      return data.items
    },
  })
}

/** One draft with its ETag; off until a draft is chosen. Not refetched in the background: the editor owns its text. */
export function useDraft(projectId: string, draftId: string | null) {
  const { api } = useAuth()
  return useQuery({
    queryKey: [...draftsKey(projectId), draftId],
    enabled: draftId !== null,
    staleTime: Infinity,
    gcTime: 0,
    queryFn: async () => {
      const { data, error, response } = await api.GET('/api/v1/projects/{projectId}/docs/drafts/{draftId}', {
        params: { path: { projectId, draftId: draftId ?? '' } },
      })
      return versioned(data, response, error)
    },
  })
}

/** Reads one draft with its current ETag, outside the query cache: for the editor, which owns its text. */
export function useFetchDraft(projectId: string) {
  const { api } = useAuth()
  return useCallback(
    async (draftId: string): Promise<VersionedDraft> => {
      const { data, error, response } = await api.GET('/api/v1/projects/{projectId}/docs/drafts/{draftId}', {
        params: { path: { projectId, draftId } },
      })
      return versioned(data, response, error)
    },
    [api, projectId],
  )
}

/** Starts a draft. Throws ProblemError; a 409 carries the id of the draft the user already has (`draftId`). */
export function useCreateDraft(projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (input: { path: string; content: string; baseBlobSha: string | null }) => {
      const { data, error, response } = await api.POST('/api/v1/projects/{projectId}/docs/drafts', {
        params: { path: { projectId } },
        body: input,
      })
      return versioned(data, response, error)
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: draftsKey(projectId), exact: true }),
  })
}

/** Saves a draft's text and base version with If-Match. Throws ProblemError (412 when saved elsewhere since). */
export function useSaveDraft(projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (input: { draftId: string; etag: string; content: string; baseBlobSha: string | null }) => {
      const { data, error, response } = await api.PUT('/api/v1/projects/{projectId}/docs/drafts/{draftId}', {
        params: { path: { projectId, draftId: input.draftId }, header: { 'If-Match': input.etag } },
        body: { content: input.content, baseBlobSha: input.baseBlobSha },
      })
      return versioned(data, response, error)
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: draftsKey(projectId), exact: true }),
  })
}

export function useDiscardDraft(projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (draftId: string) => {
      const { error, response } = await api.DELETE('/api/v1/projects/{projectId}/docs/drafts/{draftId}', {
        params: { path: { projectId, draftId } },
      })
      if (!response.ok) throw new ProblemError(asProblem(error))
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: draftsKey(projectId), exact: true }),
  })
}

/**
 * Submits a draft as a pull request; `draftKept` when it was saved again meanwhile. Throws ProblemError: 409 with
 * `reason: 'docChanged'`, `currentBlobSha` and `currentContent` when the doc changed on GitHub, or `reason: 'submitting'`
 * while another submit of it runs; 422 when nothing changed; 400 for a missing summary.
 */
export function useSubmitDraft(projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (input: { draftId: string; summary: string }) => {
      const { data, error } = await api.POST('/api/v1/projects/{projectId}/docs/drafts/{draftId}/submit', {
        params: { path: { projectId, draftId: input.draftId } },
        body: { summary: input.summary },
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSuccess: async (result) => {
      await queryClient.invalidateQueries({ queryKey: draftsKey(projectId), exact: true })
      await queryClient.invalidateQueries({ queryKey: pullRequestsKey(projectId, result.pullRequest.path) })
    },
  })
}

/**
 * Moves a doc to another path through a pull request (TREK-131). Throws ProblemError: 409 with `reason: 'docChanged'`
 * when the doc changed on GitHub since it was opened, `'targetExists'` when the new path is taken, `'moveOpen'` with
 * `pullRequest` when the same move already waits; 400 for a bad path or a missing summary.
 */
export function useMoveDoc(projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (input: { path: string; newPath: string; baseBlobSha: string; summary: string }) => {
      const { data, error } = await api.POST('/api/v1/projects/{projectId}/docs/moves', {
        params: { path: { projectId } },
        body: input,
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSuccess: async (pullRequest) => {
      await queryClient.invalidateQueries({ queryKey: pullRequestsKey(projectId, pullRequest.path) })
      if (pullRequest.previousPath) {
        await queryClient.invalidateQueries({ queryKey: pullRequestsKey(projectId, pullRequest.previousPath) })
      }
    },
  })
}

/** The pull requests submitted for a doc (edits of it, moves from or to it), newest first, with their state (read again from GitHub after a minute). */
export function useDocPullRequests(projectId: string, path: string) {
  const { api } = useAuth()
  return useQuery({
    queryKey: pullRequestsKey(projectId, path),
    queryFn: async () => {
      const { data, error } = await api.GET('/api/v1/projects/{projectId}/docs/pull-requests', {
        params: { path: { projectId }, query: { path } },
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data.items
    },
  })
}
