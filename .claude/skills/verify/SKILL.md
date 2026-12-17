---
name: verify
description: Run Trekky's full local verification — backend build and tests, frontend lint, tests and build, the tools' checks, and an API health check — before a commit is pushed. Use before every commit or when Davit asks "is it green?".
---

# Verify the repo

Run the quiet runner from the repo root (TREK-92). It runs every step in order and stops at the first failure. Each
command's full output goes to a log file. The console gets one line per passing step and, for a failure, only the
lines needed to fix it: errors listed once, failed tests with their message and first stack frames, Vitest's failure
section without the DOM dump, Playwright's failures.

```bash
node tools/verify/run.ts                    # backend, frontend, tools, smoke (≈ CI's backend and frontend jobs)
node tools/verify/run.ts --port 5097        # another session holds :5080 or :5091 (the smoke step refuses a busy port)
node tools/verify/run.ts backend frontend:test   # only some steps, after a fix
node tools/verify/run.ts e2e                # Playwright, line reporter (opt-in; needs Postgres up)
```

The steps are `backend:restore|build|test` (`dotnet restore`, `build --no-restore`, `test --no-build`),
`frontend:install|lint|test|build` (`npm ci`, `npm run lint`, Vitest with the dot reporter and only failing tests'
console output, `npm run build`), `tools:install|types|test` (the tools under `tools/`), `smoke:infra` (`docker compose up -d
--wait`) and `smoke:api` (starts the API, waits for `/api/v1/health` to say ok, stops it and everything it started).
`tools/verify/README.md` lists every option.

- Read the summary first. Open the log (the path is printed with the failure) only when the summary is not enough,
  and then read the part you need (Grep or Read with an offset), not the whole file.
- Don't run `dotnet test`, `npm test` or `npx playwright test` directly for a full run: their output lands in the
  context and stays there for the rest of the session. A single test while fixing it is fine
  (`dotnet test --no-build --filter <Name>`, `npx vitest run <file>`).
- Rerun only the failed step while fixing, then the whole runner once before the commit: the tree that is committed
  must have passed every step.
- To check the running app in a browser (outside the e2e suite), use the Playwright CLI as `/trk`'s "Manual
  verification" section shows (TREK-94). The repo has no Playwright MCP server.

Effort (TREK-93): running the steps needs no particular level, so keep the session's; fixing a failure is part of the
TRK, at the level `/trk` named. A long log or an unclear CI failure goes to the `triage` agent (Haiku), which returns
a few lines.

## Report

A short table: step, result (pass / fail / not run), and the first error line for any failure.

- NU190x errors mean a vulnerable package: bump to a patched version in `Directory.Packages.props`; never suppress the audit.
- If a step cannot run in this environment (no SDK, no network to NuGet/npm, no Docker), mark it **not run** and say why. Never report a step as passing that you did not see pass.
- Only call the change "verified" when every step passed.
