# Token usage (TREK-90)

Where Claude's tokens go when it works on Trekky, measured before the TREK-90 changes, so each change can show what it
saved. Every task in TREK-90 records its before and after numbers in the [log](#before-and-after) at the end, in the
same PR.

## How to measure

The numbers come from Claude Code's own session transcripts on this machine (`~/.claude/projects/<folder>/*.jsonl`,
subagents in `<session>/subagents/`). Every API response there carries its token usage, model and git branch.
`tools/token-usage` adds them up:

```bash
cd tools/token-usage
node usage.ts --since 2026-11-20 --until 2026-11-26   # one week, all TRKs
node usage.ts --trk TREK-92                           # one TRK, every session that worked on it
node usage.ts --json > usage.json                     # every field, for your own comparisons
```

It prints Markdown tables: totals, by model, main loop against each subagent type, by TRK, and the tool outputs that
fill the context. See [its README](../tools/token-usage/README.md) for every option.

What the columns mean:

- **Input (all)**: every input token sent: uncached, cache writes and cache reads. **Avg context** is that per request.
- **Cache hit**: the share of input read from the prompt cache. Cache reads cost a twentieth of normal input on
  Opus 5.5, so a falling hit rate is a cost even when the token count stays the same.
- **API-price eq.**: tokens weighted at API prices (`tools/token-usage/prices.json`). This is not a bill (a Claude
  plan is not charged per token). It folds cheap cache reads, cache writes, output and the model into one number that
  can be compared before and after.
- **Input by source** (approximate):
  - **start prefix**: what the session's first request held (system prompt, tool definitions, CLAUDE.md, memory,
    skill list), sent again with every request;
  - **carried over**: what a TRK inherited from earlier work in the same session, on another branch;
  - **tool outputs**: command and tool results, once and on every later request that reads them again;
  - **conversation**: the rest (prompts, Claude's replies, the file contents in Write and Edit calls, reminders).
- **Tool output: Carried**: an output's tokens times the later requests on the same branch that read it again from
  the cache. A 2k-token log read early in a 300-request session costs about 600k tokens of cache reads; this column
  ranks what outputs really cost. With `--since`, `--until` or `--trk`, only re-reads by requests inside the window
  count.

Two views in Claude Code itself complete the picture. Neither can be read from a script:

- `/context` at the start of a session lists what the start prefix is made of (system prompt, tools, MCP tools,
  memory files, skills). Run it when a change targets the prefix (TREK-94, TREK-95, TREK-96).
- `/usage` shows plan usage, split by skill, subagent, plugin and MCP server, with its own recommendations. It covers
  all projects on the account, not only Trekky.

### Measuring a TREK-90 task

The TRK is read from the git branch of the session's working folder, so:

- Start the session in the TRK's worktree, or switch the checkout the session runs in to the TRK branch before the
  work starts. Work done in a worktree from a session in the main checkout counts under the main checkout's branch.
- After a merge, switch the main checkout back to `dev` (or end the session). Otherwise everything after the merge
  still counts under the merged TRK. TREK-98's own numbers are mixed for this reason: a quarter of its requests came
  after its merge, and this TREK-91 work counted under it too.
- Compare like with like: a TRK of the same kind, in a session of its own, against the baseline rows below.

### Limits

- Only Claude Code CLI sessions on this machine count: not cloud sessions, other machines or claude.ai chats.
- Tool output tokens are estimated at 4 characters per token and 1,600 per screenshot. When the estimate is larger
  than the input left for it, the report says so and the split is unreliable.
- Re-reads ignore cache expiry: a request after a long pause writes the cache again instead of reading it, and it is
  still counted as a re-read. A session that goes back to an earlier branch counts that branch's old outputs as
  re-reads again.
- The default reads every transcript folder whose name starts with this repo's path, so a sibling folder such as
  `trekky-host` counts too. Use `--dir` to choose folders.
- The transcript format belongs to Claude Code and can change. The tool skips records it does not know, so check that
  the totals look plausible after a Claude Code update.

## Baseline (2026-11-27)

All sessions ran on Claude Opus 5.5 (subagents too, except the built-in web-fetch one on Haiku 5.5). Data: 26 local
sessions in this repo from 2026-10-26 to 2026-11-26. Shares are rounded.

| Period or TRK | Days | Sessions | Requests | Subagent runs | Input (all) | Avg context | Output | Cache hit | API-price eq. | Input by source: prefix / carried over / tool outputs / conversation | Subagents |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- |
| One week | 2026-11-20..26 | 5 | 563 | 16 | 74.5M | 132k | 506k | 96% | $44.40 | 38% / 28% / 10% / 24% | general-purpose 9× $7.89, code-reviewer 5× $5.21, web-fetch 2× $0.03 |
| TREK-81 (small UI fix) | 2026-11-23 | 1 | 74 | 2 | 7.5M | 102k | 36k | 98% | $2.91 | 49% / 17% / 12% / 22% | code-reviewer 1× $0.38, web-fetch 1× $0.01 |
| TREK-53 (list filter bar, early in its session) | 2026-11-18 | 1 | 110 | 1 | 18.0M | 164k | 114k | 97% | $9.95 | 30% / 9% / 20% / 42% | code-reviewer 1× $1.99 |
| TREK-58 (themes across the app, three TRKs later in the same session) | 2026-11-18..19 | 1 | 96 | 1 | 40.6M | 423k | 75k | 98% | $15.56 | 10% / 78% / 4% / 8% | code-reviewer 1× $1.78 |
| TREK-59 (status tones, UI feature) | 2026-11-19..23 | 3 | 114 | 9 | 29.0M | 254k | 205k | 97% | $14.50 | 21% / 69% / 3% / 7% | general-purpose 8× $5.01, code-reviewer 1× $0.57 |
| TREK-35 (largest, desktop app) | 2026-11-13..19 | 5 | 1094 | 10 | 411.1M | 376k | 937k | 99% | $135.96 | 12% / 38% / 12% / 39% | code-reviewer 10× $13.13 |
| All history | 2026-10-26..11-26 | 26 | 3917 | 57 | 1071.8M | 274k | 3.8M | 98% | $420.54 | 17% / 43% / 10% / 30% | code-reviewer 46× $50.22, general-purpose 9× $7.89, web-fetch 2× $0.03 |

Context at session start: 55k tokens (median of the first requests). Compactions: 2 in all history.

Tool outputs by what they cost (all history, the largest rows; "Output" counts each result once, "Carried" counts
every later re-read):

| Tool | Calls | Output | Carried | Share of carried |
| --- | ---: | ---: | ---: | ---: |
| Bash: cat | 280 | 389k | 18.8M | 17% |
| Read | 487 | 676k | 16.3M | 15% |
| Bash: sed | 230 | 199k | 11.4M | 11% |
| mcp:claude_ai_Notion | 61 | 113k | 7.1M | 7% |
| Bash (no command name: variables, quoted paths) | 176 | 61k | 6.1M | 6% |
| mcp:playwright | 321 | 67k | 6.0M | 6% |
| Bash: grep | 281 | 140k | 6.0M | 6% |
| Bash: python | 257 | 44k | 5.3M | 5% |
| Bash: shell loop | 84 | 75k | 3.3M | 3% |
| Bash: git diff | 84 | 198k | 3.0M | 3% |
| Bash: ls | 79 | 55k | 2.3M | 2% |
| Bash: git status | 112 | 164k | 2.3M | 2% |
| All build, test and CI commands together (dotnet build/test/restore/run, npm ci/test/run, npx vitest/playwright/tsc, gh run/pr) | 409 | 66k | 4.1M | 4% (each under 1%) |

### What the baseline says

- **Cache reads are almost all of the input (98%).** Cost follows context length times the number of requests, so
  the levers that shorten sessions and keep the context small matter most.
- **Context carried over from an earlier TRK in the same session is the largest share (43%).** TREK-53, 54, 56 and
  58 ran one after another in one session: carried-over context grew from 9% of the first one's input to 78% of the
  fourth one's, and its average context from 164k to 423k tokens. That is the TREK-95 lever (one TRK per session,
  `/clear` after a merge).
- **The start prefix is 55k tokens and 17% of input** (38% in the last week, which had shorter sessions). TREK-94
  (Playwright MCP out), TREK-95 (lean CLAUDE.md) and TREK-96 shrink or grow it; `/context` shows its parts.
- **Build, test and CI output is small (4% of carried tool tokens).** Claude Code already shortens long command
  output. The outputs that cost most are file reads (`cat`, `Read`, `sed`: 43%). TREK-92 should measure what it
  saves before adding hooks or rtk.
- **Subagents are 14% of the API-price equivalent** (30% in the last week). code-reviewer runs on Opus 5.5 at about
  $1.10 a run. Moving it to Sonnet 5.5 (half the price per token) is the TREK-93 lever.

## Before and after

Each TREK-90 task adds its row in its own PR: what it measured, the baseline value and the value after the change,
taken with `node usage.ts` on comparable sessions (or `/context` for the start prefix).

| Task | PR | Measure | Before | After |
| --- | --- | --- | --- | --- |
| TREK-92 Trim tool output | `TREK-92-quiet-tool-output` | Characters of build, test and CI output Claude reads per run (≈ 4 per token); [details](#trek-92-build-test-and-ci-output) | Green `/verify`: 21.6k. A failing CI check: 111k. A failing local test run: 2.0k (.NET) to 9.7k (Vitest) | Green: 0.5k. Failing CI check: 1.1k. Failing local tests: 0.6k to 1.1k |
| TREK-93 Model and effort per subagent | `TREK-93-subagent-models` | code-reviewer API-price eq. per run, same diff and prompt; [details](#trek-93-model-and-effort-per-subagent) | Opus 5.5: $0.69 on average (3 runs; $1.10 in the baseline history) | Sonnet 5.5, high effort: $0.25 on average (−64%); every seeded must-fix found (cases B and C), the same real bugs as Opus in case A |
| TREK-94 Playwright CLI instead of MCP | `TREK-94-playwright-cli` | One UI evidence run (sign up, project, task, 3 screenshots), same prompt, Sonnet 5.5; [details](#trek-94-playwright-cli-instead-of-the-mcp) | Playwright MCP: 17 requests, 941k input, $0.38 | Playwright CLI: 10 requests, 518k input, $0.23 (−39%) |
| TREK-95 Session habits, lean CLAUDE.md | `TREK-95-session-habits` | Input tokens of a session's first request, `claude -p` in the repo root; [details](#trek-95-session-habits-and-a-lean-claudemd) | 45,932 (root CLAUDE.md: 139 lines, 15.0k characters) | 45,008 (−924, −2.0%; root CLAUDE.md: 112 lines, 12.0k characters). The one-TRK-per-session habit targets the 43% carried over; check it on the next TRKs |
| TREK-96 Code intelligence plugins | `TREK-96-lsp-plugins` | API-price eq. of 3 navigation questions, one headless run each, Opus 5.5; [details](#trek-96-lsp-code-intelligence-plugins) | Plugins off: $1.02, all answered with grep | Plugins on: $0.89 with 0 LSP calls (noise); LSP required: $1.12. Not adopted (ADR-0041) |
| TREK-97 Token rules for agent orchestration | `TREK-97-token-rules-agent-orchestration` | API-price eq. of one whole TRK, to set the v1.2 budgets; [details](#trek-97-token-rules-for-agent-orchestration) | No budget: recent TRKs cost $2.54 to $17.45 (median $8.74) with the main loop on Opus | Rules only (ADR-0042): $15 a story, $15 per story plus $15 for the orchestrator per epic run, to be checked on the first v1.2 epics |

### TREK-92: build, test and CI output

`/verify` and `/trk` now run [tools/verify](../tools/verify/README.md): every command's full output goes to a log
file, and Claude reads one line per passing step and, for a failure, only the lines needed to fix it. CI failures are
read with `gh run view --job <id> --log-failed` and summarized the same way.

Measured on 2026-11-28 on this machine: the commands `/verify` ran before (unpiped), against the runner's console
output, on a green tree and on deliberately broken ones. Every failure summary still names the file, line, test and
message. The runner's tests check this on the .NET, Vitest and CI logs below and on made-up cases (blank lines and
"aborted" inside a message, a test host crash, analyzer errors, more failures than the line cap).

| Run | Before (characters) | After (characters) |
| --- | ---: | ---: |
| Green `/verify` (backend, frontend; the runner also checks the tools and the API) | 21,612 | about 470 |
| `dotnet build`, one compile error (MSBuild prints it twice) | 6,897 | 154 |
| `dotnet test`, two failed tests | 1,990 | 1,075 |
| Vitest, one failed test (React's `act()` warnings from passing tests made up most of the log) | 9,748 | 599 |
| ESLint, three problems / `tsc`, two errors | 484 / 243 | 407 / 190 |
| A failed CI check (Vitest, Testing Library DOM dump; run 46011632179): `gh run view --log` / `--log-failed` | 398,580 / 111,198 | 1,101 |

What this means against the baseline: build, test and CI output was 0.33% of all input tokens (3.8M of 1,152M), and
its average output was about 184 tokens per call, because Claude Code shortens long outputs and earlier sessions
often piped them through `tail`. The saving per session is small. The runner is still worth having for the cases the
history hides: a failing CI check that would otherwise put ~28k tokens into the context for the rest of the session,
and a red `/verify` whose error sits outside a `tail`. Check the Bash build, test and CI rows of
`node usage.ts --trk <n>` for the next TRKs to confirm they stay small.

Not done, and why:

- **No PreToolUse hook that rewrites test commands.** The skills call the runner, and a full raw run is now an
  exception. A hook that silently changes the command Claude asked for would make a failing run harder to understand,
  and the 0.33% share does not pay for that.
- **rtk (Rust Token Killer) not adopted.** It only filters Bash output, not Read or Grep. All Bash and PowerShell
  output together is 7.9% of input, so even removing all of it would save under 8%. Most of that is file reading
  through `cat` and `sed` (28% of carried tool tokens), where rtk's compression changes the text Claude later has to
  match exactly in Edit. Build, test and CI output, the part it shortens safely, is now handled by the runner. It was
  evaluated from these transcript numbers, without installing the unaudited binary (TREK-90: only adopt what a
  measurement justifies). Reading files with Read and a line range instead of `cat` is the larger lever (TREK-95).

### TREK-93: model and effort per subagent

`code-reviewer` and `test-writer` had no `model:` field, so they ran on the session's model (Opus 5.5). Now (the
frontmatter uses the aliases `sonnet` and `haiku`, which were Sonnet 5.5 and Haiku 5.5 on 2026-12-01 and move to
newer versions when those ship):

| Agent | Model, effort | When |
| --- | --- | --- |
| `code-reviewer` | Sonnet, high | every review; a risky TRK (auth, tenancy, migrations, money, exposure, security, the assistant) also gets an Opus review on the tree that is pushed (`/trk` step 4) |
| `test-writer` | Sonnet, medium | tests follow the repo's existing patterns |
| `triage` (new) | Haiku, low (whether Haiku honours the effort setting was not checked) | log digging, CI failure triage, broad searches; returns at most 15 lines. Built-in Explore runs on the Opus alias (Claude Code docs, 2026-12-01), so `triage` is the cheap choice when a summary is enough |

`/trk` names the session's effort level for each TRK (medium for routine ones, high for design-heavy ones, never
xhigh or max by default). Only Davit sets it, with `/effort`.

**Quality check (2026-12-01).** The same review prompt, once on Opus 5.5 (as before) and once on Sonnet 5.5 at high
effort, on three real TRK diffs applied to their parent commit:

| Case | Must-fix bugs in the diff | Opus 5.5 | Sonnet 5.5, high |
| --- | --- | --- | --- |
| A: TREK-92 as it was before its review | the two real must-fix bugs that review found: a .NET failure summary cut at a blank line or at the word "aborted"; MSBuild analyzer errors (`error xUnit1031`) hidden behind a warning | the "aborted" half of the first, as should-fix; missed the second. Found a new real issue: `ci --wait` can read the previous commit's checks right after a push | both halves of the first, as should-fix; missed the second. Found a new real issue: CI steps are classified by a title that includes the job name |
| B: TREK-48 (members), two seeded bugs | removal no longer revokes the member's sessions; the last-Owner lock counts removed Owners | both, must-fix, with failure scenarios; also showed why the existing test could not catch the first | both, must-fix, with failure scenarios and the missing tests |
| C: TRK-18 (comments), two seeded bugs | no RLS policy on the new table; no activity event when a comment is added | both, must-fix | both, must-fix |

| Run | Requests | Input (all) | Output | API-price eq. | Time |
| --- | ---: | ---: | ---: | ---: | ---: |
| A Opus / Sonnet | 6 / 7 | 196k / 239k | 14.9k / 9.8k | $0.58 / $0.25 | 4.0 / 2.4 min |
| B Opus / Sonnet | 15 / 11 | 955k / 438k | 12.0k / 8.4k | $0.89 / $0.29 | 4.2 / 3.4 min |
| C Opus / Sonnet | 12 / 9 | 576k / 274k | 9.6k / 6.1k | $0.61 / $0.21 | 3.9 / 2.5 min |
| Total | 33 / 27 | 1,727k / 951k | 36.5k / 24.3k | $2.08 / $0.75 | |

What it shows:

- On the seeded rule breaks that matter most (authorization, tenancy, activity log), Sonnet at high effort found
  every one, as must-fix, as Opus did. It costs about a third, and it is faster.
- Opus wrote more and deeper should-fix findings (why a test could not catch a bug, OpenAPI gaps, paging edge cases).
  That depth is why the last review of a risky TRK stays on Opus.
- Neither model reliably finds a subtle parsing bug in one run. A fresh Opus run missed half of what TREK-92's own
  Opus review had found, and each model found a different real issue the other missed. One review is a sample, not
  a guarantee: the tests and the fix-and-review-again loop stay the safety net.
- The issues both runs found in what TREK-92 merged are fixed under TREK-92 (a follow-up PR).

`triage` check (one sample): asked where a request's tenant is set, from the token's `org_id` claim to Postgres's `app.org_id`, it
returned the six-step chain with correct `file:line` references (spot-checked) in 16 seconds, on Haiku 5.5: 5
requests, 108k input, 2.9k output, $0.01.

The replayed Opus runs ($0.69) cost less than the baseline's average run ($1.10) because they were single, fresh
reviews: in real TRKs a review is often resumed for a second or third round, and each round reads the earlier ones
again. So compare like with like: after the next 2-3 TRKs, compare the `code-reviewer` rows of
`node usage.ts --trk <n>` with the baseline's $1.10 a run on Opus.

### TREK-94: Playwright CLI instead of the MCP

Browser checks and UI evidence (ADR-0012) used the Playwright MCP server (`.mcp.json`, `@playwright/mcp`). Every
action returned the page's accessibility snapshot into the context, and screenshots came back inline. Now `/trk`
uses the Playwright CLI: `playwright cli`, which ships with the e2e suite's `@playwright/test` (1.64.1, pinned by
`frontend/package-lock.json`). Its skill is in `.claude/skills/playwright-cli`, written by `playwright cli install
--skills`, and `.playwright/cli.config.json` picks Playwright's own Chromium. `.mcp.json` is gone.

The TRK asked for the separate `@playwright/cli` package. It ships the same CLI (one help line differs) but depends on
an alpha build of `playwright-core` (0.1.25 needs 1.66.0-alpha). The copy inside the e2e Playwright adds no package,
uses a stable release, and moves with the e2e version.

**Measurement (2026-12-03).** One evidence run on the local stack: sign up, create a project and a task, then
screenshot the task, the board and the list, and look at each screenshot once. Two fresh subagents ran the same
prompt on Sonnet 5.5, one allowed only the MCP tools and the other only the CLI through Bash. Both passed every step.

| Run | Requests | Tool calls | Input (all) | Cache writes | Output | Tool output (characters) | API-price eq. | Time |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Playwright MCP | 17 | 28 | 941k | 65.7k | 2.6k | 18.9k (snapshots 14.5k) + 3 images | $0.38 | 42 s |
| Playwright CLI | 10 | 12 | 518k | 39.1k | 2.5k | 8.9k + 3 images | $0.23 | 82 s |

What it shows:

- The CLI run cost 39% less, mostly because it needed fewer requests. One Bash call chained several actions and
  filtered the snapshot with `grep` or `sed`. The MCP returns one snapshot per action and loads its tool schemas
  through tool search (the larger cache writes).
- The CLI run took longer (82 s against 42 s): each CLI call starts a Node process and talks to the browser daemon.
  Wall time is not what TREK-90 optimizes.
- The start prefix barely changes. This Claude Code version defers MCP tools, so the prefix held only the server's
  23 tool names, now replaced by one skill line. The saving is per run, not per session.
- This is one sample per tool. The CLI run used `@playwright/cli` 0.1.25, before the switch to the bundled copy, which
  has the same commands and output. Check the next TRKs' evidence runs with `node usage.ts --trk <n>`.

### TREK-95: session habits and a lean CLAUDE.md

The baseline's largest share of input (43%) was context carried over from an earlier TRK in the same session. TREK-95
answers it with habits, written into `/trk`:

- **One TRK per session.** Step 1 suggests `/rename` and `/clear` when the session already worked on another TRK. The
  new step 8 ends every merged TRK with `/rename TREK-<n> …`, `/clear`, then "next TRK". The next TRK no longer
  starts in the same session while a PR waits for CI.
- **No long idle sessions.** A request after the prompt cache expires writes the whole context again, so a session is
  finished or cleared rather than picked up hours later.
- **Plan mode for TRKs across several areas**, so a wrong approach is caught before the edits.

CLAUDE.md:

- The root file went from 139 to 112 lines (ADR-0040). The commands of each area, the C# and TypeScript conventions
  and the code recipes for tenancy and the outbox moved to `backend/`, `frontend/`, `desktop/`, `tools/` and `deploy/` CLAUDE.md
  files. Claude Code loads one of those only when it works on a file in that folder. Every rule stayed: the
  non-negotiables, the architecture rules and the scope are still in the root file, and each moved rule is in its
  folder's file. `code-reviewer` and `test-writer` now read the folder files of the areas they work on, because a
  reviewer that only reads the diff would not load them by itself.
- A new "Compact instructions" section says what a compaction keeps: the TRK, branch, files changed, `/verify` and CI
  results, the PR, open review findings and Davit's decisions.

Idle work (checked on 2026-12-15): no scheduled tasks, local or in the cloud; goal check-ins only run for a goal that
was set. The new `.claude/settings.json` turns off idle compaction, which spends tokens on a session nobody is using:

| Setting | What it does | Why off |
| --- | --- | --- |
| `idleCompaction: false` | compacts a long conversation you stepped away from | with one TRK per session, an idle long session should be cleared, not summarized. The trade-off: a long session resumed after a break writes its whole context to the cache again |

`precomputeCompactionEnabled` (a background compaction summary) is not set: the installed Claude Code lists it among
its user-level keys, and a project file could not be shown to change it. Prompt suggestions and the session recap stay
on: they help Davit pick up a session after a break. Their cost was not measured; turn them off in `.claude/settings.json` (`promptSuggestionEnabled`, `awaySummaryEnabled`) if a
later measurement shows they cost much.

**Measurement (2026-12-15).** `claude -p "Reply with the single word OK." --output-format json` from the repo root,
twice on each tree (the second run reads the cache). The input of that one request is what every request of a session
starts with: system prompt, tools, CLAUDE.md, memory and the skill list. Interactive sessions add the same things plus
the session start hooks, so the difference carries over.

| Tree | Input tokens | Root CLAUDE.md |
| --- | ---: | --- |
| `dev` before TREK-95 (aa7745a) | 45,932 | 139 lines, 14,974 characters |
| TREK-95 | 45,008 (−924, −2.0%) | 112 lines, 12,044 characters |

What it shows:

- A smaller CLAUDE.md saves about 0.9k tokens on every request, about 90k cache-read tokens in a TRK of 100 requests.
  A session that works in `backend/` reads its 32-line file once and gives part of that back.
- The habits are the larger lever and cannot be measured in one PR: compare the "carried over" share and the average
  context of the next TRKs (`node usage.ts --trk TREK-<n>`) with the baseline's 43%.

### TREK-96: LSP code-intelligence plugins

The official `typescript-lsp` and `csharp-lsp` plugins (`claude-plugins-official`) give Claude an `LSP` tool: go to
definition, find references, find implementations and call hierarchies, through `typescript-language-server` and
`csharp-ls`. Each machine installs those servers itself. On Windows two versions matter: `csharp-ls` 0.29 and later
need .NET 11, so the .NET 10 SDK takes 0.28.0, and the global `typescript` must be 5.x, because TypeScript 7 has no
`tsserver.js`. With that, both servers worked: `findReferences` on `ITenantContext.OrgId` returned 26 references in 16
files, and on `usePermissions` 26 references. A TypeScript request sent right after the server started returned only
the declaration, because the project was still loading. The same request a few seconds later returned all of them.

**Measurement (2026-12-15).** Three questions, one headless run each (`claude -p … --output-format json`, Opus 5.5,
from the repo root on the TREK-96 branch), in four arms: plugins off, plugins on, plugins on with the proposed
CLAUDE.md rule as an appended system prompt, and plugins on with LSP required for symbol lookups. The plugins were
switched with `--settings '{"enabledPlugins":{…}}'`, so no file changed.

- **q1 (C#, implementations):** which classes implement `IModule`, and where the host registers them.
- **q2 (C#, references to a common name):** every place in `backend/src` that reads `ITenantContext.OrgId`.
- **q3 (TypeScript, references):** which components call `usePermissions`, and which flags each one reads.

| Arm | q1 | q2 | q3 | Total API-price eq. | LSP calls |
| --- | --- | --- | --- | ---: | ---: |
| Plugins off | 3 calls, 1 file, 138k, $0.29 | 4 calls, 2 files, 152k, $0.36 | 5 calls, 0 files, 293k, $0.37 | $1.02 | – |
| Plugins on | 3 calls, 1 file, 138k, $0.29 | 5 calls, 2 files, 239k, $0.35 | 5 calls, 1 file, 187k, $0.26 | $0.89 | 0 |
| On + CLAUDE.md rule | 6 calls, 1 file, 280k, $0.47 | 4 calls, 1 file, 191k, $0.34 | 7 calls, 1 file, 340k, $0.40 | $1.21 | 0 |
| On + LSP required | 5 calls, 2 files, 144k, $0.33 | 18 calls, 13 files, 354k, $0.49 | 3 calls, 1 file, 140k, $0.30 | $1.12 | 2 |

Each cell: tool calls, distinct files read, input tokens (all), API-price equivalent. Totals add the unrounded
costs.

What it shows:

- Claude never chose LSP. With the plugins on, and even with the rule, it answered with grep. The `LSP` tool is
  deferred and has to be loaded through tool search before its first call. Without LSP calls, the differences between
  the first three arms come from how many greps each run made, not from the plugins.
- Requiring LSP did not save anything. On q2 one `findReferences` call returned the list, and Claude then read 13 files
  to check each hit. On q3 it ignored the requirement and grepped.
- The answers agreed. LSP found one extra reader on q2, the implementation's own use in `TenantContext.Set`.
- No type errors reached a headless session after edits. A separate run with the plugins on broke a type name in a
  `.cs` and a `.ts` file with the Edit tool, saw no diagnostics in the following turns, and reverted both edits.
- One run per cell, so small differences mean nothing. The finding that holds is that Claude does not use LSP here.

Decision (ADR-0041): Trekky does not enable the plugins. The ADR says how to set them up again.

### TREK-97: token rules for agent orchestration

TREK-97 sets rules for work that doesn't exist yet: the v1.2 orchestrator (TREK-103), the desktop assistant
(TREK-61), the MCP server (TREK-50) and the evals (TREK-67). So it measures what the budgets are based on, not a saving.
`node usage.ts --trk TREK-<n>` on 2026-12-15, every session that worked on each TRK:

| TRK | Days | Sessions | Requests | Input (all) | Output | API-price eq. | Subagents |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| TREK-120 (package bump) | 2026-12-11 | 1 | 53 | 6.1M | 40k | $2.54 | code-reviewer 2× $0.80 |
| TREK-95 (CLAUDE.md split) | 2026-12-15 | 11 | 106 | 13.2M | 94k | $8.16 | code-reviewer 1× $1.19, web-fetch 1× $0.04 |
| TREK-96 (LSP measurement) | 2026-12-15 | 16 | 156 | 12.6M | 76k | $8.74 | code-reviewer 1× $0.27 |
| TREK-94 (Playwright CLI) | 2026-12-03..15 | 5 | 230 | 26.1M | 110k | $16.15 | general-purpose 2× $0.45, code-reviewer 3× $0.45 |
| TREK-93 (subagent models) | 2026-12-01 | 2 | 190 | 37.5M | 153k | $17.45 | general-purpose 1× $5.62, code-reviewer 11× $3.82, triage 1× $0.01 |
| TREK-92 (quiet tool output, left out) | 2026-11-27..30 | 2 | 285 | 52.9M | 281k | $37.88 | general-purpose 1× $20.79, code-reviewer 3× $5.13 |

The session counts of TREK-95 and TREK-96 include their headless measurement runs. TREK-92 is left out of the range:
more than half of its cost was one general-purpose subagent that ran before ADR-0037 set models per subagent.

What it gives the budgets (ADR-0042):

- With the main loop on Opus, a whole TRK costs a median of $8.74. An implementer on Sonnet, at half the price per
  token, would cost about $4.40 for the same work. A $15 story budget leaves three times that for fixes and a second
  review, and stops a story that goes in circles.
- A story's Opus validator runs count against that story's budget. An epic run adds the orchestrator (planning,
  waves, reports), so its first budget is $15 per story plus $15 for the orchestrator.
- These are starting values. The first v1.2 epics record their spend per story with `node usage.ts --trk` and add a
  row here, and the budgets in the workspace profile (TRK-42) follow.
