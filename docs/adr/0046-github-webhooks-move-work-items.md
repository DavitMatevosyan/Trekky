# ADR-0046: GitHub webhooks move work items through the workflow, as GitHub

- **Status:** Proposed
- **Date:** 2026-12-23
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0011 (outbox), ADR-0027 (a keyed read policy before the tenant is known), ADR-0028 (the Trekky
  GitHub App), ADR-0044 (modules react through their own event sink)

## Context

TREK-79 makes a work item follow its pull request, so merged work no longer has to be moved to Done by hand. GitHub
tells the Trekky App about pull requests and pushes with webhooks. A webhook carries no Trekky token: it is an
anonymous POST that only GitHub's HMAC signature and the installation id in its body tie to an organization. GitHub
delivers at least once, may redeliver by hand, and does not promise order. Status changes must stay in the normal
workflow and the activity log, like a person's.

## Decision

`POST /api/v1/github/webhooks` is the one anonymous endpoint that changes data. It checks `X-Hub-Signature-256` against
`GitHub:WebhookSecret` (constant time, at most 1 MB, nothing parsed first) and answers 503 without a secret. It then
finds the organization of the body's installation through a read-only `installation_webhook_read` policy keyed on
`app.github_installation_id` (set for one transaction, like ADR-0027's invite policy), and from then on runs as that
organization. It stores the delivery in `github.webhook_deliveries`, unique on GitHub's delivery id, so a redelivery
changes nothing, except that a redelivery of one that failed queues it again. A pull request from another repository (a
fork, which anyone can open on a public repository) is stored as ignored: its branch and title are not the team's. When
the repository is linked to a project of that organization, a `GitHubWebhookReceived` outbox event in the same
transaction hands the delivery to the GitHub module's own sink, which:

- reads the key from the branch (`TREK-79-…`), else the start of the title; the key must name an item of a project linked
  to the repository, so `TRK` keys from Notion and other projects' keys are ignored;
- keeps a copy of the pull request for the item page (`github.pull_requests`, a cache like the docs: no events, dropped
  with the project's link or when the pull request stops naming the item), and ignores an event older than that copy
  (`updated_at`);
- moves the item through the work items module's public `IWorkItemStatusSync` (`GitHub.Infrastructure` references
  `WorkItems.Application`; the work items module references no module, so there is no cycle). A new branch or a draft
  means In Progress, opened or ready for review In Review, merged into the project's done branch Done, closed unmerged
  back to In Progress from In Review only. It moves one step at a time, each a `WorkItemStatusChanged` event with actor
  `github` and `"via"` naming the pull request. It never leaves Done and leaves an item at or past the target alone.

The done branch is a setting of the project's GitHub link, `dev` by default. A failing delivery is counted and retried by
the dispatcher up to five times, then shown as failed. Admins read every delivery and its outcome in Settings → GitHub.

## Consequences

- Trekky now tracks itself without moves by hand, once Davit sets the webhook URL, secret and the Pull request and Push
  events on the app (deploy/README.md). Until then nothing changes.
- The status move is idempotent by state, and the delivery row by id, so at-least-once delivery from GitHub and from the
  outbox is safe. A person can still move the item any way the workflow allows.
- A leaked webhook secret lets someone move items of linked repositories (not read anything); rotate it on the app and in
  `deploy/.env` together. The delivery id is not signed, so a captured body replayed with a new id is processed again;
  the `updated_at` check and the forward-only moves leave it little to do (at most an unmerged close taking an item in
  review back to In Progress). Pull requests from forks never move anything, so the public repository is not a way in.
- Five attempts run on the dispatcher's tick, so a longer outage gives up within seconds; the delivery then shows as
  failed, and redelivering it from the app's page on GitHub runs it again.
- Deliveries are kept without a limit for now; a later TRK prunes old ones if the table grows.
- Not done here: an `installation` deleted webhook that disconnects Trekky's side (ADR-0028), and doc moves read from
  webhooks instead of on page views (ADR-0044). Both can reuse this endpoint.

## Alternatives considered

- **Poll GitHub for pull requests:** slower, and one call per linked repository every few minutes for nothing.
- **Look the installation up with a superuser or `SECURITY DEFINER` function:** bypasses RLS for more than one row; the
  keyed policy shows only the installation the signed body names.
- **Process the webhook in the request:** GitHub times out after 10 seconds and redelivers nothing by itself; the outbox
  gives retries and keeps the change and its log in one transaction.
- **Move straight to the target status:** skips the workflow's rules and the history of each step.
