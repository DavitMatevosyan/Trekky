# Frontend

The root CLAUDE.md's rules apply here too. This file adds the commands and the code rules for `frontend/`.

## Commands

Run them from `frontend/`. For a full run, prefer `node tools/verify/run.ts frontend` from the repo root (TREK-92).

```bash
npm ci                                     # installs exactly what package-lock.json pins
npm run lint && npm test && npm run build
npx vitest run <file>                      # one test file while fixing it
npm run dev                                # http://localhost:5173, proxies /api and /connect → 5080, /mcp → 5070
npm run generate:api                       # regenerate src/api/schema.d.ts from the running API (commit it)
npm run e2e                                # Playwright; needs Postgres up, starts API + dev server if not running
```

Browser checks and UI evidence use `frontend/node_modules/.bin/playwright cli`, run from the repo root (the
`playwright-cli` skill and `/trk`, "Manual verification", TREK-94).

## TypeScript conventions

- Strict, no `any`, named exports, components in PascalCase files.
- User-facing strings must be easy to move to i18n; UI must meet WCAG AA.
- Colours come only from theme tokens (ADR-0025).
