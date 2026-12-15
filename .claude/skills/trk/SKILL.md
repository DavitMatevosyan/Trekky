---
name: trk
description: Start, implement and finish one Trekky TRK task end to end — branch, implement, test, verify, review, commit, push and open the PR. Use when Davit says "do TRK-n", "start TRK-n" or "next TRK".
---

# Work one TRK

## 1. Pick the TRK

- One TRK per session (TREK-95): every request resends the whole conversation, and a TRK that starts after another one
  in the same session carries all of it along (43% of input in the TREK-91 baseline). If this session already worked
  on another TRK, suggest `/rename <TRK>` and `/clear` before starting (step 8).
- Use the key Davit gives. "Next TRK" = the lowest unchecked TRK on the Notion task list, or after the TRK-21 switch the next item in To Do on the `TREK` board in Trekky (ADR-0016: its key `TREK-<n>` replaces `TRK-<n>` in the branch, commit and PR below). Never skip ahead or invent a key.
- Restate the TRK's goal and acceptance criteria in two or three lines. If it is unclear or needs a decision, ask before writing code.
- Check whether it can build and run on its own. If it depends on a later TRK to be buildable, propose combining them and wait for Davit's yes.
- Always say which effort level the TRK needs, in one line with the restatement (TREK-93). Only Davit can change the
  session's level, so add the command (`/effort <level>`) for him to run:
  - **medium** (the models' default): routine TRKs such as docs, tooling, small UI or API changes that follow an
    existing pattern, and bug fixes with a clear cause.
  - **high**: design-heavy TRKs such as a new module or entity, an ADR, a migration, auth, roles, tenancy/RLS, a
    cross-module contract, or a bug whose cause is unknown.
  - Never **max** or **xhigh** by default: suggest them only after a high-effort attempt fell short.

## 2. Branch

```bash
git fetch Trekky
git switch --no-track -c TRK-<n>-<short-description> Trekky/dev
```

Branch from `Trekky/dev`, not local `dev`: merges happen on GitHub, so local `dev` falls behind.

## 3. Implement

- A TRK that changes several files across areas (backend and frontend, a new module, an ADR with code) starts in plan
  mode (`EnterPlanMode`, or Shift+Tab): read what it needs, write the plan, then edit once Davit accepts it. A plan
  costs less than undoing a wrong approach. A small change in one area skips it.
- Follow CLAUDE.md, and the CLAUDE.md of each folder you change (`backend/`, `frontend/`, `desktop/`, `tools/`,
  `deploy/`): module boundaries, `org_id` + RLS, activity events via outbox, `/api/v1`, problem details.
- Smallest change that meets the TRK. Nothing from later versions.
- Write or update tests alongside the code (use the `test-writer` agent for larger sets).
- A decision that sets a rule → write an ADR with `/adr`.

## 4. Verify and review

- Run `/verify` (its quiet runner, `node tools/verify/run.ts`). Fix every failure; while fixing, rerun only the failed
  step or a single test, then the whole runner once more.
- Run the `code-reviewer` agent on the diff. Fix every "must fix" finding. It runs on Sonnet (its frontmatter).
- **Risky TRKs also get an Opus review** (Agent tool `model: "opus"`, ADR-0037), in this order:
  1. Review on Sonnet and fix until it reports no must-fix finding.
  2. Run one review on Opus on the exact tree to be committed.
  3. If Opus reports a must-fix finding, fix it, then review the fixed tree on Opus again. Push only after an Opus
     review with no must-fix finding.
  4. Later fix commits on the open PR follow the same rule when they touch a risky area.

  Risky means the diff changes:
  - **who may do what**: policies, roles, token or claim handling, sign-in, the Identity module, OpenIddict;
  - **tenancy**: `org_id`, RLS, `ITenantContext`, a raw SQL query;
  - **a migration**;
  - **money**: anything that bills, calls a paid service or adds a hosted one;
  - **exposure**: `deploy/` (Caddy, Tailscale Funnel, Compose), CORS, CI workflows and repository secrets, the desktop
    updater and its signing key, a new or bumped package;
  - **security**: secrets, crypto, input that reaches SQL, a shell, a file path or HTML;
  - **the assistant (ADR-0031)**: the Tauri shell starting processes, the MCP server and its tools.

  A new endpoint that only names an existing policy is not risky for that reason alone. Say in the PR's verification
  section which models reviewed and why.
- Hand log digging to the `triage` agent (Haiku) when a failure's cause isn't in the runner's summary or a search
  spans many files: it returns a few lines instead of the raw output.
- After any change, including fixes for review findings, run both again (and the Opus review for a risky TRK). The tree you commit must be the one that passed. This applies to every push, including later fix commits on an open PR.

## 5. Commit

```bash
git status                       # stage only the files that were reviewed
git add <reviewed files>
git commit -m "TRK-<n>: <what changed and why>" -m "<body: details, trade-offs, follow-ups>"
```

- A fix for this TRK found later stays under the same key.
- Never stage secrets, local config (for example `.env` or `.claude/settings.local.json`) or files the review did not see. Avoid `git add -A`.

## 6. Push and open the PR (ADR-0013)

- Push only if `/verify` passed and the `code-reviewer` agent reported no must-fix findings (for a risky TRK, on Opus too, step 4), all on the exact tree being committed. If anything could not be run, do **not** push; tell Davit what is missing.
- `git push -u Trekky TRK-<n>-<short-description>`: TRK branches (`TRK-<n>-…`) only. Never `dev`, `staging` or `main`, never `--force`, never rewrite commits already on the remote.
- Open the PR with `gh pr create --repo DavitMatevosyan/Trekky --base dev --head TRK-<n>-<short-description>`. If the PR already exists, the push updates it; use `gh pr edit` to update its description. The description lists what changed, the verification results, and anything Davit should check by hand. It ends with the Claude Code attribution line.
- Wait for CI with `node tools/verify/run.ts ci <PR> --wait` as a background command: it prints nothing while it
  waits, then one line per check state and, for each red check, only its failing steps' summary (from
  `gh run view --job <id> --log-failed`; the full log goes to the file it names). Don't use `gh pr checks --watch`
  (a table on every poll) or `gh run view --log` (the whole run). For a red E2E check, the `playwright-report`
  artifact's trace says more than the log. When the summary doesn't show the cause, send the `triage` agent to dig.
- Run the manual verification below and post its comment (ADR-0012), wait for every required check to be green, then check `gh pr view <PR> --json state`. If Davit closed the PR, don't merge: stop and ask (ADR-0032). If it is still `OPEN`, merge it yourself, pinned to the reviewed commit: `gh pr merge <PR> --repo DavitMatevosyan/Trekky --squash --match-head-commit <full 40-character sha of the reviewed commit> --subject "TREK-<n>: <title> (#<PR>)"` (ADR-0023). If GitHub answers with an error, run `git fetch Trekky` and check `git log Trekky/dev` (or `gh pr view <PR> --json state,mergeCommit`) before any retry. Never `--admin`.
- After the merge into `dev`, move the `TREK` item to Done with Claude's bot account (TREK-49). Its client credentials
  are kept outside the repo; never print the secret. Get a token with `client_credentials`, then
  `GET /api/v1/work-items/by-key/TREK-<n>` (ETag), then `POST /api/v1/work-items/{id}/status` `{"to": ...}` with
  `If-Match`, one step at a time: `todo` → `in_progress` → `in_review` → `done`. When the last child of an epic is
  Done, move the epic too, and tell Davit what you moved. For old `TRK` keys, tick the Notion checkbox. Then remove the worktree.

### Manual verification (ADR-0012, TREK-94)

Every PR gets one, right after it is opened: the real flow on the committed tree against the local stack, with
screenshots. The browser is the Playwright CLI that comes with the e2e Playwright (`frontend/node_modules`, pinned by
its `package-lock.json`). There is no Playwright MCP server: the CLI writes snapshots and screenshots to disk, and
Claude reads only what it needs (about 40% cheaper on the same run, `docs/token-usage.md`).

```bash
# Bash tool (not PowerShell), from the repo root; one call can chain several steps
pw="frontend/node_modules/.bin/playwright cli -s=trek-<n>"     # own session name: other sessions run browsers too
$pw open http://localhost:5173/login
$pw snapshot | grep -iE 'textbox|button'     # element refs (e12) for fill/click; filter instead of reading it all
$pw fill e12 "uitest-trek<n>-a@example.com" && $pw click e20
$pw find "Board"                             # search the page instead of a full snapshot
$pw screenshot --filename=<scratchpad>/trek-<n>/01-<what-it-shows>.png
$pw close
```

- The `playwright-cli` skill (`.claude/skills/playwright-cli`) lists every command. Read only the part you need, or
  use `$pw <command> --help`. Where it says `playwright-cli`, use `$pw`. Never follow its `npm install -g
  @playwright/cli` hint: that package is not pinned and needs an alpha Playwright. After a Playwright bump, run `frontend/node_modules/.bin/playwright cli install
  --skills` from the repo root and commit the changed skill. `.playwright/cli.config.json` picks Playwright's own
  Chromium (`npx playwright install chromium` in `frontend`, as for e2e), so the run is the same on Windows and in
  cloud sessions.
- Actions such as `open`, `click` and `fill` only link the snapshot file in `.playwright-cli/` (gitignored). `snapshot`
  and `find` print it, so narrow them: `find <text>`, `snapshot <ref>`, `--depth=<n>`, or pipe through `grep`.
- Screenshots: the viewport at CSS size (no `--hires`), and `--full-page` only when the check needs it. Save them in
  the scratchpad, not the repo. Read each one once to check it shows what its name says and nothing private (the repo
  is public).
- API-only TRK: run the flow in the web app, then show the real API response in the browser. The tab keeps its tokens
  in memory only (ADR-0003), so do it in one `run-code`: start `page.waitForRequest` for an `/api/v1` request, then
  make the page send one (click a link in the app), take its `authorization` header, fetch the endpoint with it,
  render the JSON on the page, and return nothing (`run-code` prints its return value). Never use `requests`,
  `request` or `request-headers` there: they print the header. The token must never appear in a screenshot or in
  the output.
- Push the images to `ui-evidence` and post the comment as ADR-0012 says. The skill's
  `references/pr-attachments.md` (`gh pr comment --attach`) does not apply here. Then clean up: `$pw close`, delete the
  screenshots and `.playwright-cli/`, delete your `uitest-trek<n>-…` users and their orgs, and stop the API and
  dev server you started. Never use `close-all` or `kill-all`: they also stop other sessions' browsers.

## 7. Stop at `dev` (ADR-0032)

- The TRK is finished once it is merged into `dev`. Don't open `dev` → `staging` or `staging` → `main` PRs, deploy `main` to the home host, or tag a desktop release. Promotions stay paused until Davit asks to restart them.
- In the final report, say that the work is on `dev` only: the home host runs `main`, and installed desktop apps use it as their server.
- When Davit restarts promotions, ADR-0032 lists what the first promotion must check: the `main..dev` log and diff, new migrations, a fresh backup, then deploy and check.

## 8. End the session (TREK-95)

- Once the TRK is merged and reported, the session is done. End the report with what to run:
  `/rename TREK-<n> <short title>` (so `/resume` finds it later), then `/clear`, then "next TRK". Don't start the next
  TRK in this session, and don't hand it to a subagent: Davit restarts it himself.
- While a PR waits for CI, wait in the background (`ci <PR> --wait`), not by starting other work in the same session.
- Don't leave a long session idle for hours and pick it up again: after the prompt cache expires, the next request
  writes the whole context again. Finish or `/clear` instead. If a session must stop mid-TRK, say where it stands
  (branch, last `/verify` and CI result, PR, open findings) so a fresh session can continue from that.
- CLAUDE.md's "Compact instructions" say what a compaction keeps. A TRK that needs a compaction is a sign that it is
  too large or the session ran too long.
