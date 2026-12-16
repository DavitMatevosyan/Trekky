# ADR-0039: The Trekky MCP server is a separate host over the REST API, signed in with the caller's own credentials

- **Status:** Agreed. The requirement is Davit's (TREK-50: read and write tools for projects, work items, history and comments; a bot account with client credentials and no human credentials; the bot's role and the workflow rules apply as in the API; remote MCP over HTTPS on the Funnel URL, added as a custom connector in Claude; in the production Compose, later Azure; no delete tools; 403 and 422 as readable tool errors). The host, the credential headers, the tool set and the rules below were decided by Claude under ADR-0023.
- **Date:** 2026-12-03
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0036 (bot accounts), ADR-0026 (role policies), ADR-0015 (home host, Caddy, Funnel), ADR-0031 (the assistant uses these tools as the signed-in user)

## Context

Claude should read and change Trekky work from any chat. A claude.ai custom connector reaches a remote MCP server from Anthropic's side, and can sign in with OAuth or send fixed request headers with "No sign in". A bot has no browser sign-in, so the OAuth flow would sign in a person. Role policies sit on the API's endpoints (ADR-0026), the workflow and ETag rules in its handlers. Tools that called module services directly would have to repeat all of that. The desktop assistant (TREK-64) will call the same tools with the signed-in person's own short-lived token.

## Decision

- **A separate host, `backend/src/Trekky.Mcp`,** built from the backend Dockerfile's `mcp` target and run as the `mcp` service in production. Caddy sends `/mcp` to it on the public origin. It uses the official MCP C# SDK (`ModelContextProtocol.AspNetCore`) over Streamable HTTP, stateless, so any instance can answer any request. It has no database and no secrets. It never runs a model (ADR-0031).
- **Every tool calls the REST API** as the caller. The API alone decides who may do what, which moves the workflow allows, and what RLS shows. The server only turns keys and names into ids, through the API too.
- **Credentials come with every request.** `Authorization: Basic base64(clientId:clientSecret)` with a bot's credentials (ADR-0036) is exchanged at `/connect/token` (client credentials). `Authorization: Bearer <Trekky access token>` is passed on after one check against `/api/v1/me`. Exchanged tokens are cached until a minute before they expire, and checked bearer tokens for a minute. Both are cached in memory under a SHA-256 of origin and credential, never under the secret. A 401 from the API drops the entry, so a rotated or revoked secret stops working on the next call; for a bot the call is tried once more with a fresh token, so a role change (which revokes its tokens) takes effect without an error. Basic values with control characters are refused. In production the MCP server accepts only the public Host (`Mcp:PublicHost` = `TREKKY_HOST`, required outside Development; else 421), since the Host reaches the API and the cache key. A request without accepted credentials gets 401 with only a `Basic` challenge: clients that see `Bearer` start an OAuth sign-in this server does not offer. A request with an `Origin` header is refused unless the origin is in `Mcp:AllowedOrigins` (empty), per the MCP spec's DNS-rebinding guard. Connectors and CLIs send no Origin.
- **The origin is kept.** OpenIddict takes its issuer from the request. Calls to `http://api:8080` therefore carry the Host and scheme the MCP client used (`X-Forwarded-Proto`), so tokens are issued and checked for the public origin, the same as through Caddy.
- **Tools:** `list_projects`, `list_members`, `search_work_items` (the TREK-52 filters), `get_work_item` (comments 20 a page, history only when asked for, the description optional: ADR-0042), `create_work_item`, `update_work_item` (title, description, type, parent, assignee), `change_status`, `add_comment`. Keys are matched in any case and must look like keys before they reach a URL, and assignees by `me`, id, email or name. Reads are marked read-only; of the writes only `update_work_item` is marked destructive, since it can overwrite or clear fields. **There are no delete tools**, and a later one needs a new ADR. An edit reads the item and sends its ETag, so a change made in between is refused (412) and never overwritten.
- **Errors are sentences:** an API problem becomes a tool error such as "Trekky answered 422: Status change not allowed. … Allowed next statuses: in_progress.", with validation errors per field and 403 as "not allowed" for the account's role. Server errors hide their details.

## Consequences

- Davit creates a bot on the Members page and adds `https://<TREKKY_HOST>/mcp` as a custom connector with the Basic header (`backend/src/Trekky.Mcp/README.md`). The connector settings then hold the bot's secret. The bot's role limits what a leak can do, and rotating the secret on the Members page ends it at once.
- A tool call costs one or two extra API round trips (a key lookup, the ETag read) on the internal network. A token exchange hashes the secret once every 14 minutes per bot.
- Failed Basic attempts reach `/connect/token` as they would directly. The server adds no rate limit, and neither does the API yet.
- TREK-64 passes the signed-in person's token as `Bearer`. The local dev MCP server (`:5070`) forwards its own origin, so a token issued by the API at `:5080` is refused there. TREK-64 decides how the desktop app gets a token for the MCP origin.
- On Azure (TRK-29) `mcp` becomes one more container app behind the same origin. Caddy's `TREKKY_MCP_UPSTREAM` names it, and `Mcp:PublicHost` must name the public host there too.
- Tools return what people wrote (titles, descriptions, comments) to the model as is. Text in an item can try to steer the model; the bot's role, the workflow rules and the absence of delete tools bound what that can do.
- The Postman collection (ADR-0008) stays REST-only: MCP is JSON-RPC over one endpoint, tested by `McpServerTests` instead.
- `Microsoft.Extensions.AI.Abstractions` comes in with the SDK as types only. TREK-66's guard checks for AI provider SDKs, not this.

## Alternatives considered

- **MCP endpoints inside the API process, calling module services** — would bypass the endpoint policies and ETag handling, or copy them. Calling the API over loopback from inside it gains nothing over a separate host.
- **OAuth for the connector (authorization code, Trekky as the authorization server)** — signs in a person, not a bot, and needs dynamic client registration or a client per connector. It may come back with TREK-64 or SaaS.
- **The bot's secret in the MCP server's configuration** — anyone reaching the Funnel URL would act as that bot.
- **Custom `X-Trekky-Client-Id` / `-Secret` headers** — non-standard; Basic is what HTTP and OAuth client authentication already use.
- **A Node server with the TypeScript SDK** — a second backend stack for one host. The C# SDK is official and fits the .NET build, tests and image.
- **Delete tools** — ruled out by TREK-50. A mistaken delete by a model cannot be undone.
