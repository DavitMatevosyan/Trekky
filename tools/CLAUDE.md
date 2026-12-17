# Tools

The root CLAUDE.md's rules apply here too, and the TypeScript conventions in `frontend/CLAUDE.md`. Each tool is Node
with strict TypeScript, type-checked with the frontend's `tsc`; CI runs each one's tests and type check. `node tools/verify/run.ts tools` runs all of them quietly.

| Folder | What it is | Check it (from its folder) | Run it |
| --- | --- | --- | --- |
| `notion-import/` | One-off import of the Notion task list into Trekky (TRK-21); no dependencies | `npm test && ../../frontend/node_modules/.bin/tsc -p .` | `node import.ts --dry-run`; needs `TREKKY_EMAIL` / `TREKKY_PASSWORD` (its README) |
| `token-usage/` | Claude token usage per TRK from local session transcripts (TREK-91, `docs/token-usage.md`) | `npm test && ../../frontend/node_modules/.bin/tsc -p .` | `node usage.ts --trk TREK-92`; TREK-90 before/after numbers go in `docs/token-usage.md` |
| `verify/` | Quiet runner for `/verify` and CI failure summaries (TREK-92); no dependencies | `npm test && ../../frontend/node_modules/.bin/tsc -p .` | `node tools/verify/run.ts` from the repo root (its README) |
| `doc-checks/` | Checks for docs pull requests: paths, locked ADRs, lint, links, Mermaid (TREK-77, ADR-0038) | `npm ci && npm test && ../../frontend/node_modules/.bin/tsc -p .` (`npm ci` fetches Mermaid's Chrome) | `node check.ts all --base Trekky/dev --head HEAD`: the checks a docs PR gets, on committed trees (`docs/tech/docs-pull-requests.md`) |
