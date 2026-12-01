# TREK-76 UI evidence (2026-12-01)

Tree: `05dea08` (PR #81 head). Stack: the branch's API on its own throwaway database, the Vite dev server, and the Node
fake GitHub of `frontend/e2e/support/fakeGitHub.ts` (repository `acme/handbook`, docs on `dev`; it records the branches,
commits and pull requests the API writes). Data is synthetic: a `uitest-*@example.com` owner in a new organization.

| # | Shot | What it shows | Result |
| --- | --- | --- | --- |
| 1 | 01-doc-with-edit.png | A doc with its Edit button; New doc in the sidebar | pass |
| 2 | 02-editor-light.png | The editor: Markdown and the viewer's live preview side by side (heading, inline code, a GFM table), "Draft saved" by itself, the draft listed under Your drafts | pass |
| 3 | 03-editor-dark.png | The same in the dark theme | pass |
| 4 | 04-summary-required.png | Submitting without a summary is stopped on the field | pass |
| 5 | 05-submitted.png | Submitted: back on the doc, "Pull request #1 opened.", the doc's pull request listed as Open; the draft is gone | pass |
| 6 | 06-new-doc-path.png | New doc: a path outside the docs folder is refused | pass |
| 7 | 07-narrow-preview.png | 420 px wide: a new doc in the editor with the Write / Preview toggles, on Preview | pass |

The conflict panel and the other submit paths are covered by `src/pages/DocEditing.test.tsx` (component) and
`DocEditEndpointsTests` (API); `frontend/e2e/docs.spec.ts` runs the edit-and-submit flow with assertions on what was
written to GitHub.

Cleanup: the run's database `trekky_trek76` is dropped with its users and organizations; API, Vite, fake GitHub and
browser stopped; local screenshots deleted after the push.
