# Desktop

The root CLAUDE.md's rules apply here too, the assistant rule (ADR-0031) above all, and the TypeScript conventions in
`frontend/CLAUDE.md` for `e2e/`. How the shell works:
`README.md`; releases and the updater key: `RELEASING.md`.

## Commands

Run them from `desktop/`. They need Rust (MSVC) and the VS C++ build tools (`README.md`).

```bash
npm ci && npm test && npm run lint         # Rust unit tests, fmt + clippy
npm run build                              # release MSI in src-tauri/target/release/bundle/msi
npm run e2e                                # smoke e2e (tauri-driver); needs API + web dev server, build:debug, MSEDGEDRIVER
```

The desktop screens are React, in `frontend/src/platform/desktop`. No desktop release tags while promotions are paused
(ADR-0032).
