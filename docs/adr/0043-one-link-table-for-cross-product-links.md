# ADR-0043: One link table for cross-product links, with EntityRef ends

- **Status:** Proposed. The contract is Davit's (Notion "Contracts": `EntityRef(type, id, key, url)` and one `link`
  table, so docs ↔ tasks need no schema change; TREK-78: links per org with RLS and activity events). The module, the
  doc identity and the rules below were decided by Claude under ADR-0023.
- **Date:** 2026-12-17
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0009 (module layers, public contracts only), ADR-0002 (tenancy, RLS), ADR-0011 (activity log),
  ADR-0033 (docs cache)

## Context

The chain tracker → docs → context → agent needs entities of different products to point at each other: first work
items and docs (TREK-78), later PRs, commits, other items and pages. Each pair could get its own table, but then every
new kind of link is a migration and every reader learns a new shape. Modules may not join across schemas (ADR-0009),
so a link cannot be a foreign key into another module's table. A doc in a GitHub repository has no row of its own that
lives as long as the doc: the docs cache (ADR-0033) is rebuilt from GitHub and keyed by blob SHA, which changes on
every edit.

## Decision

All links between entities live in one table, `links.link`, owned by a `Links` module. Both ends are EntityRefs
(`type`, `id`, `key`, `url`), and the pair is unique per organization. Other modules reach it only through its API.
The Links module reads the ends through the owners' public contracts. That way what a link shows now (title, status,
whether the target still exists) always comes from the owner, never from the link row. A doc's EntityRef is `doc`,
id = its project, key = its path inside the docs folder, url = the file on GitHub. A doc that is no longer on the branch
makes a broken link (`missing`), and it stays until someone removes it. Every link and unlink writes an activity event
through the module's outbox, with the source entity (the work item) as its entity, so it appears in that item's history.

## Consequences

- New kinds of links (item ↔ item, item ↔ pull request) add types and endpoints, not tables.
- Links follow a doc only through renames Trekky makes: TREK-131 (rename and move in the editor) moves a doc's links
  when its rename PR is merged. A rename done directly on GitHub shows as a broken link.
- Showing links costs a lookup in each owner (WorkItems `IWorkItemDirectory.FindAsync`, GitHub `IDocDirectory`), one
  call per page, not one per link. Showing reads the docs cache as it is and never waits on GitHub (the docs viewer
  refreshes it); making a link checks the doc as the viewer would, and asks GitHub about it alone when the cache is cut
  short at its file limit. A doc the cache cannot vouch for (a cut-short cache, GitHub unreachable with nothing
  cached) shows `unknown`, never `missing`.
- `Links.Application` references `GitHub.Application` (for `DocPaths`, the rule of what a doc path is), the first
  Application-to-Application reference; ADR-0009 allows it, as only public contracts are used.
- The links of one doc are a paged list (a README can be linked by any number of items); an item has at most 50.
- `from_key` and `to_url` are what the ends were when the link was made. Readers show the owner's current values, so a
  renamed project key does not need the rows rewritten.
- A deleted owner leaves link rows behind until a cleanup or the owner's delete event removes them (work items cannot be
  deleted yet).
- The MCP server reads links and docs through the same API (`get_work_item` includes linked docs; `find_docs`,
  `read_doc`).

## Alternatives considered

- A `work_item_docs` table in the WorkItems module: one table per kind of link, the migration the contract avoids, and
  the WorkItems module would learn about docs.
- Links stored in the GitHub module: the docs product would own a link that later also serves non-doc targets.
- A stable doc id (a `doc` row per path in the GitHub module): a second identity to keep in step with GitHub for no gain
  while renames only happen through Trekky's own PRs. Project + path is what GitHub, the UI and the MCP tools already use.
