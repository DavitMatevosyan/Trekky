# TREK-95 manual verification

Commit a05262a, run on 2026-12-15. TREK-95 changes CLAUDE.md, a skill, two agents and Claude Code settings, with no
UI. Each check starts real headless Claude Code sessions (`claude -p … --output-format json`, Claude Code 2.1.346) in
the repo root and reads only aggregate numbers or a few fixed marker lines from their transcripts.

| # | Check | Result |
| --- | --- | --- |
| 1 | Input tokens of a session's first request, `dev` (aa7745a) against this PR | pass: 45,932 → 45,008 (−924, −2.0%); each tree ran twice with identical results |
| 2 | A session that touches no area file: which CLAUDE.md files it gets | pass: the root file only (marker "One TRK per session (ADR-0040)" present; `backend/` and `frontend/` markers absent) |
| 3 | A session that reads `backend/global.json` | pass: the root file plus `backend/CLAUDE.md` (marker "How the architecture rules look in code" present after the Read); `frontend/CLAUDE.md` not loaded |
| 4 | The root CLAUDE.md stays under about 120 lines | pass: 112 lines, 12,044 characters (139 lines, 14,974 before) |
| 5 | Scheduled tasks that run while idle | pass: none in the session (`CronList`) or in the cloud (remote triggers: empty list) |

Not checked: that Claude Code honours `idleCompaction: false` from the project file. That needs a session over 200k
tokens left idle for about an hour. The key is documented in the Claude Code settings reference and changelog.

The test sessions only read a file and replied "OK". Nothing to clean up.
