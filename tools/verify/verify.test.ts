import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { describe, it } from 'node:test'
import { describeChecks, jobId, parseChecks, parseFailedLog } from './ciLog.ts'
import { select } from './steps.ts'
import { classify, clean, relativize, summarize } from './summarize.ts'

// Real logs from deliberately failing runs (TREK-92), trimmed, with the repo at C:\repo\trekky.
const fixture = (name: string) => readFileSync(join(import.meta.dirname, 'fixtures', name), 'utf8')
const root = 'C:\\repo\\trekky'

describe('classify', () => {
  it('names the reader for local commands and CI step names', () => {
    assert.equal(classify('dotnet test --no-build'), 'dotnet-test')
    assert.equal(classify('Run dotnet build --no-restore --configuration Release'), 'dotnet-build')
    assert.equal(classify('npm test -- --reporter=dot'), 'vitest')
    assert.equal(classify('Run npm test'), 'vitest')
    assert.equal(classify('npx playwright test --reporter=line'), 'playwright')
    assert.equal(classify('Run Playwright'), 'playwright')
    assert.equal(classify('npx playwright install --with-deps chromium'), 'tail')
    assert.equal(classify('node --test --test-reporter=spec a.test.ts'), 'node-test')
    assert.equal(classify('npm run lint'), 'head')
    assert.equal(classify('npm run build'), 'head')
    assert.equal(classify('npm ci'), 'tail')
  })
})

describe('clean', () => {
  it('drops colour codes, gh caret escapes, npm banners and repeated blank lines', () => {
    const lines = clean('\u001b[31mred\u001b[0m\n^[[36;1mnpm test^[[0m\n> trekky-web@0.1.0 test\n> vitest run\n\n\n\nlast\n\n')
    assert.deepEqual(lines, ['red', 'npm test', '', 'last'])
  })

  it('keeps only the final state of a line redrawn with carriage returns', () => {
    assert.deepEqual(clean('[1/3] a\r[2/3] b\r[3/3] c\ndone'), ['[3/3] c', 'done'])
  })
})

describe('relativize', () => {
  it('removes the repo root in either slash style and any case', () => {
    const text = 'C:\\repo\\trekky\\backend\\x.cs and c:/repo/trekky/frontend/y.ts'
    assert.equal(relativize(text, root), 'backend\\x.cs and frontend/y.ts')
  })
})

describe('summarize', () => {
  it('lists each MSBuild error once, without the project suffix, and the result line', () => {
    const { lines } = summarize('dotnet-build', fixture('dotnet-build.log'), 60, root)
    assert.deepEqual(lines, [
      "backend\\tests\\Trekky.Modules.Projects.Tests\\DeliberateFailureTests.cs(20,28): error CS0029: Cannot implicitly convert type 'string' to 'int'",
      'Build FAILED.',
    ])
  })

  it('keeps every failed test with its message and first own stack frames, and the failed totals', () => {
    const { lines } = summarize('dotnet-test', fixture('dotnet-test.log'), 60, root)
    const text = lines.join('\n')
    assert.match(text, /Failed Trekky\.Modules\.Projects\.Tests\.DeliberateFailureTests\.Fails_on_purpose/)
    assert.match(text, /Expected: "expected"\nActual:   "actual"/)
    assert.match(text, /InvalidOperationException : boom from a deep frame/)
    assert.match(text, /DeliberateFailureTests\.cs:line 14/)
    assert.match(text, /^Failed! {2}- Failed: {5}2, Passed: {4}37/m)
    assert.doesNotMatch(text, /System\.Reflection|\[xUnit\.net|A total of/)
    assert.match(text, /line 6\n {5}… 2 more lines/)
  })

  it('finds analyzer and code-less MSBuild errors, not only CS ones', () => {
    const log = [
      'warning MSB3277: Found conflicts between different versions [T.csproj]',
      'T.cs(3,5): error xUnit1031: Do not use blocking task operations [T.csproj]',
      'Directory.Build.props : error : Something went wrong [T.csproj]',
      'Build FAILED.',
    ].join('\n')
    const { lines } = summarize('dotnet-build', log)
    assert.ok(lines.includes('T.cs(3,5): error xUnit1031: Do not use blocking task operations'))
    assert.ok(lines.includes('Directory.Build.props : error : Something went wrong'))
  })

  it('falls back to the last lines when MSBuild shows only warnings it knows', () => {
    const log = 'warning MSB3277: Found conflicts\nsomething unusual failed\nBuild FAILED.'
    assert.deepEqual(summarize('dotnet-build', log).lines, ['warning MSB3277: Found conflicts', 'something unusual failed', 'Build FAILED.'])
  })

  it('keeps a test message past its blank lines and the stack trace after it', () => {
    const log = [
      '  Failed Trekky.Api.Tests.RlsTests.Rejects_other_org [41 ms]',
      '  Error Message:',
      '   Npgsql.PostgresException : 42501: new row violates row-level security policy for table "projects"',
      '',
      'DETAIL: Detail redacted as it may contain sensitive data.',
      '  Stack Trace:',
      '     at Npgsql.Internal.NpgsqlConnector.ReadMessageLong()',
      '   at Trekky.Api.Tests.RlsTests.Rejects_other_org() in backend\\tests\\Trekky.Api.Tests\\RlsTests.cs:line 30',
      '',
      'Failed!  - Failed:     1, Passed:   353, Skipped:     0, Total:   354',
    ].join('\n')
    const text = summarize('dotnet-test', log).lines.join('\n')
    assert.match(text, /DETAIL: Detail redacted/)
    assert.match(text, /RlsTests\.cs:line 30/)
    assert.match(text, /^Failed! {2}- Failed: {5}1/m)
  })

  it('does not end a failure at the word "aborted" in its message', () => {
    const log = [
      '  Failed Trekky.Api.Tests.HttpTests.Times_out [5 s]',
      '  Error Message:',
      '   System.Threading.Tasks.TaskCanceledException : The operation was aborted.',
      '  Stack Trace:',
      '     at Trekky.Api.Tests.HttpTests.Times_out() in HttpTests.cs:line 12',
    ].join('\n')
    assert.match(summarize('dotnet-test', log).lines.join('\n'), /HttpTests\.cs:line 12/)
  })

  it('keeps the reason after a test host crash', () => {
    const log = [
      'Passed!  - Failed:     0, Passed:    23, Skipped:     0, Total:    23',
      'The active test run was aborted. Reason: Test host process crashed : Unhandled exception. System.StackOverflowException',
      '   at Trekky.Modules.WorkItems.Domain.WorkItem.Depth()',
      'Test Run Aborted.',
    ].join('\n')
    const text = summarize('dotnet-test', log).lines.join('\n')
    assert.match(text, /StackOverflowException/)
    assert.match(text, /WorkItem\.Depth\(\)/)
  })

  it('keeps a test host that exited with an error next to failed tests elsewhere', () => {
    const log = [
      '  Failed Trekky.Tests.T.Case [1 ms]',
      '  Error Message:',
      '   Assert.True() Failure',
      'Failed!  - Failed:     1, Passed:     9, Skipped:     0, Total:    10',
      "Testhost process for source(s) 'backend/tests/Trekky.Api.Tests/bin/Debug/net10.0/Trekky.Api.Tests.dll' exited with error: Out of memory.",
    ].join('\n')
    assert.match(summarize('dotnet-test', log).lines.join('\n'), /Trekky\.Api\.Tests\.dll' exited with error: Out of memory/)
  })

  it('keeps every failed test name and the totals when the details do not fit', () => {
    const failures = Array.from({ length: 12 }, (_, i) => [
      `  Failed Trekky.Tests.T.Case_${i} [1 ms]`, '  Error Message:', `   Assert.Equal() Failure ${i}`, '  Stack Trace:', `     at Trekky.Tests.T.Case_${i}() in T.cs:line ${i}`,
    ]).flat()
    const log = [...failures, 'Failed!  - Failed:    12, Passed:     0, Skipped:     0, Total:    12'].join('\n')
    const { lines } = summarize('dotnet-test', log, 20)
    for (let i = 0; i < 12; i++) assert.ok(lines.some((line) => line.includes(`Case_${i} [1 ms]`)), `Case_${i}`)
    assert.equal(lines.at(-1), 'Failed!  - Failed:    12, Passed:     0, Skipped:     0, Total:    12')
  })

  it('reads Vitest from the failure banner to the totals, without the performance hint', () => {
    const { lines } = summarize('vitest', fixture('vitest.log'), 60, root)
    const text = lines.join('\n')
    assert.equal(lines[0], 'Failed Tests 1')
    assert.match(text, /FAIL {2}src\/auth\/deliberate\.test\.ts > deliberate > fails on purpose/)
    assert.match(text, /-   "a": 2,\n\+   "a": 1,/)
    assert.match(text, /❯ src\/auth\/deliberate\.test\.ts:5:30/)
    assert.match(text, /Tests {2}1 failed \| 695 passed/)
    assert.doesNotMatch(text, /act\(|jsdom was created|⎯/)
  })

  it('cuts a Testing Library DOM dump but keeps the message and the code frame', () => {
    const [step] = parseFailedLog(fixture('ci-failed.log'))
    const { lines } = summarize(classify(step!.step), step!.log)
    const text = lines.join('\n')
    assert.match(text, /Unable to find role="img" and name "Flow"/)
    assert.match(text, /… \d+ lines \(DOM or diff, see the log\)/)
    assert.match(text, /❯ src\/pages\/DocsPage\.test\.tsx:164:41/)
    assert.match(text, /164\| {5}const image = await within\(article\)/)
    assert.doesNotMatch(text, /waitForWrapper/)
    assert.ok(lines.length < 45, `${lines.length} lines`)
  })

  it('keeps a Playwright failure and its summary but not the progress lines', () => {
    const log = [
      '[1/3] [chromium] › e2e/a.spec.ts:3:1 › opens',
      '  1) [chromium] › e2e/board.spec.ts:10:5 › drags a card',
      '    Error: expect(locator).toBeVisible() failed',
      '    at e2e/board.spec.ts:14:7',
      '[2/3] [chromium] › e2e/b.spec.ts:3:1 › closes',
      '  1 failed',
      '  2 passed (12s)',
    ].join('\n')
    assert.deepEqual(summarize('playwright', log).lines, [
      '  1) [chromium] › e2e/board.spec.ts:10:5 › drags a card',
      '    Error: expect(locator).toBeVisible() failed',
      '    at e2e/board.spec.ts:14:7',
      '  1 failed',
      '  2 passed (12s)',
    ])
  })

  it('finds a Playwright failure without a project name', () => {
    const log = 'Running 2 tests\n  1) e2e/login.spec.ts:5:1 › signs in\n    Error: timed out\n  1 failed'
    assert.deepEqual(summarize('playwright', log).lines, ['  1) e2e/login.spec.ts:5:1 › signs in', '    Error: timed out', '  1 failed'])
  })

  it('takes the failing-tests section of node --test', () => {
    const log = '▶ plan\n  ✔ ok (1ms)\n  ✖ breaks (2ms)\n✖ failing tests:\n\ntest at plan.test.ts:9:3\n✖ breaks (2ms)\n  AssertionError'
    assert.deepEqual(summarize('node-test', log).lines, ['✖ failing tests:', '', 'test at plan.test.ts:9:3', '✖ breaks (2ms)', '  AssertionError'])
  })

  it('falls back to the last lines when a reader finds nothing it knows', () => {
    const log = Array.from({ length: 100 }, (_, i) => `line ${i}`).join('\n')
    const { lines, omitted } = summarize('dotnet-test', log)
    assert.equal(lines[0], 'line 60')
    assert.equal(lines.at(-1), 'line 99')
    assert.equal(omitted, 60)
  })

  it('caps the summary and says how much is left', () => {
    const log = Array.from({ length: 100 }, (_, i) => `problem ${i}`).join('\n')
    const { lines, omitted } = summarize('head', log, 10)
    assert.equal(lines.length, 10)
    assert.equal(lines.at(-1), '… 91 more lines')
    assert.equal(omitted, 91)
  })
})

describe('parseFailedLog', () => {
  it('groups lines by job and step and drops the timestamps', () => {
    const text = 'Backend\tRun dotnet test\t\uFEFF2026-11-27T13:58:16.9454965Z first\nBackend\tRun dotnet test\t2026-11-27T13:58:17.0Z second\nE2E\tRun Playwright\t2026-11-27T14:00:00.1Z third\nno tabs here'
    assert.deepEqual(parseFailedLog(text), [
      { job: 'Backend', step: 'Run dotnet test', log: 'first\nsecond' },
      { job: 'E2E', step: 'Run Playwright', log: 'third' },
    ])
  })
})

describe('parseChecks', () => {
  it('reads the JSON gh prints even when it exits non-zero', () => {
    assert.deepEqual(parseChecks('[{"name":"CI","bucket":"pending","link":"x"}]', ''), [{ name: 'CI', bucket: 'pending', link: 'x' }])
  })

  it('treats a PR without checks yet as an empty list', () => {
    assert.deepEqual(parseChecks('', "no checks reported on the 'TREK-92-x' branch"), [])
  })

  it('reports any other gh failure as undefined', () => {
    assert.equal(parseChecks('', 'HTTP 502: Bad Gateway'), undefined)
    assert.equal(parseChecks('not json', ''), undefined)
  })
})

describe('checks', () => {
  it('finds the job id in an Actions link only', () => {
    assert.equal(jobId('https://github.com/o/r/actions/runs/46059967785/job/140711565544'), '140711565544')
    assert.equal(jobId('https://example.com/status'), undefined)
  })

  it('reports failures first and counts the passes', () => {
    const { failed, pending, lines } = describeChecks([
      { name: 'Backend', bucket: 'pass', link: '' },
      { name: 'E2E', bucket: 'fail', link: '' },
      { name: 'Images', bucket: 'pending', link: '' },
      { name: 'Draft release', bucket: 'skipping', link: '' },
    ])
    assert.deepEqual(failed.map((c) => c.name), ['E2E'])
    assert.deepEqual(pending.map((c) => c.name), ['Images'])
    assert.deepEqual(lines, ['FAIL     E2E', 'pending  Images', 'pass     1 check(s)', 'skipped  Draft release'])
  })
})

describe('select', () => {
  it('runs everything but e2e by default, in order', () => {
    const names = select([]).map((s) => s.name)
    assert.equal(names[0], 'backend:restore')
    assert.ok(names.includes('smoke:api'))
    assert.ok(!names.includes('e2e:playwright'))
  })

  it('picks groups and single steps, keeping run order', () => {
    assert.deepEqual(select(['frontend:test', 'backend']).map((s) => s.name), ['backend:restore', 'backend:build', 'backend:test', 'frontend:test'])
  })

  it('rejects an unknown step', () => {
    assert.throws(() => select(['backend:tset']), /Unknown step: backend:tset/)
  })
})
