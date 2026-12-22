# Data model — v0.1 to v1.0

Postgres 17, one schema per module (ADR-0001), `org_id` + RLS on every tenant table (ADR-0002), UUIDv7 keys (ADR-0005). Diagrams render on GitHub.

## Rules

- **No foreign keys across module schemas.** A module stores another module's ID as a plain `uuid` and never joins across schemas; consistency is kept by the owning module's API and events. Foreign keys **within** a schema are normal.
- Every tenant table: `org_id uuid not null`, an index starting with `org_id`, RLS enabled and forced, `tenant_isolation` policy.
- Timestamps are `timestamptz`, set by the application from `TimeProvider` (UTC).
- Optimistic concurrency uses Postgres `xmin` (mapped as an EF Core concurrency token) and is exposed to clients as an ETag.
- Soft delete only where stated (`deleted_at`). The 30-day purge policy (open question) applies when GDPR delete arrives (v2).

## Modules and schemas

| Module | Schema | Tables | Arrives in |
| --- | --- | --- | --- |
| Identity | `identity` | users (+ ASP.NET Identity tables), organizations, memberships, invites, outbox, OpenIddict tables | TRK-7, TREK-47 |
| Projects | `projects` | projects, outbox | TRK-10 |
| Work items | `work_items` | work_items, item_counters, work_item_revisions (proposed, ADR-0014), comments, outbox | TRK-11, TRK-18 |
| Activity | `activity` | activity_events | TRK-10 |
| GitHub | `github` | installations, project_repositories, outbox | TREK-74 |
| Links | `links` | link (both ends as EntityRefs: type, id, key, url; ADR-0043), outbox | TREK-78 |

## Diagram

```mermaid
erDiagram
    ORGANIZATIONS ||--o{ MEMBERSHIPS : has
    USERS ||--o{ MEMBERSHIPS : has
    PROJECTS ||--|| ITEM_COUNTERS : "numbers items (by id)"
    PROJECTS ||--o{ WORK_ITEMS : "contains (by id)"
    WORK_ITEMS ||--o{ WORK_ITEMS : "parent of"
    WORK_ITEMS ||--o{ COMMENTS : has

    ORGANIZATIONS {
        uuid id PK
        text name
        timestamptz created_at
    }
    USERS {
        uuid id PK
        text email "unique, normalized"
        text password_hash
        text display_name
        timestamptz created_at
    }
    MEMBERSHIPS {
        uuid org_id PK
        uuid user_id PK
        text role "Owner | Admin | Member | Viewer"
        timestamptz created_at
    }
    PROJECTS {
        uuid id PK
        uuid org_id
        text key "unique per org, immutable"
        text name
        uuid created_by
        timestamptz created_at
    }
    ITEM_COUNTERS {
        uuid project_id PK
        uuid org_id
        int next_number
    }
    WORK_ITEMS {
        uuid id PK
        uuid org_id
        uuid project_id
        text project_key "copied, immutable"
        int number "unique per project"
        text type
        text title
        text description_md
        text status
        uuid parent_id FK
        uuid assignee_id "nullable, v1.0"
        text rank "board order, v1.0"
        jsonb custom "reserved for custom fields"
        uuid created_by
        timestamptz created_at
        timestamptz updated_at
    }
    COMMENTS {
        uuid id PK
        uuid org_id
        uuid work_item_id FK
        uuid author_id
        text body_md
        timestamptz created_at
        timestamptz updated_at
        timestamptz deleted_at
    }
```

`ACTIVITY_EVENTS` and the per-module `OUTBOX` tables are described in [activity-events.md](activity-events.md).

## Tables

### identity

| Table | Notes |
| --- | --- |
| `users` | ASP.NET Identity user, renamed from `AspNetUsers`; plus `display_name` and `is_bot` (TREK-49: a bot has no email and no password, and its user name is its client id `bot-<id>`, ADR-0036). Unique `normalized_email`. Not tenant-scoped (a user can join several orgs later), so **no RLS**; the API never lists users outside the caller's memberships. Identity's `user_claims`, `user_logins`, `user_tokens` are renamed the same way; there are no Identity role tables (roles live on memberships). |
| `organizations` | `id`, `name` (1–80). RLS on `id` (`id = app.org_id`). |
| `memberships` | PK `(org_id, user_id)`, `role` (`owner`, `admin`, `member`, `viewer`, check constraint), `removed_at` (TREK-48). RLS on `org_id`, plus `user_self_read` (below). Exactly one membership per user (unique `user_id`, TREK-46), created at sign-up as Owner or when an invite is accepted. Removing a member sets `removed_at` and keeps the row and the user, so their name stays on past work (ADR-0034); a removed member gets no tokens and is not listed. `xmin` is the member's ETag for role changes. |
| `invites` | TREK-47 (ADR-0027): `org_id`, `email`, `normalized_email`, `role` (`admin`, `member`, `viewer`), `token_hash` (SHA-256 of the link's token, unique), `invited_by`, `created_at`, `sent_at`, `expires_at` (7 days after the last send), `accepted_at`, `accepted_user_id`, `revoked_at`. One open (not accepted, not revoked) invite per `(org_id, normalized_email)`. RLS on `org_id`, plus `invite_token_read` (below). |
| `outbox` | Invite events (TREK-47), as in the other modules (ADR-0011). |
| `openiddict_applications`, `openiddict_authorizations`, `openiddict_scopes`, `openiddict_tokens` | Managed by OpenIddict, not tenant-scoped. |

**Finding a user's organization before a tenant is known.** Login and token refresh must read the user's membership before any `org_id` is known. `memberships` therefore has a second, read-only policy, `user_self_read`: `FOR SELECT USING (user_id = app.user_id)` (ADR-0007). The identity module sets `app.user_id` with `set_config(..., true)`, so it lasts for one transaction only. Writes still need `app.org_id`. Sign-up sets `app.org_id` the same transaction-local way to the new organization's id while it creates the organization and the Owner membership.

**Opening an invite link before a tenant is known.** The invite page and accepting have only the link's token. `invites` has a second, read-only policy, `invite_token_read`: `FOR SELECT USING (token_hash = decode(app.invite_token_hash, 'hex'))` (ADR-0027), set transaction-local like `app.user_id`. Once the invite is found, the transaction sets `app.org_id` to its organization for the membership, the accepted invite and the event.

### projects

| Column | Type | Rules |
| --- | --- | --- |
| `id` | uuid | PK, UUIDv7 |
| `org_id` | uuid | not null, RLS |
| `key` | text | `^[A-Z][A-Z0-9]{1,9}$`, unique `(org_id, key)`, immutable |
| `name` | text | 1–80 |
| `created_by` | uuid | user id (identity module) |
| `created_at` | timestamptz | |

### work_items

| Column | Type | Rules |
| --- | --- | --- |
| `id` | uuid | PK, UUIDv7 |
| `org_id` | uuid | not null, RLS |
| `project_id` | uuid | projects module id, no FK |
| `project_key`, `number` | text, int | unique `(project_id, number)` and `(org_id, project_key, number)` (lookup by key); key = `project_key \|\| '-' \|\| number` |
| `type` | text | `epic`, `story`, `task`, `subtask`, `bug`, `tech_debt` (check constraint) |
| `title` | text | 1–200 |
| `description_md` | text | nullable, Markdown |
| `status` | text | `todo`, `in_progress`, `in_review`, `done` (check constraint) |
| `parent_id` | uuid | FK → `work_items.id`, same project; parent rules enforced in the domain (user stories US-06) |
| `done_at` | timestamptz | when the item last moved to Done, cleared when it leaves; set exactly when status is `done` (check constraint); orders the board's Done column (TRK-15.1) |
| `assignee_id` | uuid | nullable user id of a member (TRK-20; no foreign key across modules, so the API checks membership through Identity's `IUserDirectory`); index `(org_id, assignee_id)` |
| `rank` | text collate "C" | board order within a status (TRK-17): a fractional index (`BoardRank`), compared byte by byte; a move writes only the moved card's rank. Unique per `(org_id, project_id, status)`; every rank or status write first locks the project's `item_counters` row, so two cards never get the same place. New items go on top of To Do, a status change on top of the new column. Existing items were ranked in the order the board showed them. Known limit: drops between the same two cards add about one character per six moves and nothing rebalances a column yet; ~16,000 such drops would pass Postgres's index entry size, so add rebalancing before that can happen |
| `custom` | jsonb | not null default `'{}'`, reserved for custom fields (v1.5) |
| `current_revision` | int | not null; the latest revision number (proposed, ADR-0014; existing items start at 1) |
| `created_by`, `created_at`, `updated_at` | | |

Indexes: `(org_id, project_id, updated_at desc, id desc)` for the list; `(org_id, project_id, status, rank)` unique, for the board (TRK-17); `(parent_id)`.

The work items module checks that a project exists, and reads its key, through the projects module's public `IProjectDirectory`. The projects list shows item counts through `IProjectItemCounts`, which projects defines and work items implements, so the two modules depend on each other in one direction only and never read each other's tables.

`item_counters`: PK `project_id`, `org_id`, `next_number int not null`. The project's first item creates the row (TRK-11 chose this over handling `ProjectCreated`, so an item can be created the moment its project exists, without waiting for the outbox). Creating an item runs, in one transaction with the insert:

```sql
INSERT INTO work_items.item_counters (project_id, org_id, next_number) VALUES (@projectId, @orgId, 2)
ON CONFLICT (project_id) DO UPDATE SET next_number = item_counters.next_number + 1
RETURNING next_number - 1;   -- the new item's number
```

The row lock serializes concurrent creates in a project; a rolled-back create returns its number.

`work_item_revisions` (proposed, ADR-0014; needs its own TRK) is the full history of every item. There is one row per revision: revision 1 on create, then one per change that records an activity event. Each row holds a JSONB snapshot of the item, including its description text. It is written in the same transaction as the change and its event. Revision numbers come from `work_items.current_revision`, which is incremented under the edit's row lock. Existing items get a baseline revision 1 (with `event_id` null) and `current_revision = 1`. The table is append-only: the migration revokes `UPDATE`, `DELETE` and `TRUNCATE` from `trekky_app`, so a purge runs as `trekky_owner`. It has no foreign key to `work_items`.

| Column | Type | Rules |
| --- | --- | --- |
| `work_item_id`, `revision` | uuid, int | PK; revisions count up from 1 per item |
| `org_id` | uuid | not null, RLS; index `(org_id, work_item_id, revision desc)` |
| `event_id` | uuid | the activity event for this change; null only for the backfilled baseline of an existing item |
| `actor_type`, `actor_id` | text, uuid | copied from the event's actor; `actor_id` null for `system` |
| `changed_at` | timestamptz | |
| `snapshot_version` | int | shape of `snapshot`, starts at 1 |
| `snapshot` | jsonb | every stored field except `rank` and `xmin` |

Events answer what changed. Revisions answer what the item was. A revision number is not the ETag (`xmin`).

`comments` (TRK-18): `id`, `org_id` (RLS), `work_item_id` FK, `author_id` (identity user, no FK across modules), `body_md` (1–20,000 characters, not only whitespace, no NUL: the validator checks Unicode whitespace; the check constraint checks the length and that `btrim` leaves something), `created_at`, `updated_at` (equal to `created_at` until edited; `edited` in the API is `updated_at > created_at`). Index `(work_item_id, created_at, id)` for the oldest-first keyset list. Only the author edits or deletes (TRK-19): an edit sets `updated_at` and is checked against `xmin` (the comment's ETag); a delete sets `deleted_at` (soft delete), and a query filter hides deleted comments from every read, while the row stays for the history.

### github

Where projects keep their docs on GitHub (TREK-74, ADR-0028). No GitHub token, key or secret is stored: installation
tokens live only in the API's memory and the app's private key comes from configuration.

`installations` — an installation of the Trekky GitHub App an organization connected:

| Column | Type | Rules |
| --- | --- | --- |
| `id` | uuid | PK, UUIDv7 |
| `org_id` | uuid | not null, RLS |
| `installation_id` | bigint | GitHub's id, `> 0`, unique across organizations (one installation serves one organization) |
| `account_login` | text | the GitHub user or organization (≤ 100) |
| `account_type` | text | `User` or `Organization` (≤ 20) |
| `connected_by` | uuid | user id (identity module) |
| `connected_at` | timestamptz | |

`project_repositories` — one per project:

| Column | Type | Rules |
| --- | --- | --- |
| `id` | uuid | PK, UUIDv7 |
| `org_id` | uuid | not null, RLS |
| `project_id` | uuid | projects module id (no FK across modules), unique |
| `installation_id` | uuid | FK → `installations.id`, cascade: disconnecting removes the links |
| `repository_id` | bigint | GitHub's id, survives renames |
| `repository` | text | `owner/name` as GitHub returned it (≤ 140) |
| `docs_path` | text | `docs/` style with a trailing `/`, empty for the root (≤ 200) |
| `branch` | text | 1–255, default `dev` |
| `linked_by`, `linked_at` | uuid, timestamptz | who saved the current settings, and when |
| `xmin` | xid | ETag for `PUT` |

`doc_submissions` — doc edits (TREK-76, ADR-0035) and moves (TREK-131) submitted as pull requests, with the state last
read from GitHub: `path` (the doc; for a move, where it moves to), `previous_path` (for a move, where it moves from;
null for an edit), `branch`, `pull_request_number`, `pull_request_url`, `summary`, `status`, `checks_readable`,
`status_checked_at`. A doc's page lists the rows whose `path` or `previous_path` is that doc. When a move is first read
back as merged, its `DocMoved` event commits with that state, and the Links module moves the doc's links on it.

## Database roles

| Role | Used by | Rights |
| --- | --- | --- |
| `trekky_owner` | migrations | owns all schemas and tables |
| `trekky_app` | API at runtime | `SELECT, INSERT, UPDATE, DELETE` on module tables; `INSERT, SELECT` only on `activity.activity_events` (and on `work_items.work_item_revisions` once it exists, ADR-0014); no `BYPASSRLS` |
