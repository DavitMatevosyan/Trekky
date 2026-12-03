# Doc checks

The checks for docs pull requests (TREK-77, ADR-0038), run by `.github/workflows/docs-pr.yml`. How the whole flow
works and how to set it up is in [docs/tech/docs-pull-requests.md](../../docs/tech/docs-pull-requests.md).

```bash
npm ci                                                        # also downloads the headless Chrome for Mermaid
node check.ts <check> --base <rev> [--head HEAD] [--docs docs] [--repo <checkout>] [--tip <rev>]
node check.ts review                                          # REVIEW_JSON in the environment
npm test                                                      # node:test, no git or browser needed
../../frontend/node_modules/.bin/tsc -p .                     # strict type check (CI runs both)
```

`--base` and `--head` are commits. `--repo <checkout>` checks another checkout: CI runs the base commit's copy of these
tools against the pull request's checkout, so a pull request cannot change its own checks. The diff starts at their merge base, as GitHub's does. `--tip` is the base branch as it is now (CI passes `origin/dev`): `adrs` reads ADR statuses there first. Exit code 1 means a check
found problems. In GitHub Actions they are printed as annotations on the changed lines.

| Check | What fails it |
| --- | --- |
| `paths` | Any path outside the docs folder, including either side of a rename; agent or git configuration anywhere (`CLAUDE.md`, `CLAUDE.local.md`, `AGENTS.md`, `.claude`, `.mcp.json`, `.claude.json`, `.gitattributes`, `.gitmodules`); an added or changed symlink or submodule |
| `adrs` | Editing, renaming or deleting an ADR that is not Proposed (status read on the base tip and at the merge base; no Status line counts as locked); or any ADR, new or changed, left with a status other than Proposed. These wait for Davit |
| `lint` | markdownlint on the changed Markdown with `markdownlint.json` (defaults without MD013 and MD032) |
| `links` | A relative link, image or `#anchor`, in any Markdown file of the repository, broken in the head but not in the base |
| `mermaid` | A Mermaid block in the changed docs that the Mermaid CLI cannot render (Mermaid pinned to the frontend's `~12.3.0`) |
| `all` | Each of the above in turn |

`review` turns the AI review's structured output into the review the workflow posts. It writes `verdict` and `body`
to `GITHUB_OUTPUT`. A verdict with findings never approves, and an answer with text that looks like a credential is
refused.

Files:
- `checks.ts`: the checks as pure functions, tested in `checks.test.ts`.
- `git.ts`: reads trees and texts from git.
- `mermaid.ts`: renders blocks in one browser.
- `check.ts`: the command line.

The secret scan (gitleaks) runs in the workflow itself.
