# ADR-0041: No LSP code-intelligence plugins

- **Status:** Agreed. Davit decided on 2026-12-15 not to adopt the plugins ("Don't adopt") after the TREK-96 measurement showed no saving.
- **Date:** 2026-12-15
- **Deciders:** Davit, Claude

## Context

TREK-96 (under the token epic TREK-90) asked for Claude Code's code-intelligence plugins for TypeScript and C#. With
them, Claude would go to a definition or find references through a language server instead of grepping and reading
several candidate files. The language servers would also report type errors after edits. The criterion was to keep
them only if they help, measured on three navigation-heavy questions with and without the plugins. The same test
removed the code graph in ADR-0030.

The official plugins exist in `claude-plugins-official`: `typescript-lsp` (runs `typescript-language-server`) and
`csharp-lsp` (runs `csharp-ls`). They only declare the server command; each machine has to install the servers itself.
On this Windows PC both worked after two fixes:

- `csharp-ls` 0.29 and later target .NET 11, so with the .NET 10 SDK the newest usable version is 0.28.0.
- `typescript-language-server` uses a global `typescript` when the repo root has none (the app's copy is in
  `frontend/`). TypeScript 7 is the native port and has no `tsserver.js`, so the global copy has to be 5.x.

The measurement is in [docs/token-usage.md](../token-usage.md#trek-96-lsp-code-intelligence-plugins). In short:

- Claude did not use LSP on its own. With the plugins on, and even with the proposed CLAUDE.md rule, it answered every
  question with grep. The LSP tool is deferred: it has to be loaded through tool search before its first call.
- Requiring LSP cost the same or more. On the reference question it read 13 files to check the results, against 2
  with grep.
- All answers were correct. With about 610 tracked C# and TypeScript files (migrations aside) and one folder per
  module, grep finds a symbol in two to five calls.
- No type errors reached the session after an edit in a headless run.

## Decision

Trekky does not enable the LSP code-intelligence plugins. `.claude/settings.json` enables no LSP plugin, CLAUDE.md
has no LSP rule, and Claude searches the code with grep, glob and file reads (as in ADR-0030).

## Consequences

- **Easier:** sessions start no language servers. No machine or cloud session needs `csharp-ls` or a pinned global
  TypeScript, and no tooling has to track the .NET SDK or TypeScript versions.
- **Harder:** finding every reader of a common member name (such as `OrgId`) still means filtering grep hits by hand.
  LSP found one extra reference that grep missed: the implementation's own use in `TenantContext`.
- **Follow-ups:** revisit if the repo grows a lot, if Claude Code starts using LSP without being told, or when
  language-server diagnostics reach the session after edits. Setting it up again: install `csharp-ls` (a version for the
  installed .NET SDK), `typescript-language-server` and a 5.x `typescript`, then run
  `claude plugin install typescript-lsp@claude-plugins-official --scope project` (and the same for `csharp-lsp`).
  That command writes `.claude/settings.json`, which TREK-128 protects from Claude's edits, so Davit makes or allows
  that change.

## Alternatives considered

- **Enable them anyway, since they cost little:** every session would need the servers installed, and the measurement
  showed no gain to pay for that.
- **Enable them and require LSP for symbol lookups in CLAUDE.md:** this was the most expensive way in the measurement,
  and Claude still skipped LSP on the TypeScript question.
- **Enable them on Davit's PC only (user scope):** nobody uses a tool that sessions never call, and the answers do not
  improve.
