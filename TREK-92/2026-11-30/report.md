# TREK-92 manual verification: pass

Commit d056fa5 (PR #80). TREK-92 adds a command-line runner and changes skills, with no UI. The check runs the
runner on the committed tree and renders its console output on a local page. Temp paths are shown as `%TEMP%`.

| # | Check | Result |
| --- | --- | --- |
| 1 | Full run, `node tools/verify/run.ts --port 5097` | pass: 11 steps, one line each, API started and stopped |
| 2 | Two failing xUnit tests and one failing Vitest test, added on purpose and removed after | pass: each failure shows test name, message, file and line; totals shown; exit 1 |
| 3 | Busy port (a listener on 5098); `ci 80`; `ci 99999 --wait` | pass: refused at once; 4 checks green; a bad PR fails at once |
| 4 | A real failed CI job (PR #77, job 140548336744) | pass: 111,198 characters of `--log-failed` summarized in about 1.1k, message and code frame kept |
