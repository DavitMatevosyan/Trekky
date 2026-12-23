# TREK-64 manual verification (2026-12-23)

PR #101, branch `TREK-64-assistant-identity`. Run on the local stack, with the dev `/mcp` proxy fix that is now commit e8fb029. The stack was the API on :5080 against a throwaway database, the MCP server on :5070 and Vite on :5173, driven through the Playwright CLI with the test user `uitest-trek64-a@example.com`.

**Result: pass.** One bug was found and fixed: before e8fb029, the dev `/mcp` proxy sent Host `localhost:5070`, so the API refused the assistant token (OpenIddict ID2088, issuer invalid).

## Steps

1. The user signed up in the web app. In the same browser session, the desktop client's own sign-in ran: authorization code + PKCE, `trekky-desktop`, redirect `trekky://auth/callback`.
2. The desktop access token was exchanged at `/connect/token` (token exchange), as the desktop app does before each assistant turn.
   - Result: HTTP 200, `Bearer`, 600 s, no refresh token.
   - The token has `via=assistant`, the user's role (`owner`) and a 10-minute lifetime.
3. The user created project EVD. The assistant token then called the MCP server through `http://localhost:5173/mcp`.
   - The tool list has no delete tool.
   - `create_work_item` created EVD-1.
   - `change_status` to Done returned the UI's 422 as a readable tool error ("EVD-1 cannot move from To Do to Done. Allowed: In Progress.").
   - `change_status` to In Progress succeeded.
4. In the app, EVD-1's History shows "uitest-trek64-a (via Assistant) created this Bug" and "… (via Assistant) changed status To Do → In Progress".

No token appears in any screenshot or in the output.

## Screenshots

- `01-assistant-token-and-mcp-calls.png`: the exchange, the claims and each MCP call's result.
- `02-history-via-assistant.png`: EVD-1 in the app, with History showing "(via Assistant)".

## Clean-up

- Browser closed.
- API, MCP server and Vite stopped.
- Throwaway database dropped, which removed the user, org, project and item.
- Local screenshots and `.playwright-cli/` deleted.

Not covered: a live Claude Code turn in the desktop app, which would use Davit's Claude plan. The Rust fake-agent tests cover the `mcp.json` hand-off and its removal.
