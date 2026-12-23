# Trekky MCP server

An MCP server so Claude (or any MCP client) can read and change Trekky work items: list projects and members, search
work items, read one with its comments and history, create, update, change status and comment. There are no delete
tools. It acts as a Trekky account through the REST API, so that account's role and the workflow rules apply exactly
as in the app (TREK-50, ADR-0039).

| Where | URL |
| --- | --- |
| Production | `https://<TREKKY_HOST>/mcp` (the `mcp` service in `deploy/docker-compose.yml`, behind Caddy and Funnel) |
| Local dev | `http://localhost:5070/mcp` (`dotnet run --project src/Trekky.Mcp`, or Rider's "Trekky"; needs the API on `:5080`) |

## Credentials

Every request carries one of these in `Authorization`:

- **A bot (the normal case):** `Basic <base64 of clientId:clientSecret>`. Create the bot on the **Members** page (Admin
  or Owner) with the role it should have (Member to create and edit, Viewer to read only), and copy its secret; it is
  shown once. Build the header value:

  ```powershell
  [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("bot-…:the-secret"))
  ```

  ```bash
  printf '%s' 'bot-…:the-secret' | base64 -w0
  ```

- **A person's Trekky access token:** `Bearer <token>`. The desktop assistant sends the signed-in user's assistant
  token this way, a new one for each turn (TREK-64, ADR-0045). A bearer token may make at most 10 writes; bots are not
  limited. In local dev, reach the server through Vite at `http://localhost:5173/mcp`, so the token's issuer matches.

Rotating or revoking the bot's secret on the Members page stops the old one at once.

## Add it to Claude as a custom connector

1. In Claude: **Settings → Connectors → Add custom connector**.
2. Name `Trekky`, URL `https://<TREKKY_HOST>/mcp`.
3. Authentication: **No sign in**. Under **Request headers** add `Authorization` with the value `Basic <the base64 value>`.
4. Save, then enable the connector in a chat and ask, for example, "List my Trekky projects".

The connector settings now hold the bot's secret. Give the bot only the role it needs, and rotate the secret if it
leaks.

## Add it to Claude Code

```bash
claude mcp add --transport http --scope user trekky https://<TREKKY_HOST>/mcp --header "Authorization: Basic <the base64 value>"
```

`--scope user` keeps the secret in your own Claude Code settings, not in a project file. To keep it out of settings,
put `"headers": { "Authorization": "Basic ${TREKKY_MCP_BASIC}" }` in the server's entry and set the environment
variable instead.

## Tools

| Tool | Does |
| --- | --- |
| `list_projects` | Projects with their keys and item counts |
| `list_members` | People and bots, with id, name, email and role |
| `search_work_items` | A project's items with the list's filters: text, status, type, assignee, parent, open only |
| `get_work_item` | One item by key, with parent, children, allowed next statuses, comments (20 a page) and linked docs (ok, missing or unknown; or none checked: not_linked, unavailable); history only when asked for, and the description can be left out (ADR-0042) |
| `create_work_item` | A new item in To Do, optionally under a parent |
| `update_work_item` | Title, description, type, parent or assignee (`none` clears a parent or assignee) |
| `change_status` | A workflow move; a move the workflow doesn't allow fails with the allowed statuses |
| `add_comment` | A Markdown comment |
| `find_docs` | A project's docs from its GitHub docs folder: full-text search with snippets, or the list of files (50 a page) |
| `read_doc` | One doc's Markdown in slices of 20,000 characters, its last commit and the first 20 work items linked to it |

API problems come back as tool errors in plain words ("Trekky answered 403: not allowed. …").

## Tests

`backend/tests/Trekky.Api.Tests/McpServerTests.cs` runs the server in front of the real API and Postgres
(`dotnet test`, Docker needed).
