import { useRef, useState } from 'react'
import { InlineConfirm } from '../components/InlineConfirm.tsx'
import { Button } from '../components/ui/Button.tsx'
import { messages } from '../i18n/messages.ts'
import type { Member } from '../workItems/useMembers.ts'
import type { MemberRole } from './useMemberChanges.ts'

const text = messages.members
const botText = messages.bots

/** An action that waits for a confirmation in the row. */
type Confirming = 'remove' | 'newSecret' | 'revokeSecret'

export interface MemberRowProps {
  member: Member
  self: boolean
  /** The roles the caller may give this member; none means no controls (see rolesFor). */
  roles: readonly MemberRole[]
  saving: boolean
  removing: boolean
  /** A bot's new secret or its revoke is on its way (TREK-49). */
  issuing: boolean
  revoking: boolean
  onSaveRole: (role: MemberRole, done: () => void) => void
  onRemove: () => void
  onNewSecret: (done: () => void) => void
  onRevokeSecret: (done: () => void) => void
  /** Called when a confirmation opens, so an earlier error is cleared. */
  onStartConfirm: () => void
}

/**
 * One member (TREK-48): name, email, person or bot, and role. Choosing a role only picks it; "Save role" applies it, so
 * arrow keys on the select change nothing by themselves (WCAG 3.2.2). Busy controls stay focusable (aria-disabled), and
 * focus returns to the select once the role is saved. A bot (TREK-49) shows its client id instead of an email, and those
 * who manage it can give it a new secret or revoke the one it has.
 */
export function MemberRow({
  member,
  self,
  roles,
  saving,
  removing,
  issuing,
  revoking,
  onSaveRole,
  onRemove,
  onNewSecret,
  onRevokeSecret,
  onStartConfirm,
}: MemberRowProps) {
  const name = member.user.displayName
  const [draft, setDraft] = useState<MemberRole | null>(null)
  const [confirming, setConfirming] = useState<Confirming | null>(null)
  const select = useRef<HTMLSelectElement>(null)
  const chosen = draft ?? (member.role as MemberRole)
  const busy = saving || removing || issuing || revoking
  const bot = member.kind === 'bot' ? member.bot : null

  function ask(action: Confirming) {
    if (busy) return
    onStartConfirm()
    setConfirming(action)
  }

  return (
    <li className="grid gap-2 px-4 py-3">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <span className="font-medium">
          {name}
          {self && <span className="ml-1 text-muted-foreground">{text.you}</span>}
        </span>
        <span className="min-w-0 flex-1 truncate text-sm text-muted-foreground">
          {bot ? <span className="font-mono text-xs">{botText.clientIdOf(bot.clientId)}</span> : member.user.email}
        </span>
        {bot && !bot.hasSecret && (
          <span className="rounded-full border border-border px-2 py-0.5 text-xs text-muted-foreground">{botText.noSecret}</span>
        )}
        <span className="rounded-full border border-border px-2 py-0.5 text-xs text-muted-foreground">{text.kinds[member.kind] ?? member.kind}</span>
        {roles.length > 0 ? (
          <>
            <select
              ref={select}
              aria-label={text.roleOf(name)}
              value={chosen}
              aria-disabled={busy || undefined}
              onChange={(event) => {
                if (!busy) setDraft(event.target.value as MemberRole)
              }}
              className="h-8 rounded-md border border-input bg-background px-2 text-sm shadow-xs outline-none focus-visible:ring-2 focus-visible:ring-ring aria-disabled:opacity-50"
            >
              {roles.map((role) => (
                <option key={role} value={role}>
                  {messages.roles[role] ?? role}
                </option>
              ))}
            </select>
            {draft !== null && draft !== member.role && (
              <Button
                size="sm"
                aria-label={text.saveRoleLabel(name)}
                aria-disabled={busy || undefined}
                onClick={() => {
                  if (busy) return
                  onSaveRole(draft, () => {
                    setDraft(null)
                    select.current?.focus()
                  })
                }}
              >
                {saving ? text.savingRole : text.saveRole}
              </Button>
            )}
            {confirming === null && bot && (
              <Button variant="outline" size="sm" aria-label={botText.newSecretLabel(name)} aria-disabled={busy || undefined} onClick={() => ask('newSecret')}>
                {botText.newSecret}
              </Button>
            )}
            {confirming === null && bot?.hasSecret && (
              <Button
                variant="outline"
                size="sm"
                aria-label={botText.revokeSecretLabel(name)}
                aria-disabled={busy || undefined}
                onClick={() => ask('revokeSecret')}
              >
                {botText.revokeSecret}
              </Button>
            )}
            {confirming === null && (
              <Button variant="outline" size="sm" aria-label={text.removeLabel(name)} aria-disabled={busy || undefined} onClick={() => ask('remove')}>
                {text.remove}
              </Button>
            )}
          </>
        ) : (
          <span className="text-sm">{messages.roles[member.role] ?? member.role}</span>
        )}
      </div>
      {confirming === 'remove' && (
        <InlineConfirm
          message={text.confirmRemove(name)}
          confirmLabel={text.remove}
          pendingLabel={text.removing}
          cancelLabel={text.cancel}
          pending={removing}
          onConfirm={onRemove}
          onCancel={() => setConfirming(null)}
        />
      )}
      {confirming === 'newSecret' && (
        <InlineConfirm
          message={botText.confirmNewSecret(name)}
          confirmLabel={botText.newSecret}
          pendingLabel={botText.issuing}
          cancelLabel={text.cancel}
          pending={issuing}
          onConfirm={() => onNewSecret(() => setConfirming(null))}
          onCancel={() => setConfirming(null)}
        />
      )}
      {confirming === 'revokeSecret' && (
        <InlineConfirm
          message={botText.confirmRevokeSecret(name)}
          confirmLabel={botText.revokeSecret}
          pendingLabel={botText.revoking}
          cancelLabel={text.cancel}
          pending={revoking}
          onConfirm={() => onRevokeSecret(() => setConfirming(null))}
          onCancel={() => setConfirming(null)}
        />
      )}
    </li>
  )
}
