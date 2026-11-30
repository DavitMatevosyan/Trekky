# ADR-0036: Bot accounts are members with their own client-credentials client

- **Status:** Agreed. The requirement is Davit's (TREK-45 and TREK-49: Admins create bot members with a name and a role, Member by default, shown as bots; each bot has its own OpenIddict client-credentials client whose secret is shown once, stored only as a hash, and can be rotated or revoked; tokens carry user, org and role claims like a person's; history, comments and created items show the bot; the same workflow and role answers as people; an ADR on how this fits the auth contract). The client and token design, bots never being Owners and the endpoints were decided by Claude under ADR-0023.
- **Date:** 2026-11-30
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0003 (machine access through client credentials, the token claims), ADR-0026 (role policies), ADR-0034 (member rules, token revocation), ADR-0011 (outbox)

## Context

ADR-0003 planned machine access as "the client credentials flow as a service user with its own role". TREK-45 wants Claude to read and change work through its own account under the same rules as people, not with Davit's credentials or personal access tokens, and the MCP server (TREK-50) will sign in this way. Every module reads the caller from the access token's `sub`, `org_id` and `role` claims and names people through `IUserDirectory`, which finds users through their membership. Members are already listed with a `kind` (TREK-48) and managed under one lock with the caller's current role (ADR-0034).

## Decision

- **A bot is a user and a member.** `identity.users.is_bot`; no email, no password, user name = its client id. It has one membership like a person, so RLS, `IUserDirectory`, assignment and names on past work treat it like anyone else. The members list shows `kind: "bot"` and `bot: { clientId, hasSecret }`.
- **One confidential client per bot.** Client id `bot-<user id, 32 hex>`, permission for the token endpoint (client credentials) and revocation only; the web and desktop clients lack that grant. The secret is 32 random bytes as base64url (43 characters), returned once in the response (`Cache-Control: no-store`), and kept by OpenIddict only as a hash. No event, log or page shows it again.
- **Tokens.** `POST /connect/token` with `grant_type=client_credentials` gives a 15-minute access token, no refresh token, with `sub` (the bot), `org_id`, `role` and `name` read from the database at that moment, so every role policy, workflow rule and RLS policy applies unchanged. Its tokens share a permanent authorization, so revoking it ends them on their next request, as for people. The role, the client and its secret are checked again under the organization's lock that every bot and member change holds. Activity events name the bot as a `user` actor.
- **Who and how.** `ManageMembers` for `POST /api/v1/bots` (name, role), `POST /api/v1/bots/{userId}/secret` (a new secret: the old secret and the bot's tokens stop at once; also after a revoke) and `DELETE /api/v1/bots/{userId}/secret` (no secret and no tokens until a new one; the bot stays a member). Admins manage Member and Viewer bots; only an Owner adds or manages Admin bots. A bot is never an Owner (400 when adding, 422 when changing its role): ownership stays with people. Role changes and removal use the member endpoints; removing a bot deletes its client.
- **Events.** `BotCreated` (`role`, `clientId`), `BotSecretIssued` (`rotated`), `BotSecretRevoked`, entity `member`; member events now also carry `kind`.

## Consequences

- The MCP server (TREK-50) and later agents sign in as a bot with a client id and secret from the Members page and get the same 403 and 422 answers as a person with that role.
- A lost secret cannot be recovered, only replaced. Rotating is immediate, so a running agent fails until it is given the new secret.
- Each secret check hashes the secret (PBKDF2), which costs a little CPU per token request; bots ask about every 15 minutes.
- Bots cannot log in to the web app, have no session and no email; inviting or signing up cannot reach their accounts.
- User-delegated access, where the assistant acts as the signed-in person (ADR-0031, TREK-64), is separate: it uses the person's own token, not a bot. Nothing here blocks it.
- A removed bot keeps its user and name, like a person (ADR-0034); bringing it back needs its own task.

## Alternatives considered

- **Personal access tokens** — ruled out by TREK-45; a long-lived token per person also acts with that person's rights rather than its own role.
- **A table mapping bots to clients** — one more table and join; deriving the client id from the user id gives the same lookup.
- **A new token per request with a fresh authorization** — one row per token in `openiddict_authorizations`; one per secret is enough to revoke them all.
- **Bot actors as `agent` in events** — would need every module to know bots apart and history to resolve two actor kinds; the member's `kind` already says it.
- **Owner bots** — an organization could end up with a bot as its only Owner and no person able to manage it.
