import type { AgentEvent, AssistantRunner } from '../platform/assistant.ts'
import type { DesktopShell } from '../platform/desktop/desktopShell.ts'

/** A desktop shell for tests: records what the app asked of it and lets a test send a sign-in callback. */
export interface FakeDesktopShell extends DesktopShell {
  /** Addresses passed to setServerUrl. */
  saved: string[]
  /** URLs the app opened in the "system browser". */
  opened: string[]
  /** Credential Manager: server → refresh token. */
  credentials: Map<string, string>
  /** Sends a trekky:// URL as if Windows had opened it. */
  sendCallback(url: string): void
}

export function fakeDesktopShell(overrides: Partial<DesktopShell> = {}): FakeDesktopShell {
  const saved: string[] = []
  const opened: string[] = []
  const credentials = new Map<string, string>()
  const listeners = new Set<(url: string) => void>()
  return {
    saved,
    opened,
    credentials,
    sendCallback: (url) => listeners.forEach((listener) => listener(url)),
    serverSettings: vi.fn().mockResolvedValue({ serverUrl: null, defaultServerUrl: 'https://default.example.com' }),
    setServerUrl: vi.fn(async (url: string) => {
      saved.push(url)
      return url.replace(/\/+$/, '')
    }),
    checkServer: vi.fn().mockResolvedValue(true),
    openInBrowser: vi.fn(async (url: string) => {
      opened.push(url)
    }),
    loadRefreshToken: vi.fn(async (server: string) => credentials.get(server) ?? null),
    saveRefreshToken: vi.fn(async (server: string, token: string | null) => {
      if (token === null) credentials.delete(server)
      else credentials.set(server, token)
    }),
    checkForUpdate: vi.fn().mockResolvedValue(null),
    installUpdate: vi.fn().mockResolvedValue(undefined),
    assistant: fakeAssistant(),
    onAuthCallback: (listener) => {
      listeners.add(listener)
      return () => listeners.delete(listener)
    },
    ...overrides,
  }
}

/** A started turn in a {@link FakeAssistant}: what the page asked, and a way to send the agent's events. */
export interface FakeTurn {
  id: number
  prompt: string
  sessionId: string | null
  trekkyToken: string
  send(event: AgentEvent): void
}

/** An assistant runner for tests: ready by default; records turns and stops, and lets a test play the agent. */
export interface FakeAssistant extends AssistantRunner {
  turns: FakeTurn[]
  stopped: number[]
}

export function fakeAssistant(overrides: Partial<AssistantRunner> = {}): FakeAssistant {
  const turns: FakeTurn[] = []
  const stopped: number[] = []
  return {
    turns,
    stopped,
    status: vi.fn<AssistantRunner['status']>().mockResolvedValue({ state: 'ready', version: '2.1.352 (Claude Code)' }),
    openSignIn: vi.fn<AssistantRunner['openSignIn']>().mockResolvedValue(undefined),
    startTurn: vi.fn<AssistantRunner['startTurn']>(async (prompt, sessionId, trekkyToken, onEvent) => {
      const id = turns.length + 1
      turns.push({ id, prompt, sessionId, trekkyToken, send: onEvent })
      return id
    }),
    stopTurn: vi.fn<AssistantRunner['stopTurn']>(async (turnId) => {
      stopped.push(turnId)
    }),
    ...overrides,
  }
}
