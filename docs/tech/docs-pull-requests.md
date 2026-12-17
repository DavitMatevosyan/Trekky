# Docs pull requests: checks, AI review and auto-merge

Every doc edit made in Trekky becomes a pull request from a `docs/<slug>-<id>` branch (ADR-0035). This page says what
happens to it on GitHub and how to set that up (TREK-77, ADR-0038).

## What happens to a docs pull request

```mermaid
flowchart LR
    PR["Pull request from docs/…"] --> C["Docs checks"]
    C -- pass --> R["Docs AI review"]
    C -- fail --> W["Waits for Davit"]
    R -- approve --> G["Docs gate passes, auto-merge on"]
    R -- request changes --> W
    W -- "Davit approves on GitHub" --> G
    G --> M["Squash-merged into dev once every required check is green"]
```

1. **Docs checks** (`.github/workflows/docs-pr.yml`). Each failure shows on the changed line:
   - only files under `docs/` changed, all ordinary files (no symlinks or submodules), and no agent or git configuration (`CLAUDE.md`, `AGENTS.md`, `.claude/`, `.mcp.json`, `.gitattributes`, `.gitmodules`) anywhere;
   - only Proposed ADRs changed, and they are still Proposed. An ADR with any other status, or none, is locked. Editing it waits for Davit, even when the edit only marks it superseded, and so does agreeing an ADR;
   - markdownlint passes on the changed files (`tools/doc-checks/markdownlint.json`);
   - no relative link, image or `#anchor` is newly broken anywhere in the repository;
   - every Mermaid block renders;
   - gitleaks finds no secret in the pull request's commits.

   The checks run the base commit's copy of `tools/doc-checks`, so a pull request cannot change what checks it.
2. **Docs AI review.** Claude reads the edit summary and the diff. It looks for:
   - accidental deletions and broken structure;
   - contradictions with other docs or ADRs;
   - changes the summary doesn't mention;
   - changed files it can't read in full, such as images. Those wait for Davit.

   It cannot change anything. The workflow posts its verdict as an approving review, or as a review comment when it finds something. A comment, unlike a *changes requested* review, doesn't block Davit's "merge anyway".
3. **Docs gate** (a required check on `dev`). It checks the changed files once more through GitHub's API. It passes when the checks passed and Claude's approval was posted, or when Davit approved the current commit on GitHub. Then it turns on auto-merge (squash). Otherwise it fails and says why.

Code pull requests pass the Docs gate at once and merge as before.

## When a docs pull request waits

The Docs gate's log says why:
- a check failed;
- Claude requested changes;
- there is no AI review yet;
- it changes an image or another file the AI review can't read in full.

Then, either:
- **Fix it in Trekky** and submit again. That opens a new pull request; close the old one.
- **Merge it anyway.** Davit approves the pull request on GitHub (Review changes → Approve). `docs-pr-approval.yml` re-runs the gate, which passes and turns on auto-merge. Only Davit does this: Claude never approves, reviews or merges a docs pull request, because through his `gh` login it would count as his decision.

An approval counts only for the commit it was given on.

To stop a docs pull request the AI approved, Davit requests changes on GitHub. That turns auto-merge off and re-runs the gate, which fails, even after new pushes or the AI's approval, until he approves or dismisses his review.

GitHub doesn't let authors approve their own pull requests. A docs pull request opened under Davit's own account (for example by Claude with his `gh`) can't be approved by him: merge it by hand, or let another approver approve it.

## Set-up

Once per repository, by an admin:

1. **Secret `CLAUDE_CODE_OAUTH_TOKEN`.** Run `claude setup-token` with the Claude account that pays for the reviews, then add the token under Settings → Secrets and variables → Actions. Without it, every docs pull request waits.
2. **Settings → General → Pull Requests:** tick *Allow auto-merge*.
3. **Settings → Actions → General → Workflow permissions:** tick *Allow GitHub Actions to create and approve pull requests*.
4. **Branch protection on `dev`:** add *Docs gate* to the required status checks, next to the four CI checks, with *GitHub Actions* as its source. Then no other app or token can post a passing "Docs gate".

Optional repository variables:

| Variable | Default | Meaning |
| --- | --- | --- |
| `DOCS_APPROVERS` | the repository owner | GitHub logins (comma separated) whose approval lets a flagged docs pull request merge |
| `TREKKY_DOCS_BOT` | `trekky-gh-app[bot]` | The Trekky GitHub App's bot, the one bot allowed to start the AI review |

For another repository linked to a Trekky project, copy both workflows and `tools/doc-checks`. Set `DOCS_FOLDER` and the `branches:` filter in `docs-pr.yml` to the project's docs folder and branch, and do the same set-up.

## Running the checks locally

```bash
cd tools/doc-checks && npm ci && cd ../..
node tools/doc-checks/check.ts all --base Trekky/dev --head HEAD    # paths, adrs, lint, links, mermaid
```

The checks compare committed trees, so commit first. `tools/doc-checks/README.md` has the details.
