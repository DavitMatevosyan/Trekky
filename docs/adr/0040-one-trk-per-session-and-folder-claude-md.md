# ADR-0040: One TRK per session; a short root CLAUDE.md with folder CLAUDE.md files

- **Status:** Agreed. The requirement is Davit's (TREK-95: one TRK per session, `/rename` and `/clear` after a merge, no
  idle long-running sessions, plan mode for multi-file TRKs, a "Compact instructions" section, a root CLAUDE.md under
  about 120 lines with area details in folder CLAUDE.md files or skills and every rule kept, idle features checked and
  the useless ones turned off). Claude chose the folder split, what a compaction keeps and which idle features to turn
  off, under ADR-0023, from the measurement in `docs/token-usage.md`.
- **Date:** 2026-12-15
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0023 (Claude delivers up to `dev`), ADR-0037 (token-aware agent rules)

## Context

Every request in a Claude Code session resends the whole conversation. In the TREK-91 baseline, context carried over
from an earlier TRK in the same session was 43% of all input. The session that ran four TRKs in a row grew from 164k to
423k tokens of context per request. The root CLAUDE.md (139 lines, about 3.8k tokens) is sent with every request,
although half of it (commands, C# and TypeScript conventions, code recipes) matters only in one folder. Claude Code
loads a folder's CLAUDE.md only when it works on a file in that folder. A session that sits idle can also be compacted
in the background, which costs a large request for a conversation that should have been cleared.

## Decision

A session works on one TRK: once it is merged and reported, Claude ends with `/rename TREK-<n> …`, `/clear`, "next TRK"
(`/trk` step 8). The root CLAUDE.md keeps every rule that applies everywhere, in under about 120 lines. Commands and
rules that apply in one area live in that folder's CLAUDE.md (`backend/`, `frontend/`, `desktop/`, `tools/`, `deploy/`),
and the review and test agents read the folder files of the areas they touch. A TRK that changes several areas
starts in plan mode, and Claude edits once Davit accepts the plan: the one wait for Davit that TREK-95 adds to
ADR-0023's list.

## Consequences

- Every request is about 0.9k tokens smaller (45.9k → 45.0k at session start). The larger saving, no carried-over
  context, shows in the next TRKs' `node usage.ts --trk` numbers.
- "Start the next TRK while a PR waits for review" (Davit, 2026-11-13) no longer holds: Claude merges its own PRs once
  CI is green, so it waits for CI in the background and the next TRK starts in a fresh session.
- A rule that belongs to one area must go in that folder's CLAUDE.md, and a reviewer that only reads a diff must open
  those files itself (`code-reviewer` says so).
- `.claude/settings.json` turns off idle compaction. A long session left idle is cleared, not summarized. The cost is
  that a resumed long session writes its whole context to the cache again.
- CLAUDE.md's "Compact instructions" say what a compaction keeps when one still happens.

## Alternatives considered

- Keep several TRKs per session and rely on compaction: a compaction is itself a large request, and it loses detail.
- Run each TRK in a subagent: tried on TREK-48 and TREK-49. The agents start cold, can't ask Davit questions and use the
  same usage limit; Davit chose `/clear` instead on 2026-11-28.
- Move rules into skills instead of folder files: skills load on request, and a rule that is only in a skill is missed
  when the skill is not used. Folder files load whenever that code is touched.
- Turn off prompt suggestions and the session recap too: they help Davit pick up a session after a break. Their cost
  was not measured.
