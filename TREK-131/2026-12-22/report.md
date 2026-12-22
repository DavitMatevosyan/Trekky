# TREK-131 manual verification: pass

The PR #100 branch was run against the local stack (API in Development, Vite, Postgres) with the e2e fake GitHub behind a small proxy that can report a pull request as merged. Browser: the Playwright CLI.

1. `01-move-form.png`: an owner opens Move on `guide/setup.md` and enters the new path `start/install.md` and a summary.
2. `02-move-submitted.png`: the move is submitted as pull request #1, which is listed as "Moves guide/setup.md → start/install.md". DOC-1 still links the old path.
3. `03-old-path-after-merge.png`: the fake reports #1 as merged. After the one-minute freshness window, the old page shows it as Merged with a link "Open start/install.md".
4. `04-item-link-followed.png`: DOC-1's doc link now points to `start/install.md`, and its history shows "Trekky followed the doc guide/setup.md to start/install.md".

The "Missing on GitHub" badge in 04 comes from the fake, not from Trekky. The fake never moves its head commit after a merge, so Trekky's tree cache for that commit still lacks the new file. On GitHub a merge moves the head.
