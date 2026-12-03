# TREK-77 manual verification, 2026-12-03

PR #86, commit addf600. The docs workflows only run for `docs/` pull requests once they are on `dev`, so before the
merge the checks were run on crafted `docs/` branches of a throwaway clone with `tools/doc-checks/check.ts all`
(base = addf600), and the PR's own run shows that a code pull request passes the Docs gate at once.

| # | Scenario | Expected | Result |
| --- | --- | --- | --- |
| 1 | `docs/good-edit`: one sentence added to a doc | all checks pass | pass (exit 0) |
| 2 | `docs/edit-proposed-adr`: ADR-0022 (Proposed) edited | allowed | pass (exit 0) |
| 3 | `docs/edit-agreed-adr`: ADR-0035 (Agreed) edited | locked ADR, waits for Davit | pass (exit 1, adrs) |
| 4 | `docs/outside-docs`: root CLAUDE.md and docs/CLAUDE.md | outside docs + agent config | pass (exit 1, paths) |
| 5 | `docs/broken-content`: missing file link, bad anchor, broken Mermaid, bad heading | lint, links, Mermaid fail | pass (exit 1) |
| 6 | `docs/symlink-and-gitattributes`: symlink to /proc/self/environ, `* -diff` | both refused | pass (exit 1, paths) |
| 7 | `check.ts review`: clean approval / approval with a finding / credential-like text | approve / request_changes / none | pass |
| 8 | PR #86 (code PR) Docs PR run | docs jobs skipped, Docs gate passes | pass: "Not a docs pull request: the docs gate does not apply." |

Still to come after the merge: the repository settings, the `CLAUDE_CODE_OAUTH_TOKEN` secret, and a real sample docs
pull request through the whole flow (AI review, gate, auto-merge).

## Transcript

```text
=== docs/good-edit
Docs folder only: 1 changed path(s), all under docs/
Agreed ADRs untouched: no locked ADR changed, and every changed ADR is Proposed
markdownlint: 1 changed Markdown file(s) pass
Links: no relative link or anchor broken by this change
Mermaid: 1 Mermaid block(s) render
exit code: 0

=== docs/edit-proposed-adr
Docs folder only: 1 changed path(s), all under docs/
Agreed ADRs untouched: no locked ADR changed, and every changed ADR is Proposed
markdownlint: 1 changed Markdown file(s) pass
Links: no relative link or anchor broken by this change
Mermaid: 0 Mermaid block(s) render
exit code: 0

=== docs/edit-agreed-adr
Docs folder only: 1 changed path(s), all under docs/
Agreed ADRs untouched: 1 problem
  docs/adr/0035-docs-editor-drafts-and-pull-requests.md:46: docs/adr/0035-docs-editor-drafts-and-pull-requests.md is locked (Status: Agreed; only Proposed ADRs are open). Agreed ADRs are never edited: write a new ADR that supersedes it. Even marking it superseded is Davit's call. This pull request waits for Davit's approval.
markdownlint: 1 changed Markdown file(s) pass
Links: no relative link or anchor broken by this change
Mermaid: 0 Mermaid block(s) render
exit code: 1

=== docs/outside-docs
Docs folder only: 2 problems
  CLAUDE.md: Only files under docs/ may change in a docs pull request.
  docs/CLAUDE.md: docs/CLAUDE.md is agent configuration (CLAUDE.md, AGENTS.md, .claude, .mcp.json): Claude would load it as instructions. This pull request waits for Davit's approval.
Agreed ADRs untouched: no locked ADR changed, and every changed ADR is Proposed
markdownlint: 1 changed Markdown file(s) pass
Links: no relative link or anchor broken by this change
Mermaid: 0 Mermaid block(s) render
exit code: 1

=== docs/broken-content
Docs folder only: 1 changed path(s), all under docs/
Agreed ADRs untouched: no locked ADR changed, and every changed ADR is Proposed
markdownlint: 2 problems
  docs/tech/docs-pull-requests.md:90: MD018/no-missing-space-atx No space after hash on atx style heading
  docs/tech/docs-pull-requests.md:83: MD051/link-fragments Link fragments should be valid
Links: 2 problems
  docs/tech/docs-pull-requests.md:83: Link "nowhere.md" points at docs/tech/nowhere.md, which does not exist.
  docs/tech/docs-pull-requests.md:83: Link "#no-such-heading": docs/tech/docs-pull-requests.md has no heading with the anchor #no-such-heading.
Mermaid: 1 problem
  docs/tech/docs-pull-requests.md:85: Mermaid block does not render: Parse error on line 4: ...chart LR    A --> --------------------^
exit code: 1

=== docs/symlink-and-gitattributes
Docs folder only: 2 problems
  docs/.gitattributes: docs/.gitattributes is git configuration (.gitattributes, .gitmodules): it changes how the checkout and its diff look to the review. This pull request waits for Davit's approval.
  docs/notes.md: docs/notes.md is a symlink: docs pull requests may only add or change ordinary files. This pull request waits for Davit's approval.
Agreed ADRs untouched: no locked ADR changed, and every changed ADR is Proposed
markdownlint: 2 problems
  docs/notes.md:1: MD041/first-line-heading/first-line-h1 First line in a file should be a top-level heading
  docs/notes.md:1: MD047/single-trailing-newline Files should end with a single newline character
Links: no relative link or anchor broken by this change
Mermaid: 0 Mermaid block(s) render
exit code: 1

=== AI verdict parsing (check.ts review)
--- REVIEW_JSON={"verdict":"approve","summary":"Rewords one sentence as described.","findings":[]}
AI review: approve with 0 finding(s)
exit code: 0
approve
--- REVIEW_JSON={"verdict":"approve","summary":"Looks fine.","findings":[{"file":"docs/a.md","line":3,"kind":"deletion","problem":"Removes the Rules section, not mentioned in the summary."}]}
AI review: request_changes with 1 finding(s)
exit code: 0
request_changes
--- REVIEW_JSON={"verdict":"approve","summary":"token sk-ant-oat01-xxxx","findings":[]}
The AI review gave no verdict in the expected shape; the pull request waits for Davit.
exit code: 1
none
```
