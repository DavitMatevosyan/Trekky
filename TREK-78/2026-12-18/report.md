# TREK-78 manual verification: pass

PR #98, commit 965fd8b. Local stack: API and web app built from this commit, Postgres 17, and the e2e fake GitHub
(`acme/handbook`, branch `dev`, folder `docs/`). Synthetic data only: user `uitest-trek78-a@example.com`, org "UI test
TREK-78", project DOC.

| # | Check | Result |
| --- | --- | --- |
| 01 | Item page: "Link a doc" opens the doc picker, which filters the project's docs as you type | pass |
| 02 | Two docs linked (keyboard Enter and click); both listed with title and path; two "linked the doc" history entries | pass |
| 03 | A link to a doc not on the branch (a row added in SQL, standing in for a doc deleted on GitHub) shows "Missing on GitHub" with the hint | pass |
| 04 | Doc page `guide/setup.md` shows "Linked work items": DOC-1 with type, title and status | pass |
| 05 | Real API answers: the doc's linked items (paged, `nextCursor` null) and the item's doc links (`ok` and `missing` states) | pass |
| 06 | Removing the broken link takes it off the list and adds "removed the link to the doc" to the history | pass |
