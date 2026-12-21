# TREK-63: Claude Code runner in the desktop app (PR #99): manual verification

**Result:** pass

Debug build of Trekky for Windows from commit 43042f1, driven with tauri-driver, against the branch's own API on :5091 with its own database, as a fresh test user.

1. **Not installed** (`01-not-installed.png`): `TREKKY_AGENT_PATH` points at a missing file. The page shows "Claude Code is not installed". It has the install link and the plan-usage link, both underlined, and tells the user to restart Trekky after installing.
2. **A streamed reply** (`02-reply-streamed.png`): the real Claude Code 2.1.352 on this machine runs headless with the fixed flags. Status: "Ready. Claude Code 2.1.352". The reply streams in, then the turn's metrics: time to first words, total time, tool calls, tokens. The assistant introduces itself as Trekky Assistant, following its system prompt. No tool calls: the Trekky MCP token comes with TREK-64.
3. **Stop** (`03-stopped.png`): a second question asks for a long answer, and Stop is pressed. The turn ends as "Stopped." after about 4 s, and focus is back in the prompt. Afterwards no `claude` process with the runner's flags was left running.
4. **Turn log:** `%LOCALAPPDATA%\app.trekky.desktop\assistant\turns.jsonl` has one line per turn: `done` with its session id, then `stopped`. Each line holds time, outcome and metrics only, with no prompt or reply text. `mcp.json` names only the Trekky server (`http://localhost:5091/mcp`).

Cleanup afterwards: test app data, the Credential Manager entry and the test database were deleted, the API and drivers were stopped, and Davit's own settings were restored.
