# Quiet verification (TREK-92)

Runs Trekky's local verification and reads CI failures for Claude Code sessions, so that build, test and CI output
costs few tokens: every command's full output goes to a log file, and the console gets one line per passing step and,
for a failure, only the lines needed to fix it. The `/verify` and `/trk` skills use it. Measurements:
[docs/token-usage.md](../../docs/token-usage.md#before-and-after).

Needs Node 22.18 or later (it runs the TypeScript directly), plus whatever the steps need (.NET SDK, Docker, `gh`).
No dependencies.

## Local steps

```bash
node tools/verify/run.ts                          # every step except e2e, in order, stops at the first failure
node tools/verify/run.ts backend frontend:test    # groups or single steps
node tools/verify/run.ts --keep-going             # run the rest after a failure
node tools/verify/run.ts --port 5097 smoke        # smoke test on a free port (other sessions hold :5080, :5091)
node tools/verify/run.ts e2e                      # Playwright with the line reporter (opt-in)
```

| Step | Command (folder) |
| --- | --- |
| `backend:restore`, `backend:build`, `backend:test` | `dotnet restore`, `dotnet build --no-restore`, `dotnet test --no-build` (`backend`) |
| `frontend:install`, `frontend:lint`, `frontend:test`, `frontend:build` | `npm ci`, `npm run lint`, `npm test -- --reporter=dot --silent=passed-only`, `npm run build` (`frontend`) |
| `tools:install` | `npm ci` in `tools/doc-checks` (the only tool with dependencies), without Mermaid's headless Chrome (`PUPPETEER_SKIP_DOWNLOAD`) |
| `tools:types`, `tools:test` | `tsc -p` and `node --test` for `tools/notion-import`, `tools/token-usage`, `tools/verify`, `tools/doc-checks` |
| `smoke:infra` | `docker compose up -d --wait` |
| `smoke:api` | starts the API with `dotnet run --urls http://localhost:<port>`, waits up to 180 s for `/api/v1/health` to say `ok` and checks it is still running, then stops it and its child processes (also on Ctrl+C); refuses a port where anything listens on 127.0.0.1 or ::1 |
| `e2e:playwright` | `npx playwright test --reporter=line` (`frontend`; Playwright starts the API and dev server) |

Exit code 0 when every chosen step passed, 1 otherwise. On Windows a runner killed without a signal (a stopped
background command) cannot stop the API it started: look for `Trekky.Api.exe` on that port and stop it.

## CI checks of a PR

```bash
node tools/verify/run.ts ci 92                  # current state of PR #92's checks
node tools/verify/run.ts ci 92 --wait           # poll every 30 s, silently, until none is pending (--timeout 30 minutes)
```

It prints one line per check state. For each failed GitHub Actions check it fetches
`gh run view --job <id> --log-failed`, saves it, and prints each failing step's summary. Exit code 0 when every check
passed, 1 when one failed, 2 while some are pending (or none are reported yet). With `--wait`, a PR without checks yet
counts as pending; a first `gh` call that fails (wrong PR, repo or login) ends it at once, later ones after 3 in a row. `--repo owner/name` is passed to `gh` when the checkout's remote is not
enough.

## Options

- `--lines <n>`: at most this many lines per failure (default 60).
- `--logs <dir>`: where the logs go (default `<temp>/trekky-verify/<repo folder name>`, one `<step>.log` per step,
  overwritten on the next run; `ci-<job id>.log` for CI).

## What a failure summary keeps

| Reader | Used for | Keeps |
| --- | --- | --- |
| dotnet build | `dotnet build`, `publish` | each MSBuild error or warning once (MSBuild prints them twice; any code such as `CS0029`, `xUnit1031`, `NU1903`, or none), without the project suffix, and the result line; the tail if it finds only warnings |
| dotnet test | `dotnet test` | build errors, every failed test with its message (blank lines included, at most 40 lines) and first 5 own stack frames (reflection and xUnit frames left out), a test host crash with the 15 lines after it, the `Failed!` totals |
| Vitest | `npm test`, `vitest` | from the "Failed Tests" (or "Failed Suites", "Unhandled Errors") banner to the totals; a long failure keeps its first 16 lines and its code frame, cutting Testing Library's DOM dump. A failing test's own console output is printed before that banner, so it is only in the log |
| Playwright | `playwright test`, `npm run e2e`, CI's "Run Playwright" | from the first numbered failure to the end, without progress lines |
| node --test | `node --test` | the "failing tests" section, without Node's internal frames |
| head | ESLint, tsc, `npm run build` | their output from the start (they print only problems) |
| tail | anything else (`npm ci`, `docker compose`, the API) | the last 40 lines |

When the details pass `--lines`, the summary still ends with every failed test's header line and the totals (up to 30
more lines), so no failure goes unnamed. All of them drop colour codes, npm's banner and GitHub's group markers, and make paths under the repo relative. When
a reader finds nothing it knows (say, the test host crashed), it falls back to the last 40 lines.

## Checks

```bash
cd tools/verify
npm test                                      # node:test, from this folder
../../frontend/node_modules/.bin/tsc -p .     # strict type check with the frontend's TypeScript
```

The fixtures in `fixtures/` are trimmed real logs from deliberately failing runs, with the repo path replaced by
`C:\repo\trekky`. CI runs both checks (`.github/workflows/ci.yml`, frontend job).
