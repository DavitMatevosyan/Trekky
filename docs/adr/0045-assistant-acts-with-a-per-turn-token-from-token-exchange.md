# ADR-0045: The desktop assistant acts with a per-turn token from OAuth token exchange

- **Status:** Proposed. The requirement is Davit's (TREK-64: a short-lived, narrowly scoped Trekky token for the
  signed-in user, not their refresh token, refreshed by the app; the MCP server accepts it next to bot credentials; the
  same role and workflow rules; history shows "Davit (via Assistant)"; no delete tools; bulk changes limited per turn).
  The grant, the claim, the lifetime, the limits and the file hand-off below were decided by Claude under ADR-0023.
- **Date:** 2026-12-22
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0031 (the assistant runs the user's own Claude Code), ADR-0039 (MCP server over the REST API),
  ADR-0019 (desktop sign-in), ADR-0026 (role policies), ADR-0011 (activity log)

## Context

Trekky Assistant (TREK-61) runs the user's own Claude Code with only the Trekky MCP server (ADR-0031). The MCP server
passes a `Bearer` Trekky token on to the API, which alone decides what the caller may do (ADR-0039). The desktop app's
web layer holds the user's access token in memory only and its refresh token in Credential Manager (ADR-0019). Giving
the agent either would let a model act with the user's full session, refresh it for 90 days, and leave no trace that
the assistant made a change. The token must also be valid on the MCP origin: OpenIddict takes its issuer from the
request, and the MCP server forwards the Host it was called on.

## Decision

The desktop app exchanges the user's own access token for an **assistant token** before every turn (OAuth 2.0 token
exchange, RFC 8693, at `/connect/token`), and the agent gets it only through the turn's MCP config file.

- **Grant:** only the desktop client (`trekky-desktop`) has the token-exchange permission, and only its own access
  token (presenter `trekky-desktop`) is accepted as the subject; web and bot tokens, refresh tokens and assistant tokens
  are refused (`invalid_grant`/`invalid_request`). The user and membership are read again, as on refresh.
- **The token:** an access token only (no refresh token), **10 minutes**, with the user's `sub`, `org_id` and `role`
  plus the claim `via=assistant`. It is tied to the same login authorization as the subject token, so logout, a role
  change or a removal ends it with the user's own tokens (ADR-0034).
- **Narrow scope:** an assistant token passes only `ReadWork` and `EditWork` (`TrekkyPolicies.AssistantPolicies`).
  `ManageProjects`, `ManageMembers` and logout answer 403, and so does any later policy unless it is added there.
  Within those two policies the user's role and the workflow apply unchanged: a Viewer's assistant only reads, and a
  disallowed move gets the same 422 as in the UI. Even there it may not **delete** (any `DELETE` request answers 403),
  nor call an endpoint marked `RefuseAssistantToken()`: the doc edits that open pull requests on GitHub. So "no delete
  tools" holds in the API too, not only in the MCP server's tool list.
- **"via Assistant":** `EventActor` gets an optional `via`. Modules do not set it: a Persistence interceptor adds the
  request's `via` claim to every new outbox row whose actor is the request's own user. `system` events and events of
  other actors are left unchanged. `activity_events.actor_via` stores it, and history shows "Davit (via Assistant)".
- **Write cap:** the MCP server allows **10 write attempts per bearer token**, counted in memory before each POST or
  PATCH, in a store of its own (a full shared token cache would otherwise drop new counts); a count it cannot keep
  refuses the write. Since each turn has its own token, this is 10 per turn. Bots are not limited. There are still no
  delete tools (ADR-0039).
- **Hand-off to the agent:** the webview passes the token with `assistant_start_turn`. The shell accepts only a JWT's
  shape and writes it as an `Authorization` header into `mcp.json` in the assistant folder under local (not roaming)
  app data. It deletes the file when the turn ends or fails to start, when the app closes or installs an update (no
  turn starts after that, unless the install fails), and on the next start after a kill, a crash or a logoff. The
  token never goes on a command line, into the agent's environment (ADR-0031 leaves that unchanged) or into a log.
- **Same origin in dev:** Vite proxies `/mcp` to the local MCP server, as Caddy does in production, with the API's
  Host (`localhost:5080`), the one Vite's `/connect` proxy gives the API, so a token issued through
  `localhost:5173` has the issuer the API expects. This closes ADR-0039's open dev point.

## Consequences

- A leaked assistant token reads and edits work for at most 10 minutes, cannot be refreshed or exchanged again, and
  cannot manage projects, members, bots or the session. History tells assistant changes from the user's own.
- A turn longer than 10 minutes gets a readable 401 tool error. The next message gets a new token. TREK-65's confirm
  cards keep turns short.
- The write cap is per MCP instance. With several instances (Azure, TRK-29) it applies per instance, or the counter
  moves to shared storage.
- The token sits in a file the user's own processes can read while a turn runs, the same exposure as the user's
  browser session. Claude Code reads the config only at start, so the file is removed as soon as the turn ends.
- New policies must decide whether the assistant may pass them, by adding them to `AssistantPolicies` or not. A new
  `EditWork` endpoint that reaches beyond Trekky's own data, or that the assistant has no tool for, adds
  `RefuseAssistantToken()`.
- Migration: `activity.activity_events.actor_via` (nullable, no rewrite). Envelopes written before have no `via`.

## Alternatives considered

- **Pass the user's own access token:** 15 minutes with every policy, and changes look like the user's own.
- **Pass the refresh token, or let the shell refresh:** the agent could keep a session for 90 days, and refresh
  rotation would break the web layer's chain.
- **A custom `/api/v1/assistant/token` endpoint:** would issue tokens outside OpenIddict, with no entry validation
  or revocation. Token exchange is the standard grant, and OpenIddict 7 supports it.
- **The token in an environment variable expanded in `mcp.json`:** keeps it off disk, but changes the agent's
  environment, which ADR-0031 leaves as the user's own. It also depends on the CLI's variable expansion in
  `--mcp-config` files.
- **Count writes in the API per token:** needs a table and a migration for a limit that only the assistant's turns
  need. The MCP server is where turns call in.
- **Stamp `via` in every service call:** changes every module's signatures for something Persistence can add in one
  place.
