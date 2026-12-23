import { AssistantStartError, type AgentEvent } from '../assistant.ts'
import { checkServer, createTauriShell, isDesktop, tauriAssistant } from './desktopShell.ts'

const invoke = vi.hoisted(() => vi.fn())
vi.mock('@tauri-apps/api/core', () => ({ invoke }))

describe('checkServer', () => {
  it('is reachable when the health endpoint answers ok', async () => {
    const fetchFn = vi.fn().mockResolvedValue(new Response(JSON.stringify({ status: 'ok' }), { status: 200 }))

    await expect(checkServer('https://trekky.example.com', fetchFn)).resolves.toBe(true)
    expect(fetchFn).toHaveBeenCalledWith('https://trekky.example.com/api/v1/health', expect.objectContaining({ signal: expect.any(AbortSignal) }))
  })

  it('is unreachable on a network error, an error status or another answer', async () => {
    await expect(checkServer('https://a.example.com', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')))).resolves.toBe(false)
    await expect(checkServer('https://a.example.com', vi.fn().mockResolvedValue(new Response('', { status: 502 })))).resolves.toBe(false)
    await expect(checkServer('https://a.example.com', vi.fn().mockResolvedValue(new Response('<html>', { status: 200 })))).resolves.toBe(false)
    await expect(
      checkServer('https://a.example.com', vi.fn().mockResolvedValue(new Response(JSON.stringify({ status: 'starting' }), { status: 200 }))),
    ).resolves.toBe(false)
  })

  it('gives up after the timeout', async () => {
    const hanging = vi.fn(
      (_url: string, init?: RequestInit) =>
        new Promise<Response>((_resolve, reject) => init?.signal?.addEventListener('abort', () => reject(new DOMException('timeout', 'TimeoutError')))),
    )

    await expect(checkServer('https://slow.example.com', hanging as unknown as typeof fetch, 20)).resolves.toBe(false)
  })
})

describe('isDesktop', () => {
  afterEach(() => {
    delete (window as unknown as Record<string, unknown>).__TAURI_INTERNALS__
  })

  it('is false in the browser and true inside the Tauri window', () => {
    expect(isDesktop()).toBe(false)
    ;(window as unknown as Record<string, unknown>).__TAURI_INTERNALS__ = {}
    expect(isDesktop()).toBe(true)
  })
})

describe('createTauriShell updates (ADR-0024)', () => {
  beforeEach(() => invoke.mockReset())

  it('asks the shell for an update with check_for_update and passes on what it found', async () => {
    invoke.mockResolvedValueOnce({ version: '0.2.0', notes: null }).mockResolvedValueOnce(null)
    const shell = createTauriShell()

    await expect(shell.checkForUpdate()).resolves.toEqual({ version: '0.2.0', notes: null })
    await expect(shell.checkForUpdate()).resolves.toBeNull()
    expect(invoke).toHaveBeenCalledWith('check_for_update', undefined)
  })

  it('installs with install_update and passes a failure on', async () => {
    invoke.mockResolvedValueOnce(null).mockRejectedValueOnce('bad signature')
    const shell = createTauriShell()

    await expect(shell.installUpdate()).resolves.toBeUndefined()
    await expect(shell.installUpdate()).rejects.toBe('bad signature')
    expect(invoke).toHaveBeenCalledWith('install_update', undefined)
  })
})

describe('tauriAssistant', () => {
  it('asks the shell for the status, a sign-in terminal and a stop, by command name only', async () => {
    const shellInvoke = vi.fn().mockResolvedValueOnce({ state: 'notSignedIn' }).mockResolvedValue(null)
    const runner = tauriAssistant(shellInvoke)

    await expect(runner.status()).resolves.toEqual({ state: 'notSignedIn' })
    await runner.openSignIn()
    await runner.stopTurn(7)

    expect(shellInvoke.mock.calls).toEqual([['assistant_status'], ['assistant_open_sign_in'], ['assistant_stop_turn', { turnId: 7 }]])
  })

  it('starts a turn with the prompt, the session, the Trekky token and a channel that passes the events on', async () => {
    const shellInvoke = vi.fn().mockResolvedValue(3)
    const channels: ((event: AgentEvent) => void)[] = []
    const runner = tauriAssistant(shellInvoke, async (onEvent) => {
      channels.push(onEvent)
      return 'channel-1'
    })
    const events: AgentEvent[] = []

    await expect(runner.startTurn('Which bugs are open?', 'a-session', 'assistant.jwt.token', (event) => events.push(event))).resolves.toBe(3)
    channels[0]?.({ kind: 'text', delta: 'Two.' })

    expect(shellInvoke).toHaveBeenCalledWith('assistant_start_turn', {
      prompt: 'Which bugs are open?',
      sessionId: 'a-session',
      trekkyToken: 'assistant.jwt.token',
      onEvent: 'channel-1',
    })
    expect(events).toEqual([{ kind: 'text', delta: 'Two.' }])
  })

  it('turns the shell’s refusal into an AssistantStartError with its code', async () => {
    const runner = tauriAssistant(vi.fn().mockRejectedValue('not_installed'), async () => 'channel')

    await expect(runner.startTurn('Hi', null, 'assistant.jwt.token', () => {})).rejects.toEqual(new AssistantStartError('not_installed'))
    await expect(runner.openSignIn()).rejects.toEqual(new AssistantStartError('not_installed'))
  })
})
