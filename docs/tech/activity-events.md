# Activity events — schema and first event types

Every state change produces an event. Events are the item history today and the input for notifications (v1.3), real-time and webhooks (v1.4) and the AI context layer later, so they are designed to be stable, self-describing and append-only.

## Flow

```mermaid
flowchart LR
    A[Command in a module] -->|same transaction| B[(module.outbox)]
    B --> C[Outbox dispatcher<br>background service]
    C --> D[(activity.activity_events)]
    C -. later .-> E[Notifications / WebSockets / webhooks]
```

1. A module changes its own tables **and** inserts an outbox row in the same `SaveChanges` transaction. The state change and its event either both commit or neither does.
2. A background dispatcher reads unprocessed outbox rows in order, writes them to `activity.activity_events`, and marks them processed. It finds pending rows of every organization through the read-only `outbox_dispatch` policy (ADR-0011) and sets `app.org_id` from each row before writing (ADR-0002).
3. Delivery is **at least once**; consumers deduplicate on `event_id`.
4. Modules may consume another module's events through an `IActivityEventSink` of their own, reading them only through
   that module's public contract (ADR-0044). The first is the Links module, which moves a doc's links on `DocMoved`
   (TREK-131).

History may lag a change by up to the dispatcher interval (target: under 1 second).

## Tables

`<module>.outbox` (one per module schema):

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | = `event_id` |
| `org_id` | uuid | RLS |
| `event_type` | text | |
| `envelope` | jsonb | the full event (below) |
| `created_at` | timestamptz | |
| `processed_at` | timestamptz | null until dispatched |

`activity.activity_events` (append-only: the app role may only `INSERT` and `SELECT`):

| Column | Type | Notes |
| --- | --- | --- |
| `event_id` | uuid | PK, UUIDv7 — orders events by time |
| `org_id` | uuid | RLS |
| `event_type` | text | e.g. `WorkItemStatusChanged` |
| `schema_version` | int | starts at 1 |
| `occurred_at` | timestamptz | when the change committed |
| `actor_type` | text | `user`, `agent`, `system`, `github` (a GitHub webhook, TREK-79) |
| `actor_id` | uuid | null for `system` and `github` |
| `entity_type` | text | `project`, `work_item`, `comment`, `invite`, `member`, `github_installation`, `github_webhook_delivery` (TREK-79) |
| `entity_id` | uuid | |
| `entity_key` | text | human key when there is one (`TRK-42`) |
| `project_id` | uuid | nullable; lets history and feeds filter by project |
| `payload` | jsonb | event-specific, below |

Indexes: `(org_id, entity_id, event_id desc)` for item history, `(org_id, project_id, event_id desc)` for project feeds.

## Envelope

```json
{
  "eventId": "01927f3a-6c1e-7b4a-9d2e-3f5a8c7b1e20",
  "eventType": "WorkItemStatusChanged",
  "schemaVersion": 1,
  "occurredAt": "2026-10-06T09:41:12.345Z",
  "orgId": "01927f30-0000-7000-8000-000000000001",
  "actor": { "type": "user", "id": "01927f30-0000-7000-8000-0000000000aa" },
  "entity": { "type": "work_item", "id": "01927f3a-1111-7000-8000-000000000042", "key": "TRK-42" },
  "projectId": "01927f31-0000-7000-8000-0000000000b1",
  "payload": { "from": "in_progress", "to": "in_review" }
}
```

## Rules

- Names are **past tense**, `<Entity><Change>`: `WorkItemCreated`, not `CreateWorkItem`.
- Payloads carry **values, not just IDs** — enough to render history without reading other modules (for example the title at the time of the change).
- **Additive changes only** within a `schemaVersion`: new optional fields are fine. Renaming, removing or changing a field's meaning needs a new `schemaVersion`, and readers handle both.
- Field changes use `{ "field": { "from": …, "to": … } }`; unchanged fields are omitted.
- Never put secrets or password-related data in events.
- Board reordering (`rank` changes) is **not** an activity event — it would flood history.

## First event types

| Event | Emitted by | When | Payload |
| --- | --- | --- | --- |
| `ProjectCreated` | Projects (TRK-10) | A project is created | `{ "key": "TRK", "name": "Trekky" }` |
| `WorkItemCreated` | Work items (TRK-11) | An item is created | `{ "type": "story", "title": "Comments on items", "status": "todo", "parentId": "…" \| null, "parentKey": "TRK-2" \| null }` |
| `WorkItemUpdated` | Work items (TRK-11) | Title, description, type or parent changes | `{ "changes": { "title": { "from": "Comments", "to": "Comments on items" } } }` — fields are `type`, `title`, `descriptionMd` and `parent`; description changes record `{ "changed": true }`, not the full text (the full text of every revision will be kept in `work_items.work_item_revisions`; ADR-0014, proposed); parent changes record `{ "from": { "id": "…", "key": "TRK-2" } \| null, "to": … }`. An edit that changes nothing records no event |
| `WorkItemStatusChanged` | Work items (TRK-12) | Status changes; one event per workflow step when a GitHub webhook moves the item (TREK-79, actor `github`) | `{ "from": "in_progress", "to": "in_review" }`, plus `"via": { "pullRequest": 52, "url": "https://github.com/…/pull/52", "branch": "TREK-79-…" }` (each when known) when GitHub moved it |
| `WorkItemAssigned` | Work items (TRK-20) | Assignee changes, including to nobody | `{ "from": { "id": "…", "displayName": "Davit" } \| null, "to": … \| null }` — names as they were then, so the history reads the same after a rename or a member leaving |
| `CommentAdded` | Work items (TRK-18) | A comment is posted (entity = the work item) | `{ "commentId": "…", "excerpt": "first 200 characters" }` |
| `CommentEdited` | Work items (TRK-19) | The author changes a comment's body (entity = the work item); an edit that changes nothing records no event | `{ "commentId": "…", "excerpt": "first 200 characters of the new body" }` |
| `CommentDeleted` | Work items (TRK-19) | The author deletes a comment (soft delete; entity = the work item) | `{ "commentId": "…" }` |
| `GitHubConnected` | GitHub (TREK-74) | An Admin connects an installation of the GitHub App (entity = `github_installation`, no key) | `{ "installationId": 123, "account": "acme", "accountType": "Organization" }` |
| `GitHubDisconnected` | GitHub (TREK-74) | An installation is disconnected | as `GitHubConnected` |
| `ProjectRepositoryLinked` | GitHub (TREK-74) | A project is linked to a repository (entity = the project) | `{ "repository": "acme/handbook", "docsPath": "docs/", "branch": "dev", "doneBranch": "dev" }` (`doneBranch` since TREK-79) |
| `ProjectRepositoryChanged` | GitHub (TREK-74) | The link's repository, folder or branch changes; saving it unchanged records nothing | the new settings plus `"previous": { … }` |
| `ProjectRepositoryUnlinked` | GitHub (TREK-74) | The link is removed, or its installation is disconnected | the removed settings plus `"reason": "unlinked" \| "installationDisconnected"` |
| `DocDraftSaved` | GitHub (TREK-76) | A user creates or saves a draft of a doc (entity = the project); saving it unchanged records nothing | `{ "draftId": "…", "path": "guide/setup.md", "baseBlobSha": "…" \| null }` — never the draft's text |
| `DocDraftDiscarded` | GitHub (TREK-76) | A user discards a draft, or an Admin links the project to another repository or docs folder (then the actor is the Admin) | as `DocDraftSaved`, plus `"reason": "linkChanged"` in the second case |
| `DocEditSubmitted` | GitHub (TREK-76) | A draft is submitted as a pull request (the draft is then gone) | as `DocDraftSaved`, plus `"branch"`, `"pullRequest": 42`, `"pullRequestUrl"` and `"summary"` |
| `WorkItemDocLinked` | Links (TREK-78) | A doc of the item's project is linked to a work item (entity = the work item) | `{ "linkId": "…", "path": "guide/setup.md", "title": "Setup", "url": "https://github.com/…" }` — title and URL as they were then |
| `WorkItemDocUnlinked` | Links (TREK-78) | A doc link is removed from a work item (entity = the work item) | `{ "linkId": "…", "path": "guide/setup.md" }` |
| `DocMoveSubmitted` | GitHub (TREK-131) | A user submits a rename or move of a doc as a pull request (entity = the project) | `{ "from": "guide/setup.md", "path": "start/install.md", "branch", "pullRequest": 42, "pullRequestUrl", "summary" }` |
| `DocMoved` | GitHub (TREK-131) | Trekky reads a move's pull request back from GitHub and finds it merged, the first time only (entity = the project, actor `system`) | `{ "submissionId": "…", "from": "guide/setup.md", "to": "start/install.md", "url": "https://github.com/…/start/install.md", "pullRequest": 42, "pullRequestUrl" }` — public contract `DocMovedEvent` |
| `GitHubWebhookReceived` | GitHub (TREK-79) | GitHub sent a pull request or branch-created event for a repository linked to a project (entity = `github_webhook_delivery`, no key, no project; actor `github`); the GitHub module's own sink moves the item | `{ "event": "pull_request" \| "push", "action", "repositoryId", "repository", "branch", "pullRequest": 52 \| null, "title", "url", "open", "draft", "merged", "baseBranch", "updatedAt", "fromFork" }` (the pull request fields for pull request events only); never the raw body |
| `WorkItemDocLinkMoved` | Links (TREK-131) | On `DocMoved`, a link to the old path follows the doc (entity = the work item, actor `system`) | `{ "linkId": "…", "from": "…", "to": "…", "pullRequest": 42, "pullRequestUrl" }`, plus `"merged": true` when the item already linked the new path and this link was removed into that one |

| `InviteSent` | Identity (TREK-47) | An invite is created or resent (entity = the invite, no key, no project) | `{ "email": "grace@example.com", "role": "viewer" }`, plus `"resent": true \| false` and `"expiresAt"` — never the link's token or its hash |
| `InviteRevoked` | Identity (TREK-47) | An open invite is withdrawn | `{ "email": "…", "role": "…" }` |
| `InviteAccepted` | Identity (TREK-47) | Someone accepts an invite and joins (actor = the new member) | `{ "email": "…", "role": "…", "userId": "…" }` |
| `MemberRoleChanged` | Identity (TREK-48) | An Owner or Admin changes a member's role (entity = `member`, id = the member's user id, no key, no project); the same role again records nothing | `{ "from": "viewer", "to": "member", "userId": "…", "email": "…", "displayName": "…" }` |
| `MemberRemoved` | Identity (TREK-48) | An Owner or Admin removes a member; their tokens and sessions end in the same transaction (a bot's client too) | `{ "role": "member", "userId": "…", "email": "…", "displayName": "…" }` — the role they had |
| `BotCreated` | Identity (TREK-49) | An Owner or Admin adds a bot member (entity = `member`, id = the bot's user id) | `{ "role": "member", "clientId": "bot-…", "userId": "…", "email": null, "displayName": "…", "kind": "bot" }` — never the secret |
| `BotSecretIssued` | Identity (TREK-49) | A bot gets a new secret; its earlier secret and tokens stop working | `{ "rotated": true \| false, … }` — `false` when it had none (after a revoke); never the secret |
| `BotSecretRevoked` | Identity (TREK-49) | A bot's secret is revoked; it keeps its membership. Revoking again records nothing | `{ "userId": "…", "displayName": "…", "kind": "bot", … }` |

Since TREK-79 the history names actor `github` "GitHub" (`displayName`), and the web app adds the pull request from
`via` ("GitHub (PR #52)"). The pull request copies on the item page (`github.pull_requests`) and the webhook delivery log
(`github.webhook_deliveries`) are a cache of GitHub's state and an operational log; changing them writes no event.

Since TREK-49 every member event's payload also has `kind` (`person` or `bot`). A bot's own changes (items, comments, status) are recorded with actor type `user` and the bot's user id, like a person's (ADR-0036).

## History view (US-09)

The item detail's History tab reads `activity_events` for the item's `entity_id` (comment events use the item as their entity), newest first, 50 per page, and renders each event type with a fixed sentence, e.g. *Davit changed status In Progress → In Review*.

`GET /api/v1/work-items/{id}/history` (TRK-13) serves it: the activity module checks that the item exists through the work items module's public `IWorkItemDirectory`, reads the page by `event_id` (the cursor), and adds each user actor's current `displayName` through the identity module's public `IUserDirectory`. That lookup only finds members of the request's organization, so a user who has left shows with `displayName: null`; events store the actor's id, never the name.

Events answer *what changed*. *What the item was* at each revision, including the full description text, will come from the revision table proposed in ADR-0014. Item events will then carry an optional `revision` field (additive, so still `schemaVersion` 1), and a history entry can link to its snapshot.
