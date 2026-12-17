# ADR-0042: Token rules for agent orchestration, the MCP server, the assistant and evals

- **Status:** Agreed. The rules are Davit's requirement (TREK-97). The budget unit, the starting values and the MCP
  defaults were decided by Claude under ADR-0023, from the measurement in `docs/token-usage.md`.
- **Date:** 2026-12-15
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0031 (the assistant runs the user's own Claude Code), ADR-0037 (model per subagent), ADR-0040 (one
  TRK per session), and ADR-0039 (the MCP server, in PR #89). TREK-104 (the v1.2 ADR, TRK-30) cites these rules and
  does not re-decide them.

## Context

In v1.2 (epic TREK-103), "start epic X" has an Opus orchestrator plan an epic, run Sonnet implementers in parallel
worktrees and have a fresh validator check each pull request. The desktop assistant (TREK-61) and the evals (TREK-67)
run the user's own Claude Code, so every token comes out of the user's plan. Parallel agents multiply cost. Agents use
about 4 times the tokens of a chat, and multi-agent systems about 15 times
([Anthropic](https://www.anthropic.com/engineering/multi-agent-research-system)). Agent teams use about 7 times as
many as a standard session ([Claude Code costs](https://code.claude.com/docs/en/costs)). In Trekky's sessions 98% of
input is cache reads, so cost follows context length times the number of requests. One TRK costs $2.54 to $17.45 at
API prices with the main loop on Opus (median $8.74, `docs/token-usage.md`). That is about $4.40 on Sonnet, which costs
half as much per token.

## Decision

**Orchestration** (`/implement-epic` runs, TREK-110 and TREK-112 to TREK-114). Each implementer starts with a fresh
context on one story, as ADR-0040 asks of a session. Outside these runs, Trekky's own work stays one TRK at a time
(CLAUDE.md). TREK-104 decides the exception for an approved epic.
- **Parallel only when independent.** Stories run in parallel worktrees only when their touch sets don't overlap and
  none touches a hotspot file. The hotspot files are the migrations and model snapshot, `Directory.Packages.props`,
  `package-lock.json`, the Postman collection, `schema.d.ts` and `ci.yml`. Other stories run one after another. At
  most 3 stories run in parallel.
- **Model per role.** The orchestrator (planner) and the validator (final reviewer) run on Opus. Implementers run on
  Sonnet at medium effort. Their changes pass `code-reviewer` on Sonnet, and a risky story also gets ADR-0037's Opus
  review. The validator checks the acceptance criteria and does not replace that review. Triage, log digging and broad
  searches run on Haiku.
- **Point, don't paste.** A spawn prompt names the story key, `plan.json` and the files to read. It never pastes their
  contents, the epic or another agent's transcript. A subagent returns only
  `{key, branch, pr, changedFiles, testResult, openQuestions}` (the validator: criterion, evidence, verdict), never a
  transcript or a full log.
- **Deterministic gates first.** The validator runs only once build, tests, lint and CI are green. It sees only the
  acceptance criteria, the diff and the CI results, never the implementer's reasoning.
- **Budgets that stop the run.** Spend is counted in the API-price equivalent of `docs/token-usage.md`, not in raw
  tokens. It is not a bill, but it puts the model, cache reads and output on one scale.
  - Starting values: $15 per story, including its validator runs. An epic run gets $15 per story plus $15 for the
    orchestrator.
  - Who counts: the orchestrator measures each story with `tools/token-usage` before every new attempt. The desktop
    runner (TREK-63, TREK-110) adds up the cost Claude Code reports per turn. `prices.json` is kept at Anthropic's
    prices, so the two counts stay close.
  - When a budget runs out, the current step finishes, nothing new starts, and the run reports spend, progress and the
    open stories.
  - The values live in the workspace profile (TRK-42) and are revised from the first measured epics.

**MCP server (TREK-50) and assistant (TREK-61).**
- **Few tools.** Add a parameter to an existing tool before adding a new tool.
- **Compact results.** Lists are paginated (default 50, at most 100) and return list fields, not whole items. A single
  item returns its fields with its comments capped and paginated. History comes only when asked for, newest first and
  capped. Long text fields can be left out on request.
- **Descriptions and errors.** A description starts with what the tool does and names the nouns a user would say (work
  item, epic, status, comment), so deferred tool search finds it. An error says what to do next, for example the
  allowed next statuses.
- The assistant gets only the Trekky MCP tools (ADR-0031).

**Evals (TREK-67).** Graders check the resulting Trekky state in code first, then the transcript. An AI judge with a
rubric runs on Haiku, and only where neither can decide. Large runs on an API key cost money, so Davit decides and they
get their own ADR (ADR-0031). If they happen, they use Message Batches with prompt caching, whose discounts stack.

## Consequences

- An epic run has a known cost ceiling. A story that goes in circles stops at its budget instead of using up the
  user's plan.
- More stories run one after another than their dependencies alone would require, because the hotspot files are
  common at first.
- The budgets are in dollars, so a price change moves them. `prices.json` and the starting values change together.
- ADR-0039 and PR #89 return comments and history by default in `get_work_item`. Making history opt-in is a follow-up
  under TREK-50.
- TREK-63 and TREK-110 count usage per turn, and TREK-113 reports spend per story.

## Alternatives considered

- **Budgets in raw tokens.** Cache reads cost a twentieth of fresh input, and Haiku is far cheaper than Opus. A raw
  count would rank a cheap Haiku run as expensive and a long cached Opus run as cheap.
- **A turn limit only (`maxTurns`).** A turn's cost grows with its context, so a turn limit doesn't cap spend. It stays
  as a backstop.
- **Parallel stories, with conflicts resolved after the merge.** Agents on the same hotspot file redo each other's
  work, and every rework round starts a fresh context.
- **Opus implementers.** They cost twice as much per token. ADR-0037 found Sonnet meets the bar for the work a review
  checks, so Opus stays where a wrong plan or a wrong verdict costs most.
- **Agent teams.** They are experimental, have no worktree isolation and cost about 7 times a standard session.
