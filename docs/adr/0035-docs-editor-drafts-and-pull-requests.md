# ADR-0035: Doc edits are server-side drafts submitted as one-file pull requests by the Trekky app

- **Status:** Agreed. The requirements are Davit's (TREK-73 and TREK-76: edit or create a doc with a live preview, a required edit summary, a branch `docs/<slug>-<short id>` with only the changed files committed as the GitHub App and co-authored by the user, a pull request with the summary and a link back to Trekky, a conflict check on the blob SHA that shows both versions, drafts kept until submitted or discarded, the pull request's status on the doc page, Members and above only). On 2026-11-27 Davit chose to give the Trekky GitHub App the **Checks: read-only** permission for the "checks running" status. The details below were decided by Claude under ADR-0023.
- **Date:** 2026-11-28
- **Deciders:** Davit, Claude
- **Builds on:** ADR-0011 (activity events), ADR-0026 (role policies), ADR-0028 (the GitHub App; this adds one permission), ADR-0033 (the docs viewer and its cache)

## Context

Docs live on GitHub and are read through a cache (ADR-0033). Editing must never write to the docs branch directly: every change goes through a pull request, so CI and review (TREK-77) see it. People edit from the web and the desktop app, often over several sittings, and two people may change the same doc. Trekky has no database copy of anyone's work in progress yet, and the app acts on GitHub as itself, not as the user.

## Decision

**Drafts.** A draft is a row in `github.doc_drafts` (`org_id` and RLS, deleted with the project's link): the whole text of one doc and the blob SHA it started from, or none for a new doc. A user has at most one draft per doc, only they can read, save, discard or submit it, and saves need its ETag in `If-Match`. A draft started in another window wins over a window's unsaved text, and the user is told; the editor never saves with `If-Match: *`. Drafts and pull requests record their repository (and drafts their docs folder): when the project is linked to another repository or folder, its drafts are dropped (`DocDraftDiscarded` with `"reason": "linkChanged"`, by the Admin who changed it) and its pull request records with them. The editor saves two seconds after typing stops and when it closes. Creating, saving and discarding a draft write `DocDraftSaved` and `DocDraftDiscarded` events without the text; a save that changes nothing writes nothing. Drafts and submits need `EditWork`, so Viewers read only.

**Submit.** In order, with every GitHub call done before Trekky writes anything:
0. Claim the draft (`submitting_at`): a second submit of it, from a double click or another window, gets 409 `submitting` instead of a second pull request. The claim is released when the submit fails, and lapses after two minutes if a submit is cut off. The editor locks its text and buttons while it submits, and stops when the save before the submit failed or found a newer draft from another window.
1. Read the branch head and the doc's current blob SHA there.
2. If that SHA is not the draft's base, answer **409** `docChanged` with the current SHA and text. The editor shows both versions and a line diff. The user merges in the editor, saves the draft with the new base, and submits again. A new doc that appeared meanwhile, or a doc deleted meanwhile, is the same case.
3. If the text equals the current one (line endings aside), answer **422**.
4. Create `docs/<slug of the file name>-<6 random hex>` at the head, retrying with a new id if the name is taken.
5. Commit the one file through the contents API as the app, with the current SHA as the guard, so a change in between still ends as a 409. The message is the summary and a `Co-authored-by:` trailer with the user's name and email from Trekky. The text keeps the file's line endings: browsers edit with `\n`, and a CRLF file stays CRLF.
6. Open a pull request into the configured branch: the title is the summary's first line (at most 100 characters), the body the summary and a link to the doc in Trekky. The link's address is `GitHub:TrekkyUrl`, else the web client's redirect URI origin, as for invites.
7. Record the submission in `github.doc_submissions` and write `DocEditSubmitted`, in one transaction that runs even if the request is cancelled, since the pull request exists by then. The draft is dropped only if it is still the text that was submitted; one saved during the submit is kept with its later text (`draftKept` in the answer).

**Status.** `GET …/docs/pull-requests?path=` lists a doc's submissions, newest first, and reads an open one's state from GitHub again when it is older than a minute: the pull request, its reviews and its head commit's check runs. One status comes out: merged or closed first, then a reviewer's latest *changes requested*, a failed check, a running check, an approval, or open. Without the Checks permission GitHub answers 403 for check runs, and the status says open with `checksReadable: false`. These are copies of GitHub's state, so they write no events. TREK-79's webhooks will keep them current and record events.

**Permission.** The Trekky GitHub App gets **Checks: read-only** in addition to ADR-0028's Contents and Pull requests read and write and Metadata read. Davit adds it on GitHub and approves it on each installation. Until then, everything else works.

## Consequences

- Work in progress survives closing the browser and moves between web and desktop. It is also data on the server, deleted with the project's link.
- One submission is one doc and one pull request. Several docs in one pull request would need the Git Data API (trees and commits), so that is left for when someone needs it.
- The conflict check makes overwriting someone else's change impossible without seeing it, but the merge is manual. There is no three-way merge.
- A submit that fails after creating the branch leaves the branch on GitHub. The draft stays, so trying again opens a new branch. Old branches can be deleted on GitHub.
- The status can lag GitHub by up to a minute, or longer when nobody opens the doc.
- A file's line endings are kept (CRLF stays CRLF), but a UTF-8 byte order mark is not: the viewer's cache strips it, so an edited file is committed without one. A file with mixed line endings is written with CRLF throughout as soon as it has one CRLF line.
- Davit: add Checks read-only to the app and approve it on the installations (`deploy/README.md`, "GitHub App").

## Alternatives considered

- **Drafts in the browser's storage.** No server state and no events, but drafts would stay on one device and one browser profile, and the desktop app and web would not share them.
- **Committing as the user (OAuth user tokens).** The user would be the author on GitHub, but Trekky would have to keep user tokens, which ADR-0028 rules out. The co-author trailer credits the user without keeping their token.
- **A three-way merge in the browser.** Smoother when edits don't touch, but more code and more surprising results than showing both versions for the rare conflict.
- **Polling GitHub for every listed pull request on every view.** Fresher, but three calls per pull request per view. A minute's lag is fine until webhooks come.
