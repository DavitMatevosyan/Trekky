// Checks for a docs pull request (TREK-77, ADR-0038), run by .github/workflows/docs-pr.yml and locally:
//
//   node tools/doc-checks/check.ts <check> --base <rev> --head <rev> [--docs docs] [--repo <checkout>]
//   node tools/doc-checks/check.ts review                       (reads the AI review's JSON from REVIEW_JSON)
//
// Checks: paths (only the docs folder changed), adrs (Agreed ADRs untouched), lint (markdownlint), links (no new
// broken relative links or anchors), mermaid (every Mermaid block renders), all (each of them in turn).
// The diff is taken from the merge base of --base and --head, like GitHub's. Exit code 1 when a check finds problems.

import { randomUUID } from 'node:crypto'
import { appendFileSync, readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { parseArgs } from 'node:util'
import { lint as markdownlint } from 'markdownlint/sync'
import {
  changedMarkdown,
  checkLockedAdrs,
  checkPaths,
  findBrokenLinks,
  firstOf,
  newlyBroken,
  parseReview,
  reviewBody,
  type Finding,
} from './checks.ts'
import { changes as gitChanges, mergeBase, reader, resolveRev, treeFiles } from './git.ts'

const inActions = process.env.GITHUB_ACTIONS === 'true'

const { values, positionals } = parseArgs({
  allowPositionals: true,
  options: {
    base: { type: 'string' },
    head: { type: 'string', default: 'HEAD' },
    docs: { type: 'string', default: 'docs' },
    // The repository to check. CI runs the base commit's copy of these tools against the pull request's checkout.
    repo: { type: 'string' },
    // The base branch as it is now (CI: origin/dev), for ADR statuses agreed after the pull request event's base.
    tip: { type: 'string' },
  },
})

const root = resolve(values.repo ?? resolve(import.meta.dirname, '..', '..'))
const check = positionals[0]
const all = ['paths', 'adrs', 'lint', 'links', 'mermaid']

/** Prints findings as GitHub annotations in Actions, as `file:line: message` otherwise; true when there were none. */
function report(name: string, findings: Finding[], passed: string): boolean {
  if (findings.length === 0) {
    console.log(`${name}: ${passed}`)
    return true
  }
  console.log(`${name}: ${findings.length} problem${findings.length === 1 ? '' : 's'}`)
  for (const f of findings.slice(0, maxShown)) {
    if (inActions) {
      const props = [`file=${escapeProperty(f.file)}`, ...(f.line ? [`line=${f.line}`] : []), `title=${escapeProperty(name)}`]
      console.log(`::error ${props.join(',')}::${escapeData(f.message)}`)
    } else {
      console.log(`  ${f.file}${f.line ? `:${f.line}` : ''}: ${f.message}`)
    }
  }
  if (findings.length > maxShown) console.log(`  … and ${findings.length - maxShown} more`)
  return false
}

const maxShown = 30

function escapeData(text: string): string {
  return text.replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A')
}

function escapeProperty(text: string): string {
  return escapeData(text).replace(/:/g, '%3A').replace(/,/g, '%2C')
}

function setOutput(name: string, value: string): void {
  // A random delimiter: the value holds model text, which must not be able to end it early.
  const delimiter = `EOF_${randomUUID()}`
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `${name}<<${delimiter}\n${value}\n${delimiter}\n`)
}

/** The AI review job's output, turned into the review the workflow posts and a verdict for the gate. */
function review(): number {
  const result = parseReview(process.env.REVIEW_JSON)
  if (result === undefined) {
    console.log('The AI review gave no verdict in the expected shape; the pull request waits for Davit.')
    setOutput('verdict', 'none')
    return 1
  }
  setOutput('verdict', result.verdict)
  setOutput('body', reviewBody(result))
  console.log(`AI review: ${result.verdict} with ${result.findings.length} finding(s)`)
  return 0
}

async function main(): Promise<number> {
  if (check === 'review') return review()
  if (check === undefined || (check !== 'all' && !all.includes(check)) || values.base === undefined) {
    console.error('Usage: node tools/doc-checks/check.ts <paths|adrs|lint|links|mermaid|all> --base <rev> [--head <rev>] [--docs docs] [--repo <checkout>] [--tip <rev>]')
    console.error('       node tools/doc-checks/check.ts review   (REVIEW_JSON in the environment)')
    return 2
  }
  const head = resolveRev(values.head, root)
  const baseTip = resolveRev(values.base, root)
  const base = mergeBase(baseTip, head, root)
  const docs = values.docs
  const changes = gitChanges(base, head, root)
  const headFiles = treeFiles(head, root)
  const readHead = reader(head, headFiles, root)

  let ok = true
  for (const name of check === 'all' ? all : [check]) {
    switch (name) {
      case 'paths':
        ok = report('Docs folder only', checkPaths(changes, docs), `${changes.length} changed path(s), all under ${docs}/`) && ok
        break
      case 'adrs': {
        // An ADR's status on the base branch's tip (now, then at the event's base) wins over the merge base: it may
        // have been agreed since.
        const tips = [...(values.tip === undefined ? [] : [resolveRev(values.tip, root)]), baseTip, base]
        const readers = tips.map((rev) => reader(rev, treeFiles(rev, root), root))
        const findings = checkLockedAdrs(changes, docs, firstOf(...readers), readHead)
        ok = report('Agreed ADRs untouched', findings, 'no locked ADR changed, and every changed ADR is Proposed') && ok
        break
      }
      case 'lint': {
        const files = changedMarkdown(changes, docs)
        const config = JSON.parse(readFileSync(resolve(import.meta.dirname, 'markdownlint.json'), 'utf8')) as Record<string, unknown>
        const strings = Object.fromEntries(files.map((f) => [f, readHead(f) ?? '']))
        // noInlineConfig: a `<!-- markdownlint-disable -->` comment in a pull request's doc cannot turn rules off.
        const results = markdownlint({ strings, config, noInlineConfig: true })
        const findings: Finding[] = Object.entries(results).flatMap(([file, errors]) =>
          errors.map((e) => ({
            file,
            line: e.lineNumber,
            message: `${e.ruleNames.join('/')} ${e.ruleDescription}${e.errorDetail ? ` [${e.errorDetail}]` : ''}`,
          })),
        )
        ok = report('markdownlint', findings, `${files.length} changed Markdown file(s) pass`) && ok
        break
      }
      case 'links': {
        // All Markdown in the repository, so a moved or deleted doc that breaks a link elsewhere is caught too.
        const baseFiles = treeFiles(base, root)
        const md = (files: Set<string>) => [...files].filter((f) => f.toLowerCase().endsWith('.md'))
        const before = findBrokenLinks(md(baseFiles), baseFiles, reader(base, baseFiles, root))
        const after = findBrokenLinks(md(headFiles), headFiles, readHead)
        ok = report('Links', newlyBroken(before, after), 'no relative link or anchor broken by this change') && ok
        break
      }
      case 'mermaid': {
        const { renderBlocks } = await import('./mermaid.ts')
        const files = changedMarkdown(changes, docs).map((path) => ({ path, text: readHead(path) ?? '' }))
        const { findings, rendered } = await renderBlocks(files)
        ok = report('Mermaid', findings, `${rendered} Mermaid block(s) render`) && ok
        break
      }
    }
  }
  return ok ? 0 : 1
}

process.exitCode = await main()
