import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import type { AgentStatus, AssistantRunner, TurnMetrics } from '../platform/assistant.ts'
import { AssistantStartError } from '../platform/assistant.ts'
import { createDesktopPlatform } from '../platform/desktop/desktopPlatform.ts'
import { fakeAssistant, fakeDesktopShell, type FakeAssistant } from '../test/fakeDesktopShell.ts'
import { fakeApi, jsonResponse, renderApp, requestsTo, validTokens } from '../test/renderApp.tsx'

const SESSION = '0d5a2c3e-1b2c-4d5e-8f90-123456789abc'

const metrics: TurnMetrics = {
  timeToFirstTokenMs: 800,
  totalMs: 1549,
  toolCalls: 1,
  usage: { inputTokens: 2, outputTokens: 15, cacheReadTokens: 0, cacheCreationTokens: 1215, costUsd: 0.00025 },
}

/** The assistant token the token endpoint gives out in these tests (ADR-0045). */
const ASSISTANT_TOKEN = 'eyJhbGciOiJSUzI1NiJ9.eyJ2aWEiOiJhc3Npc3RhbnQifQ.c2ln'

function renderAssistant(assistant: FakeAssistant, tokenEndpoint = () => jsonResponse({ access_token: ASSISTANT_TOKEN, expires_in: 600 })) {
  const shell = fakeDesktopShell({ assistant })
  const platform = createDesktopPlatform({ url: 'https://trekky.example.com', change: vi.fn() }, shell, 'refresh-1')
  const fetchFn = fakeApi({ 'POST /connect/token': tokenEndpoint })
  return { ...renderApp({ path: '/assistant', fetchFn, tokens: validTokens, platform }), shell }
}

/** The turn a test started, or a failure naming it. */
function turnAt(assistant: FakeAssistant, index: number) {
  const turn = assistant.turns[index]
  if (!turn) throw new Error(`turn ${index} was not started`)
  return turn
}

function withStatus(status: AgentStatus, overrides: Partial<AssistantRunner> = {}) {
  return fakeAssistant({ status: vi.fn<AssistantRunner['status']>().mockResolvedValue(status), ...overrides })
}

describe('AssistantPage', () => {
  it('says the assistant is a desktop feature in the browser', async () => {
    renderApp({ path: '/assistant', fetchFn: fakeApi(), tokens: validTokens })

    expect(await screen.findByRole('heading', { name: 'Trekky Assistant' })).toBeInTheDocument()
    expect(screen.getByText('Trekky Assistant is available in the Trekky desktop app.')).toBeInTheDocument()
  })

  it('explains how to install Claude Code when it is missing, and checks again on request', async () => {
    const status = vi
      .fn<AssistantRunner['status']>()
      .mockResolvedValueOnce({ state: 'notInstalled' })
      .mockResolvedValue({ state: 'ready', version: '2.1.352 (Claude Code)' })
    const { shell } = renderAssistant(fakeAssistant({ status }))

    expect(await screen.findByRole('heading', { name: 'Claude Code is not installed' })).toBeInTheDocument()
    // Links in plain text carry their own look (WCAG 1.4.1).
    expect(screen.getByRole('link', { name: 'How to install Claude Code' })).toHaveClass('underline')
    await userEvent.click(screen.getByRole('link', { name: 'How to install Claude Code' }))
    expect(shell.opened).toEqual(['https://code.claude.com/docs/en/setup'])
    expect(screen.getByRole('link', { name: 'Using Claude Code with your Claude plan' })).toHaveAttribute(
      'href',
      'https://support.claude.com/en/articles/15036540',
    )

    await userEvent.click(screen.getByRole('button', { name: 'Check again' }))
    expect(await screen.findByText('Ready. Claude Code 2.1.352')).toBeInTheDocument()
  })

  it('opens a terminal to sign in when Claude Code is signed out', async () => {
    const assistant = withStatus({ state: 'notSignedIn' })
    renderAssistant(assistant)

    await userEvent.click(await screen.findByRole('button', { name: 'Open terminal to sign in' }))

    expect(assistant.openSignIn).toHaveBeenCalledOnce()
  })

  it('says so when the terminal could not be opened', async () => {
    const assistant = withStatus({ state: 'notSignedIn' }, { openSignIn: vi.fn().mockRejectedValue(new AssistantStartError('start_failed')) })
    renderAssistant(assistant)

    await userEvent.click(await screen.findByRole('button', { name: 'Open terminal to sign in' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('The terminal could not be opened.')
  })

  it('streams a reply with its tool calls and metrics, then continues the same conversation', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant)

    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Which bugs are open?')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    const turn = turnAt(assistant, 0)
    expect(turn).toMatchObject({ prompt: 'Which bugs are open?', sessionId: null })
    expect(screen.getByRole('button', { name: 'Send' })).toBeDisabled()
    expect(screen.getByLabelText('Ask Trekky Assistant')).toHaveFocus()

    act(() => {
      turn.send({ kind: 'started', sessionId: SESSION })
      turn.send({ kind: 'toolCall', id: 'toolu_1', name: 'mcp__trekky__list_work_items', input: {} })
    })
    expect(screen.getByText('Using list_work_items…')).toBeInTheDocument()
    act(() => {
      turn.send({ kind: 'toolResult', id: 'toolu_1', isError: false, text: '2 items' })
      turn.send({ kind: 'text', delta: 'Two bugs: ' })
      turn.send({ kind: 'text', delta: 'TREK-41 and TREK-42.' })
      turn.send({ kind: 'permissionRequest', toolName: 'Bash' })
    })
    const conversation = screen.getByRole('list', { name: 'Conversation' })
    expect(within(conversation).getByText('Two bugs: TREK-41 and TREK-42.')).toBeInTheDocument()
    expect(within(conversation).getByText('Used list_work_items')).toBeInTheDocument()
    expect(within(conversation).getByText('Not allowed to use Bash')).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent('Trekky Assistant is answering…')

    act(() => turn.send({ kind: 'done', sessionId: SESSION, metrics }))
    expect(within(conversation).getByText('first words after 0.8 s · 1.5 s in all · 1 tool call · 1,232 tokens')).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent('Trekky Assistant answered.')

    await userEvent.type(screen.getByLabelText('Ask Trekky Assistant'), 'And the tasks?')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    expect(assistant.turns[1]).toMatchObject({ prompt: 'And the tasks?', sessionId: SESSION })
  })

  it('stops a running turn', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    await userEvent.click(await screen.findByRole('button', { name: 'Stop' }))
    expect(assistant.stopped).toEqual([1])

    act(() => turnAt(assistant, 0).send({ kind: 'error', code: 'stopped', message: 'Stopped.', metrics }))
    expect(screen.getByRole('alert')).toHaveTextContent('Stopped.')
    expect(screen.queryByRole('button', { name: 'Stop' })).not.toBeInTheDocument()
  })

  it('starts a new conversation without the old session', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    act(() => {
      turnAt(assistant, 0).send({ kind: 'started', sessionId: SESSION })
      turnAt(assistant, 0).send({ kind: 'done', sessionId: SESSION, metrics })
    })

    await userEvent.click(screen.getByRole('button', { name: 'New conversation' }))
    expect(screen.queryByRole('list', { name: 'Conversation' })).not.toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Ask Trekky Assistant'), 'Hello again')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    expect(assistant.turns[1]).toMatchObject({ sessionId: null })
  })

  it('goes back to the sign-in screen when a turn finds Claude Code signed out', async () => {
    const status = vi
      .fn<AssistantRunner['status']>()
      .mockResolvedValueOnce({ state: 'ready', version: '2.1.352 (Claude Code)' })
      .mockResolvedValue({ state: 'notSignedIn' })
    const assistant = fakeAssistant({ status })
    renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    act(() => turnAt(assistant, 0).send({ kind: 'error', code: 'not_signed_in', message: 'Not logged in · Please run /login', metrics }))

    expect(await screen.findByRole('heading', { name: 'Sign in to Claude Code' })).toBeInTheDocument()
  })

  it('starts every turn with a fresh assistant token exchanged for the user’s own', async () => {
    const assistant = fakeAssistant()
    const { fetchFn } = renderAssistant(assistant)

    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    await waitFor(() => expect(assistant.turns).toHaveLength(1))

    expect(turnAt(assistant, 0).trekkyToken).toBe(ASSISTANT_TOKEN)
    const exchanges = requestsTo(fetchFn, 'POST /connect/token')
    expect(exchanges).toHaveLength(1)
    const form = new URLSearchParams(await exchanges[0]?.text())
    expect(Object.fromEntries(form)).toEqual({
      client_id: 'trekky-desktop',
      grant_type: 'urn:ietf:params:oauth:grant-type:token-exchange',
      subject_token: validTokens.accessToken,
      subject_token_type: 'urn:ietf:params:oauth:token-type:access_token',
    })
  })

  it('says so when Trekky will not give the assistant a token, and starts no turn', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant, () => new Response(JSON.stringify({ error: 'invalid_grant' }), { status: 400 }))

    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Trekky could not sign the assistant in for you.'))
    expect(assistant.startTurn).not.toHaveBeenCalled()
    expect(screen.getByLabelText('Ask Trekky Assistant')).toHaveValue('Hi')
  })

  it('shows why a turn could not start', async () => {
    const assistant = fakeAssistant({ startTurn: vi.fn().mockRejectedValue(new AssistantStartError('no_server')) })
    renderAssistant(assistant)

    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Connect Trekky to a server first.'))
    // The question stays in the box, to send again.
    expect(screen.getByLabelText('Ask Trekky Assistant')).toHaveValue('Hi')
    expect(screen.getByRole('button', { name: 'Send' })).toBeEnabled()
  })

  it('shows the agent’s own words when it fails', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    act(() => turnAt(assistant, 0).send({ kind: 'error', code: 'agent_failed', message: 'API Error: 529 Overloaded', metrics }))

    expect(screen.getByRole('alert')).toHaveTextContent('Something went wrong: API Error: 529 Overloaded')
  })

  it('starts one turn for a double Ctrl+Enter', async () => {
    const assistant = fakeAssistant()
    renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')

    await userEvent.keyboard('{Control>}{Enter}{Enter}{/Control}')

    expect(assistant.startTurn).toHaveBeenCalledOnce()
  })

  it('stops the running turn when the page goes away', async () => {
    const assistant = fakeAssistant()
    const { router } = renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    await screen.findByRole('button', { name: 'Stop' })

    await act(() => router.navigate('/members'))

    expect(assistant.stopped).toEqual([1])
  })

  it('stops a turn that finishes starting after the page went away', async () => {
    let started: (turnId: number) => void = () => {}
    const assistant = fakeAssistant({ startTurn: vi.fn(() => new Promise<number>((resolve) => (started = resolve))) })
    const { router } = renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))

    await act(() => router.navigate('/members'))
    expect(assistant.stopped).toEqual([])
    await act(async () => started(4))

    expect(assistant.stopped).toEqual([4])
  })

  it('stops nothing when the page goes away after the turn ended', async () => {
    const assistant = fakeAssistant()
    const { router } = renderAssistant(assistant)
    await userEvent.type(await screen.findByLabelText('Ask Trekky Assistant'), 'Hi')
    await userEvent.click(screen.getByRole('button', { name: 'Send' }))
    act(() => turnAt(assistant, 0).send({ kind: 'done', sessionId: SESSION, metrics }))

    await act(() => router.navigate('/members'))

    expect(assistant.stopped).toEqual([])
  })
})
