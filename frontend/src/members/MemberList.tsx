import { useRef } from 'react'
import { ProblemError } from '../api/problem.ts'
import type { Permissions } from '../auth/permissions.ts'
import { messages } from '../i18n/messages.ts'
import { useMembers, type Member } from '../workItems/useMembers.ts'
import { rolesFor } from './memberRoles.ts'
import { MemberRow } from './MemberRow.tsx'
import { useIssueBotSecret, useRevokeBotSecret, type BotCredentials } from './useBots.ts'
import { useChangeMemberRole, useRemoveMember } from './useMemberChanges.ts'

const text = messages.members

export interface MemberListProps {
  can: Permissions
  meId: string | undefined
  /** Reports what changed, for screen readers. */
  onAnnounce: (message: string) => void
  /** A bot got a new secret (TREK-49), to show once. */
  onSecretIssued: (member: Member, credentials: BotCredentials) => void
}

/**
 * The organization's members with name, email, whether a person or a bot, and role (TREK-48). Owners and Admins change
 * roles and remove members after a confirmation, and give bots new secrets or revoke them (TREK-49).
 */
export function MemberList({ can, meId, onAnnounce, onSecretIssued }: MemberListProps) {
  const members = useMembers()
  const change = useChangeMemberRole()
  const remove = useRemoveMember()
  const issue = useIssueBotSecret()
  const revoke = useRevokeBotSecret()
  const heading = useRef<HTMLHeadingElement>(null)
  // Only the latest action's error: each action clears the others'.
  const failed = change.error ?? remove.error ?? issue.error ?? revoke.error
  const owners = members.data?.filter((member) => member.role === 'owner').length ?? 0

  function resetAll() {
    change.reset()
    remove.reset()
    issue.reset()
    revoke.reset()
  }

  return (
    <section aria-labelledby="members-list-title" className="grid gap-3">
      <h2 id="members-list-title" ref={heading} tabIndex={-1} className="text-lg font-semibold outline-none">
        {text.listLabel}
      </h2>
      <div role="alert">
        {failed && <p className="text-sm text-destructive">{failed instanceof ProblemError ? failed.message : messages.common.unexpectedError}</p>}
      </div>
      {members.isPending && <p className="text-muted-foreground">{text.loading}</p>}
      {members.isError && <p role="alert">{messages.common.unexpectedError}</p>}
      {members.isSuccess && (
        <ul aria-label={text.listLabel} className="divide-y divide-border rounded-xl border border-border bg-surface">
          {members.data.map((member) => {
            const name = member.user.displayName
            const self = member.user.id === meId
            return (
              <MemberRow
                key={member.user.id}
                member={member}
                self={self}
                roles={rolesFor(member, can, { self, lastOwner: member.role === 'owner' && owners <= 1 })}
                saving={change.isPending && change.variables.member.user.id === member.user.id}
                removing={remove.isPending && remove.variables.user.id === member.user.id}
                issuing={issue.isPending && issue.variables.user.id === member.user.id}
                revoking={revoke.isPending && revoke.variables.user.id === member.user.id}
                onSaveRole={(role, done) => {
                  resetAll()
                  change.mutate(
                    { member, role },
                    {
                      onSuccess: (saved) => {
                        done()
                        onAnnounce(text.roleChanged(name, messages.roles[saved.role] ?? saved.role))
                      },
                    },
                  )
                }}
                onStartConfirm={resetAll}
                onRemove={() =>
                  remove.mutate(member, {
                    onSuccess: () => {
                      onAnnounce(text.removed(name))
                      // The row is gone: keep focus in the list's section rather than losing it (WCAG 2.4.3).
                      heading.current?.focus()
                    },
                  })
                }
                onNewSecret={(done) =>
                  issue.mutate(member, {
                    onSuccess: (credentials) => {
                      done()
                      onSecretIssued(member, credentials)
                      // The page shows the secret now; the mutation keeps no copy of it.
                      issue.reset()
                    },
                  })
                }
                onRevokeSecret={(done) =>
                  revoke.mutate(member, {
                    onSuccess: () => {
                      done()
                      onAnnounce(messages.bots.revoked(name))
                      heading.current?.focus()
                    },
                  })
                }
              />
            )
          })}
        </ul>
      )}
    </section>
  )
}
