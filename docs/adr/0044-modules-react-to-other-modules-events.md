# ADR-0044: Modules react to other modules' events through their own event sink

- **Status:** Proposed
- **Date:** 2026-12-21
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0009 (module layers, public contracts only), ADR-0011 (activity log through each module's outbox),
  ADR-0043 (one link table; links follow docs only through moves made in Trekky)

## Context

TREK-131 moves a doc through a pull request. When Trekky sees that pull request merged, the doc's links (Links module)
must move to the new path. But the merge is seen in the GitHub module. `Links.Application` already references
`GitHub.Application` (ADR-0043), so the GitHub module cannot call the Links module without a reference cycle. Modules
talk through public contracts or events, never through internals (ADR-0009). Every module already writes its activity
events to an outbox, and a dispatcher delivers them at least once to every `IActivityEventSink` (ADR-0011). Until now
the only sink was the activity log.

## Decision

A module that must react to another module's change implements its own `IActivityEventSink`. It reads the event only
through a public contract of the emitting module (a type in its `Application/Contracts` with the event's name and a
`TryRead`), ignores every other event, and is idempotent, because delivery is at least once. Its own changes and their
activity events commit together in its own schema, as for any command.

The first pair is the GitHub module's `DocMoved` (`DocMovedEvent`). It is written once, with the state, when a move's
pull request is first read back as merged. A conditional update makes sure two reads at once write it only once. The
Links module's `DocMovedLinkSink` consumes it: it moves the doc's links and writes `WorkItemDocLinkMoved` for each.

## Consequences

- Reactions across modules need no new mechanism. They run in the dispatcher's scope with the event's organization as
  tenant, so RLS applies as for a request.
- A sink that throws leaves the event pending. The dispatcher retries it, and the other sinks see it again (the
  activity log deduplicates on `event_id`). Sinks must be safe to run twice. A sink that is idempotent by state, like
  the link move, can act on a row created between two deliveries, which is accepted.
- Reactions that must happen in order rely on event order. A doc's moves form a chain (A → B → C): a move away from a
  path is submitted only after Trekky has read back, and so recorded, any move into that path, and moves seen merged
  together are recorded oldest first, so `DocMoved` events are written in the order the moves happened. The
  dispatcher skips a row that fails and delivers the ones behind it, so a `DocMoved` that keeps failing while a later
  move of the same doc is merged and delivered could leave links on the middle path. That is rare and accepted.
- A reaction lags its cause by up to the dispatcher interval (500 ms) and waits until the cause is seen. A doc move is
  seen when its pull requests are read again from GitHub, which happens when the old or new doc's page is opened.
  TREK-79 (webhooks) can make that immediate.
- An event that other modules read is a contract: its payload changes only additively within a `schemaVersion`
  (docs/tech/activity-events.md).

## Alternatives considered

- **The GitHub module calls a Links contract directly when it sees the merge:** this needs a reference from GitHub to
  Links, which would be a cycle with the one ADR-0043 added. It would also couple the GitHub module to every module
  that cares about docs.
- **A second event bus or in-process mediator:** this is a new mechanism next to the outbox, which already gives
  transactional, at-least-once delivery.
- **The Links module asks the GitHub module for merged moves when it shows links:** reading links would then write
  rows, and the links would stay wrong until someone happens to read them.
