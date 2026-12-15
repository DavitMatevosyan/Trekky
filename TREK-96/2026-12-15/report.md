# TREK-96 manual verification: LSP code-intelligence plugins

Commit 0a76bbc (PR #93). TREK-96 changes only docs, so this report is the measurement behind them: real headless
Claude Code sessions (`claude -p … --output-format json`, Opus 5.5, Claude Code 2.1.346) in the repo root on Windows 11,
read back from their transcripts. The plugins were switched per run with `--settings '{"enabledPlugins":{…}}'`, so no
file in the repo changed.

## Setup checks

| # | Check | Result |
| --- | --- | --- |
| 1 | Official plugins exist | pass: `typescript-lsp` and `csharp-lsp` in `claude-plugins-official` (1.0.0) |
| 2 | `csharp-ls` installs on the .NET 10 SDK (10.0.401) | 0.30.0 and 0.29.0 fail (they target net11.0); 0.28.0 installs |
| 3 | C# `findReferences` on `ITenantContext.OrgId` | pass: 26 references in 16 files |
| 4 | TypeScript server starts | fail with a global TypeScript 7.0.2 (no `tsserver.js`); pass with 5.9.3 |
| 5 | TS references on `usePermissions`, direct LSP client | 26 after the project loads; 1 (declaration only) when asked right after start |
| 6 | Diagnostics after an edit, headless, plugins on | none: a broken type in a `.cs` and a `.ts` file showed nothing before the revert |

## Navigation runs

Arms: `nolsp` plugins off; `lsp` plugins on; `hint` plugins on plus the proposed CLAUDE.md rule as an appended system
prompt; `req` as `hint` plus "you must find symbols with the LSP tool".

- q1: which classes implement `IModule`, and where the host registers them.
- q2: every place in `backend/src` that reads `ITenantContext.OrgId`.
- q3: which components call `usePermissions`, and which flags each one reads.

| Run | Time | Turns | Requests | Tool calls | Files read | LSP calls | Input (all) | Output | API-price eq. |
| --- | ---: | ---: | ---: | --- | ---: | --- | ---: | ---: | ---: |
| q1-hint | 22 s | 7 | 6 | Grep:5 Read:1 | 1 | – | 280k | 1.6k | $0.465 |
| q1-lsp | 17 s | 4 | 3 | Grep:2 Read:1 | 1 | – | 138k | 1.1k | $0.286 |
| q1-nolsp | 16 s | 4 | 3 | Grep:2 Read:1 | 1 | – | 138k | 1.1k | $0.287 |
| q1-req | 37 s | 6 | 3 | ToolSearch:1 Grep:1 LSP:1 Read:2 | 2 | goToImplementation | 144k | 1.3k | $0.331 |
| q2-hint | 24 s | 5 | 4 | Grep:3 Read:1 | 1 | – | 191k | 2.1k | $0.342 |
| q2-lsp | 25 s | 6 | 5 | Grep:3 Read:2 | 2 | – | 239k | 2.0k | $0.350 |
| q2-nolsp | 23 s | 5 | 3 | Grep:2 Read:2 | 2 | – | 152k | 1.8k | $0.358 |
| q2-req | 63 s | 19 | 7 | ToolSearch:1 Grep:3 LSP:1 Read:13 | 13 | findReferences | 354k | 4.3k | $0.488 |
| q3-hint | 30 s | 8 | 7 | Grep:5 Bash:1 Read:1 | 1 | – | 340k | 2.4k | $0.398 |
| q3-lsp | 20 s | 6 | 4 | Grep:4 Read:1 | 1 | – | 187k | 1.4k | $0.255 |
| q3-nolsp | 21 s | 6 | 6 | Grep:5 | 0 | – | 293k | 1.4k | $0.373 |
| q3-req | 16 s | 4 | 3 | Grep:2 Read:1 | 1 | – | 140k | 1.0k | $0.304 |

All arms gave the same answer to q1 and q3. On q2 the `req` arm listed one more reader (`TenantContext.Set`, the
implementation itself), 16 against 15. Claude called LSP only in `req`, and not on q3.

Clean-up: the plugins were installed at project scope for the test and uninstalled afterwards (`.claude/settings.json`
unchanged); `csharp-ls`, `typescript-language-server` and the global `typescript` were uninstalled.
