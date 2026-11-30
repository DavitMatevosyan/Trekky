import { useMutation, useQueryClient } from '@tanstack/react-query'
import { asProblem, ProblemError } from '../api/problem.ts'
import type { components } from '../api/schema.d.ts'
import { useAuth } from '../auth/AuthContext.ts'
import { membersQueryKey, type Member } from '../workItems/useMembers.ts'

export type BotCredentials = components['schemas']['BotSecretIssued']
export type CreatedBot = components['schemas']['CreatedBot']
export type BotRole = 'admin' | 'member' | 'viewer'

/** Adds a bot member (TREK-49); the answer carries its client secret, which is shown once and never again. */
export function useCreateBot() {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    // The answer holds the secret: the mutation cache drops it as soon as nothing observes it.
    gcTime: 0,
    mutationFn: async (body: { displayName: string; role: BotRole }): Promise<CreatedBot> => {
      const { data, error } = await api.POST('/api/v1/bots', { body })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: membersQueryKey }),
  })
}

/** Gives a bot a new secret, shown once; its old secret and tokens stop working. */
export function useIssueBotSecret() {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    // The answer holds the secret: the mutation cache drops it as soon as nothing observes it.
    gcTime: 0,
    mutationFn: async (member: Member): Promise<BotCredentials> => {
      const { data, error } = await api.POST('/api/v1/bots/{userId}/secret', { params: { path: { userId: member.user.id } } })
      if (!data) throw new ProblemError(asProblem(error))
      return data
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: membersQueryKey }),
  })
}

/** Revokes a bot's secret: it gets no more tokens and its tokens stop working; it stays a member. */
export function useRevokeBotSecret() {
  const { api } = useAuth()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (member: Member) => {
      const { error, response } = await api.DELETE('/api/v1/bots/{userId}/secret', { params: { path: { userId: member.user.id } } })
      if (!response.ok) throw new ProblemError(asProblem(error))
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: membersQueryKey }),
  })
}
