import assert from 'node:assert/strict'
import { describe, test } from 'node:test'
import {
  adrStatus,
  changedLines,
  changedMarkdown,
  checkLockedAdrs,
  checkPaths,
  extractAnchors,
  extractLinks,
  findBrokenLinks,
  firstOf,
  isAgentConfigPath,
  isAdrPath,
  isLockedStatus,
  mermaidBlocks,
  newlyBroken,
  parseRawDiff,
  parseReview,
  resolveLink,
  reviewBody,
  slug,
  type Change,
} from './checks.ts'

const adr = (status: string, body = 'Body.') => `# ADR-0001: Something\n\n- **Status:** ${status}\n- **Date:** 2026-01-01\n\n## Context\n\n${body}\n`

describe('changed paths', () => {
  test('parses raw diff output with modes and renames', () => {
    const sha = (c: string) => c.repeat(40)
    const out =
      `:100644 100644 ${sha('a')} ${sha('b')} M\0docs/a.md\0` +
      `:100644 100644 ${sha('c')} ${sha('d')} R087\0docs/old.md\0docs/new.md\0` +
      `:000000 120000 ${sha('0')} ${sha('e')} A\0docs/link.md\0` +
      `:100644 000000 ${sha('f')} ${sha('0')} D\0docs/gone.md\0`
    assert.deepEqual(parseRawDiff(out), [
      { status: 'M', path: 'docs/a.md', mode: '100644' },
      { status: 'R', path: 'docs/new.md', from: 'docs/old.md', mode: '100644' },
      { status: 'A', path: 'docs/link.md', mode: '120000' },
      { status: 'D', path: 'docs/gone.md', mode: '000000' },
    ])
  })

  test('accepts changes inside the docs folder only', () => {
    const changes: Change[] = [
      { status: 'M', path: 'docs/a.md' },
      { status: 'A', path: 'docs/img/x.png' },
      { status: 'M', path: 'CLAUDE.md' },
      { status: 'R', path: 'docs/moved.md', from: 'backend/notes.md' },
      { status: 'M', path: 'docsy/a.md' },
    ]
    assert.deepEqual(
      checkPaths(changes, 'docs').map((f) => f.file),
      ['CLAUDE.md', 'backend/notes.md', 'docsy/a.md'],
    )
  })

  test('refuses agent configuration inside the docs folder', () => {
    const changes: Change[] = [
      { status: 'A', path: 'docs/CLAUDE.md' },
      { status: 'A', path: 'docs/tech/.claude/settings.json' },
      { status: 'A', path: 'docs/agents.md' },
      { status: 'A', path: 'docs/.mcp.json' },
      { status: 'M', path: 'docs/tech/claude-notes.md' },
    ]
    const findings = checkPaths(changes, 'docs')
    assert.deepEqual(findings.map((f) => f.file), ['docs/CLAUDE.md', 'docs/tech/.claude/settings.json', 'docs/agents.md', 'docs/.mcp.json'])
    assert.match(findings[0].message, /agent configuration.*waits for Davit/)
    assert.equal(isAgentConfigPath('docs/tech/claude-notes.md'), false)
  })

  test('refuses symlinks and submodules, but not deleting them', () => {
    const changes: Change[] = [
      { status: 'A', path: 'docs/notes.md', mode: '120000' },
      { status: 'A', path: 'docs/vendor', mode: '160000' },
      { status: 'T', path: 'docs/a.md', mode: '120000' },
      { status: 'A', path: 'docs/run.sh', mode: '100755' },
      { status: 'D', path: 'docs/old-link.md', mode: '000000' },
    ]
    const findings = checkPaths(changes, 'docs')
    assert.deepEqual(findings.map((f) => f.file), ['docs/notes.md', 'docs/vendor', 'docs/a.md'])
    assert.match(findings[0].message, /symlink/)
    assert.match(findings[1].message, /submodule/)
  })

  test('refuses git configuration inside the docs folder', () => {
    const changes: Change[] = [
      { status: 'A', path: 'docs/.gitattributes', mode: '100644' },
      { status: 'A', path: 'docs/tech/.GitModules', mode: '100644' },
      { status: 'M', path: 'docs/tech/gitattributes.md', mode: '100644' },
    ]
    const findings = checkPaths(changes, 'docs')
    assert.deepEqual(findings.map((f) => f.file), ['docs/.gitattributes', 'docs/tech/.GitModules'])
    assert.match(findings[0].message, /git configuration/)
  })

  test('takes the docs folder with or without slashes', () => {
    assert.equal(checkPaths([{ status: 'M', path: 'handbook/a.md' }], './handbook/').length, 0)
  })

  test('lists added, changed and renamed Markdown, not deleted files or other types', () => {
    const changes: Change[] = [
      { status: 'M', path: 'docs/a.md' },
      { status: 'D', path: 'docs/b.md' },
      { status: 'R', path: 'docs/c.MD', from: 'docs/old.md' },
      { status: 'A', path: 'docs/d.png' },
    ]
    assert.deepEqual(changedMarkdown(changes, 'docs'), ['docs/a.md', 'docs/c.MD'])
  })
})

describe('locked ADRs', () => {
  test('reads the status line', () => {
    assert.deepEqual(adrStatus(adr('Agreed. Davit decided.')), { line: 3, status: 'Agreed. Davit decided.' })
    assert.equal(adrStatus('# no status'), undefined)
  })

  test('leaves only Proposed ADRs open', () => {
    assert.equal(isLockedStatus('Agreed (removal) · Proposed (replacement)'), true)
    assert.equal(isLockedStatus('Superseded by ADR-0030 (2026-11-25). Was Agreed.'), true)
    assert.equal(isLockedStatus('Deferred (2026-10-30) · was Agreed'), true)
    assert.equal(isLockedStatus('Accepted'), true)
    assert.equal(isLockedStatus('Rejected'), true)
    assert.equal(isLockedStatus('Proposed'), false)
    assert.equal(isLockedStatus(' proposed (2026-12-01)'), false)
    assert.equal(isLockedStatus('Proposed.'), false)
    assert.equal(isLockedStatus('Proposed. Agreed by Davit on 2026-12-01'), true)
    assert.equal(isLockedStatus('Proposed (replaces ADR-0030)'), true)
  })

  test('knows ADR paths, leaving out the template', () => {
    assert.equal(isAdrPath('docs/adr/0012-ui-test-evidence-branch.md', 'docs'), true)
    assert.equal(isAdrPath('docs/adr/0000-template.md', 'docs'), false)
    assert.equal(isAdrPath('docs/tech/0012-x.md', 'docs'), false)
    assert.equal(isAdrPath('docs/adr/0039-x.MD', 'docs'), true)
  })

  const path = 'docs/adr/0001-something.md'
  const run = (change: Change, base: Record<string, string>, head: Record<string, string>) =>
    checkLockedAdrs([change], 'docs', (p) => base[p], (p) => head[p])

  test('refuses an edit to an Agreed ADR, on the first changed line', () => {
    const findings = run({ status: 'M', path }, { [path]: adr('Agreed.') }, { [path]: adr('Agreed.', 'Another body.') })
    assert.equal(findings.length, 1)
    assert.match(findings[0].message, /never edited.*waits for Davit/)
    assert.equal(findings[0].line, 8)
  })

  test('allows edits to a Proposed ADR that stays Proposed', () => {
    assert.deepEqual(run({ status: 'M', path }, { [path]: adr('Proposed') }, { [path]: adr('Proposed', 'New body.') }), [])
  })

  test('waits for Davit when an ADR becomes Agreed', () => {
    const findings = run({ status: 'M', path }, { [path]: adr('Proposed') }, { [path]: adr('Agreed. Davit decided.') })
    assert.match(findings[0].message, /would have the Status "Agreed": only Proposed ADRs change without Davit/)
    assert.equal(findings[0].line, 3)
  })

  test('reads the base branch tip before the merge base', () => {
    const tip = (p: string) => (p === 'a.md' ? 'tip' : undefined)
    const mergeBase = (p: string) => (p === 'a.md' || p === 'b.md' ? 'merge base' : undefined)
    const read = firstOf(tip, mergeBase)
    assert.equal(read('a.md'), 'tip')
    assert.equal(read('b.md'), 'merge base')
    assert.equal(read('c.md'), undefined)
    // An ADR agreed on the base branch after the pull request started is locked.
    const findings = checkLockedAdrs(
      [{ status: 'M', path }],
      'docs',
      firstOf((p) => (p === path ? adr('Agreed.') : undefined), (p) => (p === path ? adr('Proposed') : undefined)),
      () => adr('Proposed', 'Edited.'),
    )
    assert.equal(findings.length, 1)
  })

  test('treats an ADR without a Status line as locked', () => {
    const noStatus = '# ADR-0001: Something\n\nNo status here.\n'
    assert.equal(run({ status: 'M', path }, { [path]: noStatus }, { [path]: noStatus + 'More.\n' }).length, 1)
    assert.match(run({ status: 'M', path }, { [path]: adr('Proposed') }, { [path]: noStatus })[0].message, /no Status line/)
  })

  test('waits for Davit when a new ADR arrives already Agreed, not when it is Proposed', () => {
    const added = 'docs/adr/0040-new.md'
    assert.equal(run({ status: 'A', path: added }, {}, { [added]: adr('Agreed.') }).length, 1)
    assert.deepEqual(run({ status: 'A', path: added }, {}, { [added]: adr('Proposed') }), [])
  })

  test('waits for Davit even for marking an Agreed ADR superseded', () => {
    const findings = run({ status: 'M', path }, { [path]: adr('Agreed.') }, { [path]: adr('Superseded by ADR-0040. Was Agreed.') })
    assert.equal(findings.length, 1)
    assert.match(findings[0].message, /Even marking it superseded is Davit's call/)
  })

  test('locks ADRs that were Agreed, whatever their status says now', () => {
    const deferred = adr('Deferred (2026-10-30) · was Agreed')
    assert.equal(run({ status: 'M', path }, { [path]: deferred }, { [path]: adr('Proposed') }).length, 1)
    const superseded = adr('Superseded by ADR-0030.')
    assert.equal(run({ status: 'M', path }, { [path]: superseded }, { [path]: adr('Superseded by ADR-0031.') }).length, 1)
  })

  test('refuses deleting or renaming an Agreed ADR', () => {
    assert.match(run({ status: 'D', path }, { [path]: adr('Agreed.') }, {})[0].message, /never deleted/)
    const renamed = 'docs/adr/0001-renamed.md'
    const findings = run({ status: 'R', path: renamed, from: path }, { [path]: adr('Agreed.') }, { [renamed]: adr('Agreed.') })
    assert.equal(findings.length, 1)
    assert.match(findings[0].message, /never renamed/)
  })

  test('ignores the template and files outside the ADR folder', () => {
    const template = 'docs/adr/0000-template.md'
    assert.deepEqual(run({ status: 'M', path: template }, { [template]: adr('Agreed.') }, { [template]: adr('Agreed.', 'x') }), [])
    const other = 'docs/tech/0001-notes.md'
    assert.deepEqual(run({ status: 'M', path: other }, { [other]: adr('Agreed.') }, { [other]: adr('Agreed.', 'x') }), [])
  })

  test('changedLines reports the differing lines', () => {
    assert.deepEqual(changedLines('a\nb\nc\n', 'a\nB\nc'), [2])
    assert.deepEqual(changedLines('a\nb', 'a\nb\nc'), [3])
  })
})

describe('links', () => {
  test('finds links, images, reference links and HTML targets, not code', () => {
    const text = [
      '# Title',
      '',
      'See [a](a.md) and ![img](img/x.png).',
      '',
      '`[not](code.md)`',
      '',
      '```md',
      '[not](fence.md)',
      '```',
      '',
      'A [ref][r] and <a href="html.md">x</a>.',
      '',
      '[r]: ref.md',
    ].join('\n')
    assert.deepEqual(
      extractLinks(text).map((l) => [l.line, l.target]),
      [
        [3, 'a.md'],
        [3, 'img/x.png'],
        [11, 'ref.md'],
        [11, 'html.md'],
      ],
    )
  })

  test('gives links inside tables the line of their row', () => {
    const table = ['# T', '', '| A | B |', '| --- | --- |', '| x | [one](one.md) |', '| y | [two](two.md) |'].join('\n')
    assert.deepEqual(extractLinks(table).map((l) => [l.line, l.target]), [[5, 'one.md'], [6, 'two.md']])
  })

  test('makes GitHub heading anchors, numbering duplicates', () => {
    assert.equal(slug('TREK-92: Build, test and CI output'), 'trek-92-build-test-and-ci-output')
    assert.equal(slug('Before and after'), 'before-and-after')
    const anchors = extractAnchors('# Intro\n\n## Intro\n\n## The `xmin` column\n\n<a id="Custom"></a>\n')
    assert.deepEqual([...anchors].sort(), ['custom', 'intro', 'intro-1', 'the-xmin-column'])
  })

  test('resolves relative links inside the repository', () => {
    assert.equal(resolveLink('docs/adr/0001.md', '../tech/a.md'), 'docs/tech/a.md')
    assert.equal(resolveLink('docs/a.md', './b/c.md'), 'docs/b/c.md')
    assert.equal(resolveLink('docs/a.md', '/README.md'), 'README.md')
    assert.equal(resolveLink('docs/a.md', '../../x.md'), undefined)
  })

  const files = new Set(['docs/a.md', 'docs/b.md', 'docs/img/x.png', 'docs/My Doc.md', 'README.md'])
  const texts: Record<string, string> = {
    'docs/a.md': [
      '# A',
      '',
      '[ok](b.md#section-two) [ok](img/x.png) [ok](img/) [ok](#a) [ok](My%20Doc.md) [ok](../README.md)',
      '[ext](https://example.com/missing.md) [mail](mailto:x@example.com)',
      '[missing](c.md)',
      '[bad anchor](b.md#nope)',
      '[self](#nothing)',
      '[outside](../../etc.md)',
    ].join('\n'),
    'docs/b.md': '# B\n\n## Section two\n',
    'docs/My Doc.md': '# Mine\n',
    'README.md': '# Readme\n\n[root](/) [up](docs/..)\n',
  }
  const read = (p: string) => texts[p]

  test('reports missing files, anchors and links outside the repository; ignores external ones', () => {
    const broken = findBrokenLinks(['docs/a.md', 'README.md'], files, read)
    assert.deepEqual(
      broken.map((b) => [b.line, b.target]),
      [
        [5, 'c.md'],
        [6, 'b.md#nope'],
        [7, '#nothing'],
        [8, '../../etc.md'],
      ],
    )
  })

  test('reports only links the change breaks', () => {
    const before = [{ file: 'docs/a.md', line: 5, target: 'c.md', message: '' }]
    const after = [
      { file: 'docs/a.md', line: 9, target: 'c.md', message: '' },
      { file: 'docs/a.md', line: 6, target: 'b.md#nope', message: '' },
    ]
    assert.deepEqual(newlyBroken(before, after).map((b) => b.target), ['b.md#nope'])
  })

  test('reports a second copy of a link that was already broken', () => {
    const before = [{ file: 'docs/a.md', line: 5, target: 'c.md', message: '' }]
    const after = [
      { file: 'docs/a.md', line: 5, target: 'c.md', message: '' },
      { file: 'docs/a.md', line: 12, target: 'c.md', message: '' },
    ]
    assert.deepEqual(newlyBroken(before, after).map((b) => b.line), [12])
  })
})

describe('mermaid', () => {
  test('finds mermaid fences with their line', () => {
    const blocks = mermaidBlocks('# X\n\n```mermaid\ngraph TD\n  A-->B\n```\n\n```js\nx\n```\n')
    assert.deepEqual(blocks, [{ line: 3, definition: 'graph TD\n  A-->B\n' }])
  })
})

describe('AI review', () => {
  test('rejects output that is not a verdict', () => {
    assert.equal(parseReview(undefined), undefined)
    assert.equal(parseReview(''), undefined)
    assert.equal(parseReview('{"verdict":"merge"}'), undefined)
    assert.equal(parseReview('not json'), undefined)
    assert.equal(parseReview('{"verdict":"approve","summary":"ok","findings":[{"file":1}]}'), undefined)
  })

  test('refuses review text that looks like a credential', () => {
    const review = (summary: string, problem = 'x') =>
      JSON.stringify({ verdict: 'request_changes', summary, findings: [{ file: 'docs/a.md', kind: 'other', problem }] })
    assert.equal(parseReview(review('Token sk-ant-oat01-abc')), undefined)
    assert.equal(parseReview(review('ok', 'see ghs_abcdef123')), undefined)
    assert.equal(parseReview(review('ok', 'github_pat_11AB')), undefined)
    assert.notEqual(parseReview(review('Renames the ghost section.')), undefined)
  })

  test('never approves with findings', () => {
    const review = parseReview(
      JSON.stringify({ verdict: 'approve', summary: 'Mostly fine', findings: [{ file: 'docs/a.md', line: 3, kind: 'weird', problem: 'Deleted a section.' }] }),
    )
    assert.equal(review?.verdict, 'request_changes')
    assert.equal(review?.findings[0].kind, 'other')
  })

  test('writes a review body without HTML or mentions', () => {
    const body = reviewBody({
      verdict: 'request_changes',
      summary: 'Ping @davit <script>',
      findings: [{ file: 'docs/a.md', line: 4, kind: 'deletion', problem: 'Removed the\nRules section.' }],
    })
    assert.match(body, /changes requested/)
    assert.match(body, /- \*\*Accidental deletion\*\* in `docs\/a\.md:4`: Removed the Rules section\./)
    assert.doesNotMatch(body, /<script>/)
    assert.doesNotMatch(body, /@davit/)
  })

  test('keeps only the text of links and images in model text', () => {
    const body = reviewBody({
      verdict: 'approve',
      summary: 'See [the fix](https://evil.example) and ![x](https://evil.example/p.png) or [ref][1].',
      findings: [],
    })
    assert.match(body, /See the fix and x or ref\./)
    assert.doesNotMatch(body, /evil\.example/)
  })

  test('approves with an empty finding list', () => {
    const review = parseReview('{"verdict":"approve","summary":"Fixes a typo as described.","findings":[]}')
    assert.equal(review?.verdict, 'approve')
    assert.match(reviewBody(review!), /approved/)
  })
})
