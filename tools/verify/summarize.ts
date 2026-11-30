// Turns a full build, test or CI log into the few lines needed to fix a failure (TREK-92). Pure functions, so the
// tests can feed them real logs.

/** How a log is read: by the tool that wrote it. */
export type Kind = 'dotnet-build' | 'dotnet-test' | 'vitest' | 'playwright' | 'node-test' | 'head' | 'tail'

/** Picks the reader from a command line or a CI step name (`Run dotnet test --no-build`). */
export function classify(command: string): Kind {
  if (/\bnode\b.*--test\b/.test(command)) return 'node-test'
  if (/\bdotnet\s+test\b/.test(command)) return 'dotnet-test'
  if (/\bdotnet\s+(build|publish)\b/.test(command)) return 'dotnet-build'
  // CI's step is called "Run Playwright"; the reader falls back to the tail when it finds no failure.
  if (/playwright(?!\s+install)|\bnpm\s+run\s+e2e\b/i.test(command)) return 'playwright'
  if (/\bvitest\b|\bnpm\s+(run\s+)?test\b/.test(command)) return 'vitest'
  // Linters and compilers print only their problems, first to last.
  if (/\beslint\b|\bnpm\s+run\s+(lint|build)\b|\btsc\b|\bvite\s+build\b/.test(command)) return 'head'
  return 'tail'
}

// Colour codes, both raw and as gh prints them when it is not writing to a terminal (`^[[31m`).
const ansi = /(?:\u001b|\^\[)\[[0-9;?]*[A-Za-z]/g
// npm's banner (`> trekky-web@0.1.0 lint` / `> eslint .`) and GitHub's group markers.
const noise = /^(> \S.*|##\[(group|endgroup)\].*|shell: .*|npm (notice|warn) .*)$/

/** Removes colour, carriage-return progress and noise lines, and makes paths under `root` relative to it. */
export function clean(log: string, root?: string): string[] {
  let text = log.replace(/^\uFEFF/, '').replace(ansi, '')
  if (root) text = relativize(text, root)
  const lines = text.split(/\r?\n/).map((line) => {
    const lastReturn = line.lastIndexOf('\r')
    return (lastReturn >= 0 ? line.slice(lastReturn + 1) : line).trimEnd()
  })
  const kept: string[] = []
  for (const line of lines) {
    if (noise.test(line)) continue
    if (line === '' && (kept.length === 0 || kept[kept.length - 1] === '')) continue
    kept.push(line)
  }
  while (kept.length > 0 && kept[kept.length - 1] === '') kept.pop()
  return kept
}

/** `C:\repo\backend\x.cs` and `C:/repo/backend/x.cs` → `backend/x.cs`-style relative paths (separators kept). */
export function relativize(text: string, root: string): string {
  const trimmed = root.replace(/[\\/]+$/, '')
  const variants = new Set([trimmed, trimmed.replaceAll('\\', '/'), trimmed.replaceAll('/', '\\')])
  let result = text
  for (const variant of variants) {
    const escaped = variant.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
    result = result.replace(new RegExp(`${escaped}[\\\\/]`, 'gi'), '')
  }
  return result
}

export interface Summary {
  lines: string[]
  /** Lines of the cleaned log the summary left out. */
  omitted: number
}

// Lines a capped summary always keeps: which tests failed and the totals.
const failureHeader = /^\s{2}Failed \S|^\s*FAIL\s|^\s+\d+\) |^✖ /
const totals = /^(Failed|Passed)!\s+-|^\s*(Test Files|Tests)\s+\d|^Build FAILED|^\s*\d+ Error\(s\)|^\s+\d+ (failed|flaky|passed|skipped)\b|^(The active test run was aborted|Test Run Aborted)/
const pinnedMax = 30

/**
 * The lines worth reading from a failed step's log, at most `maxLines` of them (plus the failed test names and
 * totals, up to 30 lines, when the details do not fit).
 */
export function summarize(kind: Kind, log: string, maxLines = 60, root?: string): Summary {
  const lines = clean(log, root)
  const picked = pick(kind, lines) ?? (kind === 'head' ? lines : lines.slice(-40))
  if (picked.length <= maxLines) return { lines: picked, omitted: lines.length - picked.length }
  const shown = picked.slice(0, Math.max(1, maxLines - 1))
  const pinned = picked.slice(shown.length).filter((line) => failureHeader.test(line) || totals.test(line)).slice(0, pinnedMax)
  const left = picked.length - shown.length - pinned.length
  const marker = pinned.length > 0 ? `… ${left} more lines; the other failures and the totals:` : `… ${left} more lines`
  return { lines: [...shown, marker, ...pinned], omitted: lines.length - shown.length - pinned.length }
}

function pick(kind: Kind, lines: string[]): string[] | undefined {
  switch (kind) {
    case 'dotnet-build': return compilerErrors(lines)
    case 'dotnet-test': return dotnetTest(lines)
    case 'vitest': return vitest(lines)
    case 'playwright': return playwright(lines)
    case 'node-test': return nodeTest(lines)
    default: return undefined
  }
}

// `file(20,28): error CS0029: …`, `error xUnit1031: …`, `error NU1903: …` or a code-less `file : error : …`. MSBuild
// prints each one twice and adds ` [project.csproj]`.
const msbuildProblem = /(^|: )(error|warning) [A-Za-z]+\d+:|: (error|warning) :/
const msbuildError = /(^|: )error( [A-Za-z]+\d+:| :)/

function compilerErrors(lines: string[]): string[] | undefined {
  const found = unique(lines.filter((line) => msbuildProblem.test(line)).map((line) => line.replace(/\s+\[[^\]]+\.(cs|fs|vb)proj\]$/, '').trim()))
  // Only warnings found: the error is in a form this reader does not know, so the caller falls back to the tail.
  if (!found.some((line) => msbuildError.test(line))) return undefined
  const result = lines.find((line) => /^\s*\d+ Error\(s\)|^Build FAILED/.test(line))
  return result ? [...found, result.trim()] : found
}

const stackFramesKept = 5
const blockLinesKept = 40
const abortLinesKept = 15
const testRunAborted = /^\s*(The active test run was aborted|Test Run Aborted|Testhost process for source\(s\) .* exited with error)/

function dotnetTest(lines: string[]): string[] | undefined {
  const out: string[] = []
  const build = compilerErrors(lines)
  if (build) out.push(...build)
  // A failure block runs from `  Failed <name>` to the next failure, the totals or an xUnit progress line; blank
  // lines inside it belong to the message (Npgsql puts DETAIL after one).
  let mode: 'outside' | 'failure' | 'aborted' = 'outside'
  let kept = 0
  let frames = 0
  let dropped = 0
  const flush = () => {
    if (dropped > 0) out.push(`     … ${dropped} more lines`)
    dropped = 0
  }
  for (const line of lines) {
    if (/^\s{2}Failed \S/.test(line)) {
      flush()
      mode = 'failure'
      kept = 0
      frames = 0
      out.push(line)
      continue
    }
    if (/^(Failed|Passed)!\s+-/.test(line)) {
      flush()
      mode = 'outside'
      if (line.startsWith('Failed!')) out.push(line)
      continue
    }
    if (testRunAborted.test(line)) {
      flush()
      mode = 'aborted'
      kept = 0
      out.push(line)
      continue
    }
    if (/^\[xUnit\.net /.test(line)) {
      if (mode === 'failure') {
        flush()
        mode = 'outside'
      }
      continue
    }
    if (mode === 'outside') continue
    if (mode === 'aborted') {
      // The crash reason and the exception that follow the abort marker.
      if (kept++ < abortLinesKept) out.push(line)
      else dropped++
      continue
    }
    if (/^\s+at /.test(line)) {
      // Reflection and test-framework frames say nothing about the failure.
      if (/^\s+at (System\.(Reflection|RuntimeMethodHandle)|Xunit)\./.test(line) || frames++ >= stackFramesKept) {
        dropped++
        continue
      }
    }
    if (kept++ < blockLinesKept) out.push(line)
    else dropped++
  }
  flush()
  return out.length > 0 ? out.filter((line, i) => line !== '' || (i > 0 && out[i - 1] !== '')) : undefined
}

// Vitest: from the "Failed Tests" (or "Failed Suites", "Unhandled Errors") banner to the totals.
function vitest(lines: string[]): string[] | undefined {
  const start = lines.findIndex((line) => /⎯\s*(Failed (Tests|Suites) \d+|Unhandled Errors?)\s*⎯/.test(line))
  if (start < 0) return undefined
  const durationAt = lines.findIndex((line, i) => i > start && /^\s+Duration\s/.test(line))
  const section = lines.slice(start, durationAt < 0 ? undefined : durationAt)
  const out: string[] = []
  let block: string[] = []
  const flush = () => {
    out.push(...shortenBlock(block))
    block = []
  }
  for (const line of section) {
    const banner = /^⎯+\s*(.*?)\s*⎯+$/.exec(line)
    if (banner) {
      flush()
      if (banner[1] && !/^\[\d+\/\d+\]$/.test(banner[1])) out.push(banner[1])
      continue
    }
    if (/^\s*FAIL\s/.test(line)) flush()
    block.push(line)
  }
  flush()
  return out.filter((line, i) => line !== '' || (i > 0 && out[i - 1] !== ''))
}

/**
 * A failure block keeps its message and its location. Testing Library dumps the whole DOM between the two, so a long
 * block keeps its first lines and then the code frame from its first `❯ src/…` line.
 */
function shortenBlock(block: string[]): string[] {
  const head = 16
  if (block.length <= head + 16) return block
  const location = block.findIndex((line, i) => i >= head && /^\s*❯\s+(?!.*node_modules)/.test(line))
  const tailStart = location < 0 ? block.length - 8 : location
  const tail = block.slice(tailStart, tailStart + 12)
  return [...block.slice(0, head), `     … ${tailStart - head} lines (DOM or diff, see the log)`, ...tail]
}

// Playwright (line and list reporters): from the first numbered failure to the end, without progress lines.
function playwright(lines: string[]): string[] | undefined {
  const start = lines.findIndex((line) => /^\s+\d+\) \S/.test(line))
  if (start < 0) return undefined
  return lines.slice(start).filter((line) => !/^\s*(\[\d+\/\d+\]|✓|ok \d+)/.test(line))
}

// node --test with the spec reporter: the "failing tests" section at the end.
function nodeTest(lines: string[]): string[] | undefined {
  const start = lines.findIndex((line) => /^✖ failing tests:/.test(line))
  if (start < 0) return undefined
  // Node's own frames (node:internal/…, primordials) come after the test's frame and say nothing.
  return lines.slice(start).filter((line) => !/^\s+at (.*[( ])?(node:|new Promise|new SafePromise|Array\.map)/.test(line))
}

function unique(lines: string[]): string[] {
  return [...new Set(lines)]
}
