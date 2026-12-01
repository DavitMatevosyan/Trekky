// Reads the output of `gh run view --log-failed` and `gh pr checks --json` (TREK-92). Pure functions.

export interface FailedStep {
  job: string
  step: string
  /** The step's log without GitHub's timestamps. */
  log: string
}

/** `gh run view --log-failed` prints `<job>\t<step>\t<timestamp> <text>` per line; this groups them by step. */
export function parseFailedLog(text: string): FailedStep[] {
  const steps = new Map<string, { job: string; step: string; lines: string[] }>()
  for (const raw of text.split(/\r?\n/)) {
    const first = raw.indexOf('\t')
    const second = first < 0 ? -1 : raw.indexOf('\t', first + 1)
    if (second < 0) continue
    const job = raw.slice(0, first)
    const step = raw.slice(first + 1, second)
    const line = raw.slice(second + 1).replace(/^﻿?\d{4}-\d{2}-\d{2}T[\d:.]+Z ?/, '')
    const key = `${job}\t${step}`
    let entry = steps.get(key)
    if (!entry) {
      entry = { job, step, lines: [] }
      steps.set(key, entry)
    }
    entry.lines.push(line)
  }
  return [...steps.values()].map(({ job, step, lines }) => ({ job, step, log: lines.join('\n') }))
}

export interface Check {
  name: string
  /** gh's grouping: pass, fail, pending, skipping or cancel. */
  bucket: string
  link: string
  workflow?: string
}

/**
 * Reads `gh pr checks --json …`. gh exits non-zero while checks fail or are pending but still prints the JSON; on a
 * PR that has no checks yet it prints only "no checks reported" on stderr. Undefined means gh failed otherwise.
 */
export function parseChecks(stdout: string, stderr: string): Check[] | undefined {
  if (stdout.trim() === '') return /no checks reported/i.test(stderr) ? [] : undefined
  try {
    const parsed: unknown = JSON.parse(stdout)
    return Array.isArray(parsed) ? (parsed as Check[]) : undefined
  } catch {
    return undefined
  }
}

/** The Actions job id in a check's link (`…/actions/runs/<run>/job/<job>`), or undefined for other checks. */
export function jobId(link: string): string | undefined {
  return /\/actions\/runs\/\d+\/job\/(\d+)/.exec(link)?.[1]
}

/** One line per check state, failures first: what Claude needs to decide what to do next. */
export function describeChecks(checks: Check[]): { failed: Check[]; pending: Check[]; lines: string[] } {
  const failed = checks.filter((c) => c.bucket === 'fail' || c.bucket === 'cancel')
  const pending = checks.filter((c) => c.bucket === 'pending')
  const passed = checks.filter((c) => c.bucket === 'pass')
  const skipped = checks.filter((c) => c.bucket === 'skipping')
  const names = (list: Check[]) => list.map((c) => c.name).join(', ')
  const lines: string[] = []
  if (failed.length > 0) lines.push(`FAIL     ${names(failed)}`)
  if (pending.length > 0) lines.push(`pending  ${names(pending)}`)
  if (passed.length > 0) lines.push(`pass     ${passed.length} check(s)`)
  if (skipped.length > 0) lines.push(`skipped  ${names(skipped)}`)
  if (checks.length === 0) lines.push('no checks reported yet')
  return { failed, pending, lines }
}
