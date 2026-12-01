import { useEffect, useId, useRef, useState } from 'react'
import { Button } from '../components/ui/Button.tsx'
import { Input } from '../components/ui/Input.tsx'
import { Label } from '../components/ui/Label.tsx'
import { messages } from '../i18n/messages.ts'
import { usePlatform } from '../platform/PlatformContext.ts'
import type { BotCredentials } from './useBots.ts'

const text = messages.bots

export interface BotCredentialsNoticeProps {
  /** The bot's name, for the heading. */
  name: string
  credentials: BotCredentials
  /** What just happened, e.g. "Bot Claude added. …"; also announced by the members page. */
  message: string
  onDismiss: () => void
}

/**
 * A bot's client credentials right after they were issued (TREK-49, ADR-0036): client id, secret and token URL, each
 * to copy. The secret is shown only here, once, because the API keeps just its hash. Focus moves to it when it opens, so
 * a keyboard user lands on what they must copy (WCAG 2.4.3).
 */
export function BotCredentialsNotice({ name, credentials, message, onDismiss }: BotCredentialsNoticeProps) {
  const id = useId()
  const { apiBaseUrl } = usePlatform()
  const heading = useRef<HTMLHeadingElement>(null)
  useEffect(() => heading.current?.focus(), [])
  const fields = [
    { key: 'client-id', label: text.clientId, value: credentials.clientId },
    { key: 'client-secret', label: text.clientSecret, value: credentials.clientSecret },
    { key: 'token-url', label: text.tokenUrl, value: `${apiBaseUrl}/connect/token` },
  ]

  return (
    <section aria-labelledby={`${id}-title`} className="grid gap-3 rounded-xl border border-border bg-surface p-4">
      <h2 id={`${id}-title`} ref={heading} tabIndex={-1} className="text-lg font-semibold outline-none">
        {text.credentialsTitle(name)}
      </h2>
      {/* Announced by the page's live region (MembersPage); a region mounted with its text is often not read out. */}
      <p className="text-sm">{message}</p>
      {fields.map((field) => (
        <CopyField key={field.key} id={`${id}-${field.key}`} label={field.label} value={field.value} />
      ))}
      <p className="text-xs text-muted-foreground">{text.tokenHint}</p>
      <Button type="button" variant="outline" className="justify-self-start" onClick={onDismiss}>
        {text.dismiss}
      </Button>
    </section>
  )
}

function CopyField({ id, label, value }: { id: string; label: string; value: string }) {
  const [copied, setCopied] = useState(false)

  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setCopied(true)
    } catch {
      // No clipboard access (permissions, insecure origin): the value stays selectable in the field.
      setCopied(false)
    }
  }

  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <div className="flex gap-2">
        <Input id={id} readOnly value={value} className="font-mono text-xs" onFocus={(event) => event.currentTarget.select()} />
        <Button type="button" variant="outline" aria-label={copied ? text.copiedLabel(label) : text.copyLabel(label)} onClick={() => void copy()}>
          {copied ? text.copied : text.copy}
        </Button>
      </div>
    </div>
  )
}
