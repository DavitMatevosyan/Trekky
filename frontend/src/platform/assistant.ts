/**
 * Trekky Assistant's runner, as the desktop shell offers it (TREK-63, ADR-0031): the user's own Claude Code, started
 * headless on this computer. The types mirror `desktop/src-tauri/src/assistant/provider.rs`; they name no provider, so
 * another one can be added behind the same interface. The web app has no runner (no server-side AI).
 */
export interface AssistantRunner {
  /** Whether the agent is installed and signed in. Runs the CLI, so it takes a moment. */
  status(): Promise<AgentStatus>
  /** Opens a terminal running the agent, where the user signs in through the agent's own flow. */
  openSignIn(): Promise<void>
  /**
   * Starts a turn; `sessionId` (from an earlier `started` event) continues that conversation, and `trekkyToken` is the
   * signed-in user's assistant token for this turn (`AuthSession.assistantToken()`, ADR-0045): the Trekky tools act as
   * the user with it. Events go to `onEvent` until a `done` or `error`. Resolves with the turn's id; rejects with a
   * {@link AssistantStartError}.
   */
  startTurn(
    prompt: string,
    sessionId: string | null,
    trekkyToken: string,
    onEvent: (event: AgentEvent) => void,
  ): Promise<number>
  /** Stops a running turn; its last event is an `error` with code `stopped`. */
  stopTurn(turnId: number): Promise<void>
}

export type AgentStatus = { state: 'ready'; version: string } | { state: 'notInstalled' } | { state: 'notSignedIn' }

export interface TurnUsage {
  inputTokens: number
  outputTokens: number
  cacheReadTokens: number
  cacheCreationTokens: number
  /** The API-price equivalent the agent reports (ADR-0042), not a bill. */
  costUsd: number | null
}

export interface TurnMetrics {
  timeToFirstTokenMs: number | null
  totalMs: number
  toolCalls: number
  usage: TurnUsage
}

/** Why a turn ended without an answer. */
export type AgentErrorCode = 'not_signed_in' | 'agent_failed' | 'stopped'

export type AgentEvent =
  | { kind: 'started'; sessionId: string }
  | { kind: 'text'; delta: string }
  | { kind: 'toolCall'; id: string; name: string; input: unknown }
  | { kind: 'toolResult'; id: string; isError: boolean; text: string }
  | { kind: 'permissionRequest'; toolName: string }
  | { kind: 'usage'; usage: TurnUsage }
  | { kind: 'done'; sessionId: string; metrics: TurnMetrics }
  | { kind: 'error'; code: AgentErrorCode; message: string; metrics: TurnMetrics }

/**
 * Why a turn did not start: `not_installed`, `no_server`, `invalid_prompt`, `invalid_session`, `invalid_token`, `busy`,
 * `closing` (the app is closing or updating) or `start_failed` (`desktop/src-tauri/src/assistant`).
 */
export class AssistantStartError extends Error {
  constructor(readonly code: string) {
    super(`The assistant could not start: ${code}`)
    this.name = 'AssistantStartError'
  }
}
