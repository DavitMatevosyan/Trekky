import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { asProblem, ProblemError } from '../api/problem.ts'
import type { components } from '../api/schema.d.ts'
import { useAuth } from '../auth/AuthContext.ts'

export type DocLink = components['schemas']['DocLink']
export type DocLinkList = components['schemas']['DocLinkList']
export type LinkedWorkItem = components['schemas']['LinkedWorkItem']
export type RemovedDocLink = components['schemas']['RemovedDocLink']

export const workItemDocLinksKey = (workItemId: string) => ['work-items', 'doc-links', workItemId] as const
export const docWorkItemsKey = (projectId: string, path: string) => ['projects', projectId, 'doc-links', path] as const

/** The docs linked to a work item, each with whether it is still on GitHub (TREK-78). */
export function useWorkItemDocLinks(workItemId: string) {
  const { api } = useAuth()
  return useQuery({
    queryKey: workItemDocLinksKey(workItemId),
    queryFn: async () => {
      const { data, error } = await api.GET('/api/v1/work-items/{workItemId}/doc-links', { params: { path: { workItemId } } })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
  })
}

/** The work items linked to one doc (TREK-78), oldest link first, 50 at a time. */
export function useDocWorkItems(projectId: string, path: string) {
  const { api } = useAuth()
  return useInfiniteQuery({
    queryKey: docWorkItemsKey(projectId, path),
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam }) => {
      const { data, error } = await api.GET('/api/v1/projects/{projectId}/doc-links', {
        params: { path: { projectId }, query: pageParam ? { path, cursor: pageParam } : { path } },
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    getNextPageParam: (lastPage) => lastPage.nextCursor ?? undefined,
  })
}

/** Links a doc of the item's project to the item. Throws ProblemError: 404 no such doc, 409 linked already or no docs repository. */
export function useLinkDoc(workItemId: string, projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (path: string) => {
      const { data, error } = await api.POST('/api/v1/work-items/{workItemId}/doc-links', {
        params: { path: { workItemId } },
        body: { path },
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSuccess: async (link) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: workItemDocLinksKey(workItemId) }),
        queryClient.invalidateQueries({ queryKey: docWorkItemsKey(projectId, link.path) }),
      ])
    },
  })
}

/** Removes one of the item's doc links; answers with when, the time of its history event. */
export function useUnlinkDoc(workItemId: string, projectId: string) {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (linkId: string) => {
      const { data, error } = await api.DELETE('/api/v1/work-items/{workItemId}/doc-links/{linkId}', {
        params: { path: { workItemId, linkId } },
      })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSettled: async (removed) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: workItemDocLinksKey(workItemId) }),
        removed ? queryClient.invalidateQueries({ queryKey: docWorkItemsKey(projectId, removed.path) }) : undefined,
      ])
    },
  })
}
