import { AssistantStartError, type AgentEvent, type AgentStatus, type AssistantRunner } from '../assistant.ts'

/**
 * The bridge to the Windows desktop shell (Tauri, ADR-0018). The shell keeps the server address and the refresh token,
 * opens the system browser and passes the sign-in callback on (ADR-0019); the web app does the rest. Only loaded
 * inside the desktop app.
 */
export interface DesktopShell {
  serverSettings(): Promise<ServerSettings>
  /** Stores the address and returns it as stored (the server's origin); rejects with a {@link ServerUrlError}. */
  setServerUrl(url: string): Promise<string>
  /** True when the server's health endpoint answers ok within the timeout. */
  checkServer(serverUrl: string): Promise<boolean>
  /** Opens an http(s) address in the system browser. */
  openInBrowser(url: string): Promise<void>
  /** The refresh token kept for this server in Windows Credential Manager, or null. */
  loadRefreshToken(serverUrl: string): Promise<string | null>
  /** Keeps the server's refresh token, or removes it (null). */
  saveRefreshToken(serverUrl: string, token: string | null): Promise<void>
  /** Calls `listener` with each `trekky://auth/callback?...` URL; returns an unsubscribe. */
  onAuthCallback(listener: (callbackUrl: string) => void): () => void
  /** A newer version from the release feed, or null; rejects when the feed cannot be read (ADR-0024). */
  checkForUpdate(): Promise<AvailableUpdate | null>
  /** Installs the newer version; the app restarts into it. */
  installUpdate(): Promise<void>
  /** Trekky Assistant's runner: the user's own Claude Code on this computer (TREK-63, ADR-0031). */
  assistant: AssistantRunner
}

/** A newer version of the desktop app, as the release feed describes it (ADR-0024). */
export interface AvailableUpdate {
  version: string
  notes: string | null
}

export interface ServerSettings {
  /** The address the user chose, or null on first run. */
  serverUrl: string | null
  /** What the first-run screen offers. */
  defaultServerUrl: string
}

/** Why the shell refused an address: `invalid` (not a web address), `insecure` (plain http to another computer). */
export class ServerUrlError extends Error {
  constructor(readonly code: string) {
    super(`Server address refused: ${code}`)
    this.name = 'ServerUrlError'
  }
}

const HEALTH_TIMEOUT_MS = 10_000

/** The shell's event for a sign-in callback (`desktop/src-tauri/src/lib.rs`). */
const AUTH_CALLBACK_EVENT = 'auth-callback'

/** True inside the Tauri window (its IPC bridge is on `window`). */
export function isDesktop(): boolean {
  return typeof window !== 'undefined' && '__TAURI_INTERNALS__' in window
}

/** Calls the server's anonymous health endpoint; any network error, timeout or non-ok answer counts as unreachable. */
export async function checkServer(serverUrl: string, fetchFn: typeof fetch = fetch, timeoutMs = HEALTH_TIMEOUT_MS): Promise<boolean> {
  try {
    const response = await fetchFn(`${serverUrl}/api/v1/health`, { signal: AbortSignal.timeout(timeoutMs) })
    if (!response.ok) return false
    const body: unknown = await response.json()
    return typeof body === 'object' && body !== null && (body as { status?: unknown }).status === 'ok'
  } catch {
    return false
  }
}

type Invoke = <T>(command: string, args?: Record<string, unknown>) => Promise<T>

/**
 * The runner's Tauri commands (`desktop/src-tauri/src/assistant/mod.rs`). A turn's events come over a Tauri channel;
 * the page never names a program or a flag (ADR-0031).
 */
export function tauriAssistant(
  invoke: Invoke,
  createChannel: (onEvent: (event: AgentEvent) => void) => Promise<unknown> = tauriChannel,
): AssistantRunner {
  return {
    status: () => invoke<AgentStatus>('assistant_status'),
    openSignIn: async () => {
      try {
        await invoke<unknown>('assistant_open_sign_in')
      } catch (error) {
        throw new AssistantStartError(typeof error === 'string' ? error : 'unknown')
      }
    },
    startTurn: async (prompt, sessionId, trekkyToken, onEvent) => {
      const onEventChannel = await createChannel(onEvent)
      try {
        return await invoke<number>('assistant_start_turn', { prompt, sessionId, trekkyToken, onEvent: onEventChannel })
      } catch (error) {
        throw new AssistantStartError(typeof error === 'string' ? error : 'unknown')
      }
    },
    stopTurn: async (turnId) => {
      await invoke<unknown>('assistant_stop_turn', { turnId })
    },
  }
}

async function tauriChannel(onEvent: (event: AgentEvent) => void): Promise<unknown> {
  const { Channel } = await import('@tauri-apps/api/core')
  return new Channel<AgentEvent>(onEvent)
}

/** The real shell: Tauri commands and events from `desktop/src-tauri/src/lib.rs`. The API package loads on first use. */
export function createTauriShell(): DesktopShell {
  const invoke = async <T>(command: string, args?: Record<string, unknown>): Promise<T> => {
    const core = await import('@tauri-apps/api/core')
    return core.invoke<T>(command, args)
  }
  return {
    serverSettings: () => invoke<ServerSettings>('server_settings'),
    setServerUrl: async (url) => {
      try {
        return await invoke<string>('set_server_url', { url })
      } catch (error) {
        throw new ServerUrlError(typeof error === 'string' ? error : 'unknown')
      }
    },
    checkServer: (serverUrl) => checkServer(serverUrl),
    openInBrowser: async (url) => {
      await invoke<unknown>('open_in_browser', { url })
    },
    loadRefreshToken: (serverUrl) => invoke<string | null>('load_refresh_token', { server: serverUrl }),
    saveRefreshToken: async (serverUrl, token) => {
      await invoke<unknown>('save_refresh_token', { server: serverUrl, token })
    },
    checkForUpdate: async () => (await invoke<AvailableUpdate | null>('check_for_update')) ?? null,
    installUpdate: async () => {
      await invoke<unknown>('install_update')
    },
    assistant: tauriAssistant(invoke),
    onAuthCallback: (listener) => {
      let unlisten: (() => void) | null = null
      let stopped = false
      void import('@tauri-apps/api/event').then(async ({ listen }) => {
        const stop = await listen<string>(AUTH_CALLBACK_EVENT, (event) => listener(event.payload))
        if (stopped) stop()
        else unlisten = stop
      })
      return () => {
        stopped = true
        unlisten?.()
      }
    },
  }
}
