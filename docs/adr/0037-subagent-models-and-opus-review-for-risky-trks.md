# ADR-0037: Subagents run on the cheapest model that does the job; risky TRKs also get an Opus review

- **Status:** Agreed. The requirement is Davit's (TREK-93: `test-writer` on Sonnet; `code-reviewer` on Sonnet by default
  and on Opus for the final review only when a TRK is risky, saying why; a Haiku subagent for log digging, CI triage and
  broad searches; `/trk` and `/verify` naming the effort level; a quality check against the previous model). The list of
  risky areas, the review order and the effort levels were decided by Claude under ADR-0023, from the measurement in
  `docs/token-usage.md`.
- **Date:** 2026-12-01
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0013 and ADR-0023 (reviews and the push gate: this adds the Opus step), ADR-0031 (the assistant is a
  risky area)

## Context

Claude builds Trekky alone up to `dev` (ADR-0023), and every change passes the `code-reviewer` agent before it is pushed
(ADR-0013). Both subagents had no `model:` field, so they ran on the session's model, Opus. In the TREK-91 baseline a
review cost about $1.10 at API prices, and subagents were 14% of all spend. A replay of three real TRK diffs with known
must-fix bugs (2026-12-01) showed Sonnet at high effort found every seeded authorization, tenancy and activity-log bug as
must-fix, as Opus did, for about a third of the cost. Opus wrote deeper should-fix findings. Neither model reliably
caught a subtle parsing bug in a single run. Built-in Explore runs on the Opus alias (Claude Code docs, 2026-12-01).

## Decision

Subagents name their model and effort in their frontmatter: `code-reviewer` Sonnet at high effort, `test-writer` Sonnet
at medium, and a new `triage` agent on Haiku, read-only by instruction, for logs, CI failures and broad searches (preferred to Explore).
A risky TRK (one that changes who may do what, tenancy, a migration, money, exposure, security, or the assistant; the
list is in `/trk` step 4) must also pass an Opus review with no must-fix finding on the exact tree that is pushed, after
the Sonnet review is clean. Every TRK states its effort level: medium for routine work, high for design-heavy work.

## Consequences

- Reviews cost about a third of what they did, and the most expensive model is kept for the changes where a missed bug
  costs most.
- The push gate of ADR-0013 and ADR-0023 gets one more step for risky TRKs. The PR says which models reviewed and why.
- A single review is a sample. The tests, `/verify` and the fix-and-review-again loop stay the safety net.
- The aliases `sonnet`, `haiku` and `opus` move to newer models when they ship. Re-measure then, with the same replay.
- Only Davit can change the main session's effort (`/effort`). Claude recommends a level; it cannot set one.
- TREK-97 builds on this for agent orchestration (implementers on Sonnet, triage on Haiku, planner and final reviewer
  on Opus).

## Alternatives considered

- Opus for every review, as before: the quality check found no seeded must-fix bug that only Opus caught, at three times
  the cost.
- Sonnet for every review, risky ones too: Opus found more of the second-order problems (why a test could not catch a
  bug, contract gaps), which matter most in auth, tenancy and exposure changes.
- Haiku for reviews: not tested against the bar. Reviews decide what is pushed, so they stay on the stronger models.
- Overriding the built-in Explore with a project agent on Haiku: this changes a built-in that other work relies on.
  A separate `triage` agent keeps the choice explicit.
