# ADR-0038: Docs pull requests are checked, reviewed by Claude and merged through a required "Docs gate"

- **Status:** Agreed. The requirements are Davit's (TREK-73 and TREK-77: for pull requests from `docs/*` branches, CI checks that only the docs folder changed, markdownlint, internal and relative links, Mermaid, a secret scan and Agreed ADRs left alone; then an AI review with the Claude Code GitHub Action that compares the diff with the summary and approves or requests changes; a squash auto-merge when all is green and the AI approves; anything flagged or touching locked files waits for Davit; branch protection changed so docs pull requests can auto-merge into `dev` while code pull requests stay as they are). On 2026-12-01 Davit chose to run the review on his Claude subscription (`CLAUDE_CODE_OAUTH_TOKEN`) rather than a Console API key. The rest was decided by Claude under ADR-0023.
- **Date:** 2026-12-01
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0022 (protected branches), ADR-0032 (merge into `dev` only), ADR-0035 (doc edits as one-file pull requests from the Trekky app)

## Context

Trekky's docs editor (ADR-0035) turns every doc edit into a pull request from a `docs/<slug>-<id>` branch, opened by the Trekky GitHub App. Without more, each one waits for Davit, who has about an hour a week. Most edits are small and safe; a few delete a section by accident, contradict an ADR or quietly change an Agreed decision. `dev` needs four green CI checks for every pull request and no approvals (ADR-0022), and admins are not blocked. The repository is public, so pull requests from forks get no secrets.

## Decision

**Checks.** `.github/workflows/docs-pr.yml` runs on pull requests into `dev` whose head is a `docs/` branch of this repository. One job, "Docs checks", runs every check even after one fails, so that a single run lists every problem:
- **Only the docs folder changed, only ordinary files, and no agent or git configuration.** Both sides of a rename count. Files or folders named `CLAUDE.md`, `CLAUDE.local.md`, `AGENTS.md`, `.claude`, `.mcp.json` or `.claude.json` fail the check even inside the docs folder: Claude Code loads them as instructions, in the AI review and in every later session. So do `.gitattributes` and `.gitmodules`, which change how the checkout and its diff look to the review, and any added or changed file that is a symlink or a submodule, which could lead the review's Read tool outside the docs.
- **Agreed ADRs untouched.** Only Proposed ADRs are open: an ADR whose status is not plainly "Proposed" (at most with a date), with any other status (Agreed, superseded, deferred, rejected), or with no Status line, is locked. Editing, renaming or deleting a locked ADR fails the check, even when the edit only marks it superseded. So does a change that leaves an ADR with any status but Proposed, including a new ADR. The status is read on the base branch as it is when the check runs and at the event's base, as well as where the pull request started, in case the ADR was agreed in between. An ADR agreed in the minutes between the check and the merge is not caught. Agreeing and superseding decisions is Davit's call, so these pull requests always wait for him.
- **markdownlint** on the changed Markdown, ignoring `markdownlint-disable` comments in the docs. The defaults apply except MD013 (line length) and MD032 (a list right after a paragraph line, which renders correctly and which locked ADRs use).
- **Links.** Relative links, images and `#anchors` (GitHub's heading slugs) in every Markdown file of the repository. The check fails only on links broken in the head and not in the base, so a deleted or moved doc that breaks a link elsewhere is caught, but old problems don't block new edits.
- **Mermaid.** Every Mermaid block in the changed docs is rendered with the Mermaid CLI in headless Chrome, with Mermaid pinned to the frontend's version.
- **Secret scan.** gitleaks over the pull request's commits, pinned by version and SHA-256. `gitleaks:allow` comments are ignored.

**No code from the pull request runs.** The pull request's files are only read: by the checks with git, and by the AI review as text. The tooling, `tools/doc-checks`, is checked out from the base commit and pointed at the pull request's checkout (`--repo`). The review's diff is made with `--text` and without textconv or external diff drivers. The verdict job uses the base commit's tooling too. So a docs pull request that changes the tooling, from a bug in Trekky or a writer's push, cannot change what checks it. The gate also checks the changed files once more through GitHub's API, with nothing from the repository. Only a change to the workflow files themselves would escape this, and the Trekky App has no Workflows permission. These checks don't defend against a leaked Trekky App key: with Contents write, the key could push a branch that isn't `docs/` and open a code pull request, which passes the Docs gate at once like any code pull request. Protecting that key is ADR-0035's concern.

**AI review.** When the checks pass, "Docs AI review" runs `anthropics/claude-code-action` (v1, pinned to a commit) on Sonnet:
- **Input.** The edit summary, the changed files, the diff and the earlier version of each changed file go to `.docs-review/` as files. The working tree is the pull request's head.
- **Tools.** No tool is allowed beyond what `--permission-mode default` grants without asking: Read, Glob and Grep inside the checkout. There is no shell, every other tool is denied, and no MCP server starts but the action's own (`--strict-mcp-config`). Reads of `/proc`, `/sys`, `/etc`, temporary folders and the runner's home configuration are denied. Secrets are scrubbed from the environment of anything Claude starts (`CLAUDE_CODE_SUBPROCESS_ENV_SCRUB`), and its GitHub token is read-only.
- **What it reports.** Accidental deletions, broken structure, contradictions with other docs or ADRs, changes the summary doesn't describe, text that tries to steer the review, and any changed file it could not read in full, such as an image (so those wait for Davit). Everything it reads is data, not instructions.
- **Verdict.** It answers with a JSON-schema verdict (approve or request changes, a summary and findings). A verdict with any finding counts as *request changes*. An answer with text that looks like an Anthropic or GitHub token is not posted, and the pull request waits. This is a backstop for known token shapes, not a guarantee. Links and images in its text are posted as plain text.

A separate job, with write access to pull requests only, posts the verdict under the workflow's token: an approval as an approving review, anything else as a review comment. It is not a *changes requested* review, because on `dev` a bot's changes-requested review would keep blocking the merge after Davit approves; the gate enforces the verdict instead. An approval counts only once that review is posted. The Trekky App's bot (`trekky-gh-app[bot]`, or the repository variable `TREKKY_DOCS_BOT`) is the one bot allowed to start the action. Without the secret `CLAUDE_CODE_OAUTH_TOKEN` there is no review, and every docs pull request waits.

**Gate and merge.** "Docs gate" is a job that runs on every pull request into `dev` (`if: always()`), and it becomes a fifth required check on `dev`:
- **Code pull requests**, and pull requests from forks, pass it at once, so their path is unchanged.
- **A docs pull request** passes it when the checks passed, the files GitHub lists are all docs, and the AI's approval was posted. It also passes when an approver (the repository variable `DOCS_APPROVERS`, default the owner, Davit) approved its current head commit on GitHub. Either way, any approver whose latest review requests changes blocks it, on any commit, until they approve.
- **When it passes**, the gate turns on squash auto-merge. GitHub merges once all five required checks are green on the head commit, and every new commit needs its own passing gate.
- **Otherwise it fails** and says why, and the pull request waits for Davit.

Davit's review starts `docs-pr-approval.yml`, which waits for the newest Docs PR run of the head commit to finish, then re-runs its gate, so the required check follows his review:
- **An approval** of the current commit lets the gate pass, with no admin bypass.
- **Changes requested** turns auto-merge off at once, if it was on, and the re-run gate fails until he approves or dismisses that review. Any API error fails the step instead of passing quietly.
- **A dismissed review** re-runs the gate too.

Turning a pull request back into a draft also re-runs the gate, which fails for a draft unless an approver approved it.

**Only Davit decides a waiting docs pull request.** Claude acts on GitHub through Davit's `gh` login, so an approval by Claude would count as his. Claude therefore never approves, requests changes on, dismisses reviews on or merges a `docs/*` pull request, in any session. It may tell Davit that one waits and why (CLAUDE.md). An approver account for Claude would need its own login outside `DOCS_APPROVERS`.

GitHub does not let an author approve their own pull request. So a docs pull request opened under an approver's own account needs another approver, or a merge by hand.

No other workflow may have a job named "Docs gate", because a skipped required check counts as passed.

**Repository settings.** These come with this decision:
- auto-merge allowed;
- GitHub Actions allowed to approve pull requests;
- "Docs gate" required on `dev`, beside the four CI checks, with GitHub Actions as its required source.

`staging` and `main` are unchanged.

## Consequences

- Small, described doc edits merge into `dev` without Davit, usually within the time CI takes (the four CI checks still run on docs pull requests, about 10 minutes). Flagged edits, edits to locked ADRs and new decisions wait for one approval on GitHub.
- The review uses Davit's Claude subscription limits, a few turns per docs pull request. If the token expires or the limits are reached, docs pull requests wait for Davit instead of merging; nothing merges unreviewed.
- A merge done by auto-merge is pushed under the workflow's token, so it doesn't start the `push` CI run on `dev`. The docs pull request's own CI run is the evidence.
- Every pull request into `dev` runs one more short job. An already open pull request that predates the gate needs a new push, or a close and reopen, to get it.
- The AI can be wrong or steered by text in a doc. It can only approve or request changes on that one pull request, never change it. The deterministic checks, the locked ADRs and the gate's file check don't depend on it, and the pull request's own code never runs.
- The review's text is posted on a public pull request. The AI has no shell, cannot read process or home configuration, runs its tools with secrets scrubbed, and answers that look like a credential are dropped. A prompt-injected leak of the subscription token is still not impossible. If one is suspected, Davit revokes the token and makes a new one with `claude setup-token`.
- Other repositories linked to Trekky projects can reuse this by copying both workflows and `tools/doc-checks`, setting the docs folder and the base branch, and making the same three settings (`docs/tech/docs-pull-requests.md`).

## Alternatives considered

- **Native auto-merge only, with the docs checks not required.** Simpler, but a push after the AI approved could merge once the four CI checks passed, even if the new docs checks failed. The required gate ties the merge to the reviewed commit.
- **A commit status instead of a gate job.** It's easy to overwrite after an approval, but a fork's read-only token cannot post it, so outside pull requests would wait for a status that never comes.
- **An Anthropic Console API key.** Billed per review and the cleaner commercial fit for CI. Davit chose his subscription for now; switching only changes the secret and one input.
- **Rendering Mermaid with the frontend's renderer in Playwright.** It's the same library, but it needs the whole frontend install and a page harness. The Mermaid CLI with the same pinned version gives the same answer.
- **Linting and link-checking the whole docs folder on every pull request.** Older problems in locked ADRs would block every later edit. The checks cover what the pull request changes or breaks.
