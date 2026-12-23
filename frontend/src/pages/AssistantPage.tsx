import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { ExternalLink } from '../components/Markdown.tsx'
import { TextAreaField } from '../components/TextAreaField.tsx'
import { Button } from '../components/ui/Button.tsx'
import { useAuth } from '../auth/AuthContext.ts'
import { AuthorizationError } from '../auth/oauthClient.ts'
import { messages } from '../i18n/messages.ts'
import { AssistantStartError, type AgentEvent, type AgentStatus, type AssistantRunner, type TurnMetrics } from '../platform/assistant.ts'
import { usePlatform } from '../platform/PlatformContext.ts'

/** Where Claude Code's own install instructions are. */
const INSTALL_DOCS_URL = 'https://code.claude.com/docs/en/setup'
/** Anthropic's page on using Claude Code with a Claude plan (ADR-0031 links it instead of quoting terms). */
const PLAN_USAGE_URL = 'https://support.claude.com/en/articles/15036540'

const STATUS_KEY = ['assistant', 'status'] as const

/** Links on this page sit in plain text, so they carry their own look. */
const LINK = 'text-primary underline underline-offset-2 hover:no-underline'

/**
 * Trekky Assistant (TREK-63, ADR-0031): checks that Claude Code is installed and signed in, then runs turns and shows
 * their events. A bare conversation for now; TREK-65 turns it into the chat with confirm cards. Desktop app only.
 */
export function AssistantPage() {
  const { assistant } = usePlatform()
  const m = messages.assistant
  return (
    <section className="grid max-w-3xl gap-6">
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">{m.title}</h1>
        <p className="text-sm text-muted-foreground">{m.intro}</p>
      </header>
      {assistant ? <AssistantSetup runner={assistant} /> : <p>{m.desktopOnly}</p>}
    </section>
  )
}

function AssistantSetup({ runner }: { runner: AssistantRunner }) {
  const m = messages.assistant
  const status = useQuery<AgentStatus>({
    queryKey: STATUS_KEY,
    queryFn: () => runner.status(),
    retry: false,
    // Coming back from the sign-in terminal checks again by itself; once ready, focus does not run the CLI again.
    refetchOnWindowFocus: (query) => query.state.data?.state !== 'ready',
  })
  // Not disabled while checking, so it keeps the keyboard focus; a second press is ignored.
  const checkAgain = (
    <div className="flex flex-wrap items-center gap-3">
      <Button type="button" variant="outline" aria-disabled={status.isFetching} onClick={() => !status.isFetching && void status.refetch()}>
        {m.checkAgain}
      </Button>
      <span role="status" className="text-sm text-muted-foreground">
        {status.isFetching ? m.checking : ''}
      </span>
    </div>
  )

  if (status.isPending) return <p role="status">{m.checking}</p>
  if (status.isError)
    return (
      <div className="grid justify-items-start gap-3">
        <p role="alert">{m.checkFailed}</p>
        {checkAgain}
      </div>
    )
  switch (status.data.state) {
    case 'notInstalled':
      return <NotInstalled checkAgain={checkAgain} />
    case 'notSignedIn':
      return <NotSignedIn runner={runner} checkAgain={checkAgain} />
    case 'ready':
      return <Conversation runner={runner} version={status.data.version} />
  }
}

function NotInstalled({ checkAgain }: { checkAgain: ReactNode }) {
  const { links } = usePlatform()
  const m = messages.assistant.notInstalled
  return (
    <div className="grid justify-items-start gap-3 rounded-md border border-border p-4">
      <h2 className="text-lg font-semibold">{m.title}</h2>
      <p>{m.body}</p>
      <ExternalLink href={INSTALL_DOCS_URL} links={links} className={LINK}>
        {m.install}
      </ExternalLink>
      <p className="text-sm text-muted-foreground">
        {m.usage}{' '}
        <ExternalLink href={PLAN_USAGE_URL} links={links} className={LINK}>
          {m.usageLink}
        </ExternalLink>
      </p>
      {checkAgain}
    </div>
  )
}

function NotSignedIn({ runner, checkAgain }: { runner: AssistantRunner; checkAgain: ReactNode }) {
  const m = messages.assistant.notSignedIn
  const [openFailed, setOpenFailed] = useState(false)
  async function openTerminal() {
    setOpenFailed(false)
    try {
      await runner.openSignIn()
    } catch {
      setOpenFailed(true)
    }
  }
  return (
    <div className="grid justify-items-start gap-3 rounded-md border border-border p-4">
      <h2 className="text-lg font-semibold">{m.title}</h2>
      <p>{m.body}</p>
      <div className="flex flex-wrap gap-2">
        <Button type="button" onClick={() => void openTerminal()}>
          {m.openTerminal}
        </Button>
        {checkAgain}
      </div>
      {openFailed && <p role="alert">{m.openFailed}</p>}
    </div>
  )
}

interface ToolLine {
  id: string
  name: string
  state: 'running' | 'done' | 'failed'
}

interface Turn {
  /** This page's own key for the turn. */
  key: number
  prompt: string
  text: string
  tools: ToolLine[]
  notAllowed: string[]
  state: 'running' | 'done' | 'error'
  error?: string
  metrics?: TurnMetrics
}

/** The events of one turn, folded into what the page shows. */
function applyEvent(turn: Turn, event: AgentEvent): Turn {
  switch (event.kind) {
    case 'text':
      return { ...turn, text: turn.text + event.delta }
    case 'toolCall':
      return { ...turn, tools: [...turn.tools, { id: event.id, name: event.name, state: 'running' }] }
    case 'toolResult':
      return {
        ...turn,
        tools: turn.tools.map((tool) => (tool.id === event.id ? { ...tool, state: event.isError ? 'failed' : 'done' } : tool)),
      }
    case 'permissionRequest':
      return { ...turn, notAllowed: [...turn.notAllowed, event.toolName] }
    case 'done':
      return { ...turn, state: 'done', metrics: event.metrics }
    case 'error':
      return { ...turn, state: 'error', error: messages.assistant.errors(event.code, event.message), metrics: event.metrics }
    case 'started':
    case 'usage':
      return turn
  }
}

function Conversation({ runner, version }: { runner: AssistantRunner; version: string }) {
  const { session } = useAuth()
  const m = messages.assistant
  const queryClient = useQueryClient()
  const [turns, setTurns] = useState<Turn[]>([])
  const [prompt, setPrompt] = useState('')
  const [sessionId, setSessionId] = useState<string | null>(null)
  // The shell's turn id per turn key, for Stop.
  const [turnIds, setTurnIds] = useState<Record<number, number>>({})
  const nextKey = useRef(1)
  // Set from the moment Send is pressed until the turn ends: a second Ctrl+Enter in between starts nothing.
  const busy = useRef(false)
  // The shell's id of the turn that is running, for stopping it when the page goes away.
  const live = useRef<number | null>(null)
  const unmounted = useRef(false)
  const promptRef = useRef<HTMLTextAreaElement>(null)
  // Stop disappears when the turn ends; if it had the focus, the focus goes back to the question.
  const stopFocused = useRef(false)
  const runningTurn = turns.find((turn) => turn.state === 'running')
  const running = runningTurn !== undefined
  const runningTurnId = runningTurn ? turnIds[runningTurn.key] : undefined

  // Leaving the page (or the sign-in screen taking over) stops the turn: nobody would see or stop it otherwise.
  useEffect(() => {
    unmounted.current = false
    return () => {
      unmounted.current = true
      if (live.current !== null) void runner.stopTurn(live.current)
    }
  }, [runner])

  useEffect(() => {
    if (!running && stopFocused.current) {
      stopFocused.current = false
      promptRef.current?.focus()
    }
  }, [running])

  function update(key: number, change: (turn: Turn) => Turn) {
    setTurns((current) => current.map((turn) => (turn.key === key ? change(turn) : turn)))
  }

  async function send(event?: { preventDefault(): void }) {
    event?.preventDefault()
    const text = prompt.trim()
    if (!text || busy.current) return
    busy.current = true
    const key = nextKey.current++
    setTurns((current) => [...current, { key, prompt: text, text: '', tools: [], notAllowed: [], state: 'running' }])
    setPrompt('')
    // Send is disabled while the turn runs; the focus goes back to the question instead of being lost.
    promptRef.current?.focus()
    let ended = false
    try {
      // A fresh assistant token for every turn (ADR-0045): the Trekky tools act as this user, "via Assistant".
      const trekkyToken = await session.assistantToken()
      const turnId = await runner.startTurn(text, sessionId, trekkyToken, (agentEvent) => {
        if (agentEvent.kind === 'started') setSessionId(agentEvent.sessionId)
        if (agentEvent.kind === 'done' || agentEvent.kind === 'error') {
          ended = true
          busy.current = false
          live.current = null
        }
        // Signed out since the check: show the sign-in screen again.
        if (agentEvent.kind === 'error' && agentEvent.code === 'not_signed_in') void queryClient.invalidateQueries({ queryKey: STATUS_KEY })
        update(key, (turn) => applyEvent(turn, agentEvent))
      })
      // Left while the turn was starting: nobody can see or stop it, so stop it now.
      if (!ended && unmounted.current) void runner.stopTurn(turnId)
      else if (!ended) live.current = turnId
      setTurnIds((current) => ({ ...current, [key]: turnId }))
    } catch (error) {
      busy.current = false
      // Trekky refused the exchange (signed out, revoked): sign in again. A server or network fault is just a failure.
      const refused = error instanceof AuthorizationError && (error.status === 400 || error.status === 401)
      const code = error instanceof AssistantStartError ? error.code : refused ? 'trekky_token' : 'start_failed'
      update(key, (turn) => ({ ...turn, state: 'error', error: m.errors(code, '') }))
      // The question stays in the box, to send again.
      setPrompt((current) => current || text)
      if (code === 'not_installed') void queryClient.invalidateQueries({ queryKey: STATUS_KEY })
    }
  }

  function onKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) void send(event)
  }

  function startOver() {
    setTurns([])
    setTurnIds({})
    setSessionId(null)
  }

  const last = turns.at(-1)
  return (
    <div className="grid gap-4">
      <p className="text-sm text-muted-foreground">{m.ready(version)}</p>
      {turns.length > 0 && (
        <ol aria-label={m.conversation} className="grid gap-4">
          {turns.map((turn) => (
            <TurnView key={turn.key} turn={turn} />
          ))}
        </ol>
      )}
      <p role="status" className="sr-only">
        {last?.state === 'running' ? m.answering : last?.state === 'done' ? m.answered : ''}
      </p>
      <form className="grid gap-3" onSubmit={(event) => void send(event)}>
        <TextAreaField
          label={m.prompt}
          hint={m.promptHint}
          value={prompt}
          onChange={(event) => setPrompt(event.target.value)}
          onKeyDown={onKeyDown}
          ref={promptRef}
          className="min-h-20"
        />
        <div className="flex flex-wrap gap-2">
          <Button type="submit" disabled={running || !prompt.trim()}>
            {m.send}
          </Button>
          {running && (
            <Button
              type="button"
              variant="outline"
              disabled={runningTurnId === undefined}
              onFocus={() => (stopFocused.current = true)}
              onBlur={() => (stopFocused.current = false)}
              onClick={() => runningTurnId !== undefined && void runner.stopTurn(runningTurnId)}
            >
              {m.stop}
            </Button>
          )}
          {!running && turns.length > 0 && (
            <Button type="button" variant="ghost" onClick={startOver}>
              {m.newConversation}
            </Button>
          )}
        </div>
      </form>
    </div>
  )
}

function TurnView({ turn }: { turn: Turn }) {
  const m = messages.assistant
  return (
    <li className="grid gap-2">
      <div className="justify-self-end rounded-md bg-muted px-3 py-2">
        <span className="sr-only">{m.you}: </span>
        <p className="whitespace-pre-wrap">{turn.prompt}</p>
      </div>
      <div className="grid gap-1" aria-busy={turn.state === 'running'}>
        <span className="sr-only">{m.reply}: </span>
        {turn.tools.length > 0 && (
          <ul className="grid gap-0.5 text-sm text-muted-foreground">
            {turn.tools.map((tool) => (
              <li key={tool.id}>{tool.state === 'failed' ? m.toolFailed(tool.name) : tool.state === 'running' ? m.toolRunning(tool.name) : m.tool(tool.name)}</li>
            ))}
          </ul>
        )}
        {turn.text && <p className="whitespace-pre-wrap">{turn.text}</p>}
        {turn.notAllowed.map((name, index) => (
          <p key={`${name}-${index}`} className="text-sm text-muted-foreground">
            {m.notAllowed(name)}
          </p>
        ))}
        {turn.error && (
          <p role="alert" className="text-sm text-destructive">
            {turn.error}
          </p>
        )}
        {turn.metrics && (
          <p className="text-xs text-muted-foreground">
            {m.metrics(
              turn.metrics.timeToFirstTokenMs,
              turn.metrics.totalMs,
              turn.metrics.toolCalls,
              turn.metrics.usage.inputTokens + turn.metrics.usage.outputTokens + turn.metrics.usage.cacheReadTokens + turn.metrics.usage.cacheCreationTokens,
            )}
          </p>
        )}
      </div>
    </li>
  )
}
